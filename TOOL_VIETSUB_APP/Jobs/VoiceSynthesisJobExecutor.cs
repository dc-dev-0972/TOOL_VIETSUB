using System.Diagnostics;
using System.Security.Cryptography;
using TOOL_VIETSUB_APP.Core;
using TOOL_VIETSUB_APP.LocalAi;

namespace TOOL_VIETSUB_APP.Jobs;

public sealed class VoiceSynthesisJobExecutor : ILocalJobExecutor
{
    public const string ForcePhraseRegenerationParameter = "voice.forcePhraseRegeneration";

    private readonly AppPaths _paths;
    private readonly ProjectWorkspaceService _workspace;
    private readonly ProjectManifest _project;
    private readonly IVoiceSynthesizer _synthesizer;

    public VoiceSynthesisJobExecutor(
        AppPaths paths,
        ProjectWorkspaceService workspace,
        ProjectManifest project,
        IVoiceSynthesizer synthesizer)
    {
        _paths = paths;
        _workspace = workspace;
        _project = project;
        _synthesizer = synthesizer;
    }

    public async Task ExecuteAsync(
        LocalJob job,
        Func<JobProgressUpdate, ValueTask> reportProgress,
        CancellationToken cancellationToken)
    {
        var executionStopwatch = Stopwatch.StartNew();
        SubtitleDocument track;
        try
        {
            track = SubtitleTrackResolver.ResolveJobTrack(
                _project,
                job,
                "Chưa có phụ đề để tạo giọng.");
        }
        catch (InvalidOperationException exception)
        {
            throw new LocalJobException(
                "SUBTITLE_TRACK_CHANGED",
                exception.Message,
                retryable: false);
        }
        var invalidTranslations = track.Cues
            .Where(cue => !string.IsNullOrWhiteSpace(cue.TranslatedText)
                && (string.Equals(cue.TranslationQualityStatus, "INVALID", StringComparison.OrdinalIgnoreCase)
                    || TranslationQualityValidator.LooksPathological(cue.OriginalText, cue.TranslatedText)))
            .ToArray();
        if (invalidTranslations.Length > 0)
        {
            throw new LocalJobException(
                "TRANSLATION_QUALITY_INVALID",
                $"Có {invalidTranslations.Length} bản dịch bị lặp hoặc dài bất thường. Hãy dịch lại lỗi trước khi tạo giọng.",
                retryable: false);
        }

        var cues = track.Cues
            .Where(cue => !string.IsNullOrWhiteSpace(cue.TranslatedText))
            .OrderBy(cue => cue.StartMilliseconds)
            .ThenBy(cue => cue.EndMilliseconds)
            .ToArray();
        if (cues.Length == 0)
        {
            throw new LocalJobException(
                "TRANSLATION_MISSING",
                "Hãy dịch phụ đề sang tiếng Việt trước khi tạo giọng.",
                retryable: false);
        }

        var phrases = VoicePhrasePlanner.Plan(
            _project,
            track.Cues,
            _project.Settings.VoicePhraseGapMilliseconds,
            _project.Settings.VoicePhraseMaximumDurationSeconds);
        var forcePhraseRegenerationRequested = bool.TryParse(
            job.Parameters.GetValueOrDefault(ForcePhraseRegenerationParameter),
            out var forceRegeneration)
            && forceRegeneration;
        // A user-requested full regeneration applies to the first attempt only.
        // Retries and resume operations must reuse artifacts already completed by
        // that regeneration attempt.
        var forcePhraseRegeneration = forcePhraseRegenerationRequested
            && job.AttemptCount <= 1;
        await using var checkpointStore = new VoiceSynthesisCheckpointStore(
            _paths,
            _project.ProjectId,
            track.TrackId,
            track.Revision);
        if (forcePhraseRegeneration)
        {
            await checkpointStore.DeleteAsync();
        }
        var checkpointState = await checkpointStore.LoadAsync(cancellationToken);
        job.VoiceMetrics = new VoiceSynthesisJobMetrics
        {
            TotalCharacters = cues.Sum(cue => cue.TranslatedText.Trim().Length),
            TotalCues = cues.Length,
            RetryRequests = Math.Max(0, job.AttemptCount - 1),
        };

        var pending = new List<VoiceSynthesisUnit>();
        var completed = 0;
        var cacheMetadataChanged = false;
        var retainedArtifacts = new HashSet<LocalMediaReference>(ReferenceEqualityComparer.Instance);
        var cachedPhrasesById = _project.AudioTracks
            .Where(item => item.Role == "VOICE_PHRASE"
                && item.VoicePhraseId is not null
                && SubtitleTrackResolver.ArtifactMatches(item, track))
            .GroupBy(item => item.VoicePhraseId!, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Last(), StringComparer.Ordinal);
        var cachedCuesById = _project.AudioTracks
            .Where(item => item.Role == "VOICE_CUE"
                && item.CueId.HasValue
                && SubtitleTrackResolver.ArtifactMatches(item, track))
            .GroupBy(item => item.CueId!.Value)
            .ToDictionary(group => group.Key, group => group.Last());
        foreach (var phrase in phrases)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var phraseUnit = CreatePhraseUnit(phrase);
            var restoredPhrase = RestoreCheckpointArtifact(checkpointState, phraseUnit, track);
            if (restoredPhrase is not null)
            {
                cacheMetadataChanged = true;
                cachedPhrasesById[phrase.PhraseId] = restoredPhrase;
            }
            var shouldSynthesizePhrase = _project.Settings.VoicePhraseSynthesisEnabled
                && phrase.Cues.Count > 1;
            var cachedPhrase = shouldSynthesizePhrase
                && cachedPhrasesById.TryGetValue(phrase.PhraseId, out var phraseArtifact)
                && string.Equals(phraseArtifact.ContentFingerprint, phraseUnit.Fingerprint, StringComparison.Ordinal)
                ? phraseArtifact
                : null;
            if (shouldSynthesizePhrase)
            {
                if (!forcePhraseRegeneration
                    && cachedPhrase is not null
                    && await IsCachedMediaValidAsync(cachedPhrase, cancellationToken))
                {
                    retainedArtifacts.Add(cachedPhrase);
                    completed += phrase.Cues.Count;
                    continue;
                }

                if (!forcePhraseRegeneration && cachedPhrase is not null)
                {
                    cacheMetadataChanged = true;
                }

                // Per-cue cache is intentionally ignored for a multi-cue phrase. It remains
                // available until the replacement phrase has been synthesized successfully.
                pending.Add(phraseUnit);
                continue;
            }

            var missingCueUnits = new List<VoiceSynthesisUnit>();
            foreach (var cue in phrase.Cues)
            {
                var cueUnit = CreateCueUnit(cue);
                var restoredCue = RestoreCheckpointArtifact(checkpointState, cueUnit, track);
                if (restoredCue is not null)
                {
                    cacheMetadataChanged = true;
                    cachedCuesById[cue.CueId] = restoredCue;
                }
                var cachedCue = cachedCuesById.TryGetValue(cue.CueId, out var cueArtifact)
                    && string.Equals(cueArtifact.ContentFingerprint, cueUnit.Fingerprint, StringComparison.Ordinal)
                    ? cueArtifact
                    : null;
                if (!forcePhraseRegeneration
                    && cachedCue is not null
                    && await IsCachedMediaValidAsync(cachedCue, cancellationToken))
                {
                    retainedArtifacts.Add(cachedCue);
                    completed++;
                    continue;
                }

                if (!forcePhraseRegeneration && cachedCue is not null)
                {
                    cacheMetadataChanged = true;
                }

                missingCueUnits.Add(cueUnit);
            }

            if (missingCueUnits.Count == 0)
            {
                continue;
            }

            pending.AddRange(missingCueUnits);
        }

        job.VoiceMetrics.CacheHitCues = completed;
        job.VoiceMetrics.CompletedCues = completed;
        if (pending.Count == 0)
        {
            cacheMetadataChanged |= NormalizeVoiceArtifacts(track, retainedArtifacts) > 0;
            job.VoiceMetrics.ElapsedSeconds = executionStopwatch.Elapsed.TotalSeconds;
            job.VoiceMetrics.AverageMillisecondsPerCue = completed > 0
                ? executionStopwatch.Elapsed.TotalMilliseconds / completed
                : 0;
            if (cacheMetadataChanged)
            {
                await _workspace.SaveAsync(_project, cancellationToken);
            }
            job.Steps.Single(item => item.Code == "SYNTHESIZE_VOICE").OutputRelativePath = "voice";
            await reportProgress(new JobProgressUpdate(
                "SYNTHESIZE_VOICE",
                100,
                100,
                $"Đã dùng lại cache cho {completed} đoạn giọng Việt.",
                ManifestOnly: true));
            await checkpointStore.DeleteAsync();
            return;
        }

        if (completed > 0)
        {
            var cachedPercent = completed * 100d / cues.Length;
            await reportProgress(new JobProgressUpdate(
                "SYNTHESIZE_VOICE",
                cachedPercent,
                cachedPercent,
                $"Đã dùng lại {completed} đoạn giọng từ cache.",
                ManifestOnly: true));
        }

        cancellationToken.ThrowIfCancellationRequested();
        var unitsByRequestId = pending.ToDictionary(unit => unit.RequestId);
        using var providerCheckpointGate = new SemaphoreSlim(1, 1);
        using var artifactPersistenceGate = new SemaphoreSlim(1, 1);
        var requests = pending.Select(unit =>
        {
            var partialPath = _paths.GetProjectPath(
                _project.ProjectId,
                "temp",
                $"voice-{unit.RequestId:N}.partial.wav");
            if (File.Exists(partialPath))
            {
                File.Delete(partialPath);
            }

            var checkpointPrefix = GetCheckpointPrefix(unit.RequestId);
            var durableProvider = checkpointState.FindProvider(unit.RequestId, unit.Fingerprint);
            var providerCheckpoint = unit.Voice.Engine == LocalVoiceEngines.Fpt
                ? new VoiceProviderCheckpoint(
                    durableProvider?.RequestId
                        ?? job.Parameters.GetValueOrDefault(checkpointPrefix + "requestId"),
                    durableProvider?.ResultUrl
                        ?? job.Parameters.GetValueOrDefault(checkpointPrefix + "resultUrl"),
                    async (requestId, resultUrl, token) =>
                    {
                        await providerCheckpointGate.WaitAsync(token);
                        try
                        {
                            var wasSubmitted = !string.IsNullOrWhiteSpace(resultUrl)
                                && !job.Parameters.ContainsKey(checkpointPrefix + "resultUrl");
                            SetOrRemove(job.Parameters, checkpointPrefix + "requestId", requestId);
                            SetOrRemove(job.Parameters, checkpointPrefix + "resultUrl", resultUrl);
                            if (wasSubmitted)
                            {
                                job.VoiceMetrics.ApiRequests++;
                                job.VoiceMetrics.SubmittedCharacters += unit.Text.Length;
                            }

                            await checkpointStore.AppendProviderAsync(
                                unit.RequestId,
                                unit.Fingerprint,
                                requestId,
                                resultUrl,
                                token);
                        }
                        finally
                        {
                            providerCheckpointGate.Release();
                        }
                    })
                : null;
            return new VoiceSynthesisRequest(
                unit.RequestId,
                unit.Text,
                partialPath,
                unit.Voice.VoiceId,
                unit.Voice.Engine == LocalVoiceEngines.Fpt
                    ? Math.Clamp(_project.Settings.VoiceSpeed, -3, 3)
                    : 0,
                providerCheckpoint,
                unit.PhraseId,
                unit.Cues.Select(cue => cue.CueId).ToArray());
        }).ToArray();

        var lastProgressMessageAt = DateTime.MinValue;
        var persistenceSeconds = 0d;
        var generationProgressStopwatch = Stopwatch.StartNew();
        async ValueTask PersistCompletedAsync(VoiceSynthesisRequest request)
        {
            await artifactPersistenceGate.WaitAsync(cancellationToken);
            var persistenceStopwatch = Stopwatch.StartNew();
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                var unit = unitsByRequestId[request.CueId];
                var relativeOutput = unit.IsPhrase
                    ? Path.Combine("voice", track.TrackId.ToString("N"), $"revision-{track.Revision}", $"phrase-{unit.PhraseId}.wav")
                    : Path.Combine("voice", track.TrackId.ToString("N"), $"revision-{track.Revision}", $"cue-{unit.Cues[0].CueId:N}.wav");
                var outputPath = _paths.GetProjectPath(_project.ProjectId, relativeOutput);
                Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
                File.Move(request.OutputPath, outputPath, overwrite: true);
                var file = new FileInfo(outputPath);
                var wave = WaveFileMetadata.Read(outputPath);
                var sha = await CalculateHashAsync(outputPath, cancellationToken);
                var artifact = new LocalMediaReference
                {
                    CueId = unit.IsPhrase ? null : unit.Cues[0].CueId,
                    CueIds = unit.Cues.Select(cue => cue.CueId).ToList(),
                    VoicePhraseId = unit.PhraseId,
                    Role = unit.IsPhrase ? "VOICE_PHRASE" : "VOICE_CUE",
                    ImportMode = "GENERATED",
                    WorkspaceRelativePath = relativeOutput,
                    FileName = file.Name,
                    SizeBytes = file.Length,
                    Sha256 = sha,
                    ContentFingerprint = unit.Fingerprint,
                    SourceSubtitleTrackId = track.TrackId,
                    SourceSubtitleTrackRevision = track.Revision,
                    ArtifactStatus = SubtitleArtifactStatuses.Ready,
                    IsStale = false,
                    SourceLastWriteAtUtc = file.LastWriteTimeUtc,
                    Metadata = new MediaMetadata
                    {
                        DurationSeconds = wave.DurationSeconds,
                        HasAudio = true,
                        AudioTrackCount = 1,
                        AudioCodec = "pcm_s16le",
                        AudioChannels = wave.Channels,
                        AudioSampleRate = wave.SampleRate,
                        Container = "wav",
                    },
                };
                _project.AudioTracks.Add(artifact);
                retainedArtifacts.Add(artifact);
                await checkpointStore.AppendArtifactAsync(
                    unit.RequestId,
                    unit.Fingerprint,
                    artifact,
                    cancellationToken);

                var checkpointPrefix = GetCheckpointPrefix(request.CueId);
                job.Parameters.Remove(checkpointPrefix + "requestId");
                job.Parameters.Remove(checkpointPrefix + "resultUrl");
                completed += unit.Cues.Count;
                job.VoiceMetrics.CompletedCues = Math.Min(cues.Length, completed);
                var percent = Math.Min(100, completed * 100d / cues.Length);
                var now = DateTime.UtcNow;
                var includeMessage = completed >= cues.Length
                    || now - lastProgressMessageAt >= TimeSpan.FromSeconds(5);
                if (includeMessage)
                {
                    lastProgressMessageAt = now;
                }

                var generatedCues = Math.Max(1, completed - job.VoiceMetrics.CacheHitCues);
                var cuesPerSecond = generatedCues / Math.Max(0.001, generationProgressStopwatch.Elapsed.TotalSeconds);
                var remainingSeconds = Math.Max(0, cues.Length - completed) / Math.Max(0.001, cuesPerSecond);
                var progressSuffix = $" · {cuesPerSecond:0.0} câu/s · còn khoảng {FormatRemainingTime(remainingSeconds)}";

                await reportProgress(new JobProgressUpdate(
                    "SYNTHESIZE_VOICE",
                    percent,
                    percent,
                    includeMessage
                        ? unit.IsPhrase
                            ? $"Đã tạo cụm giọng tự nhiên {completed}/{cues.Length} câu{progressSuffix}."
                            : $"Đã tạo và lưu {completed}/{cues.Length} đoạn giọng Việt{progressSuffix}."
                        : null,
                    ManifestOnly: true,
                    MinimumPersistenceInterval: TimeSpan.FromSeconds(5)));
            }
            finally
            {
                persistenceSeconds += persistenceStopwatch.Elapsed.TotalSeconds;
                artifactPersistenceGate.Release();
            }
        }

        var synthesisStopwatch = Stopwatch.StartNew();
        try
        {
            if (_synthesizer is IIncrementalVoiceSynthesizer incremental)
            {
                await incremental.SynthesizeIncrementallyAsync(requests, PersistCompletedAsync, cancellationToken);
            }
            else
            {
                await _synthesizer.SynthesizeAsync(requests, cancellationToken);
                foreach (var request in requests)
                {
                    await PersistCompletedAsync(request);
                }
            }
        }
        catch (VoiceSynthesisException exception)
        {
            throw new LocalJobException(exception.Code, exception.Message, exception.Retryable);
        }
        finally
        {
            synthesisStopwatch.Stop();
            job.VoiceMetrics.SynthesisSeconds = synthesisStopwatch.Elapsed.TotalSeconds;
            job.VoiceMetrics.PersistenceSeconds = persistenceSeconds;
            job.VoiceMetrics.ElapsedSeconds = executionStopwatch.Elapsed.TotalSeconds;
            var generatedCues = Math.Max(0, job.VoiceMetrics.CompletedCues - job.VoiceMetrics.CacheHitCues);
            job.VoiceMetrics.AverageMillisecondsPerCue = generatedCues > 0
                ? synthesisStopwatch.Elapsed.TotalMilliseconds / generatedCues
                : 0;
            foreach (var request in requests)
            {
                if (File.Exists(request.OutputPath))
                {
                    File.Delete(request.OutputPath);
                }
            }
        }

        _ = NormalizeVoiceArtifacts(track, retainedArtifacts);
        job.Steps.Single(item => item.Code == "SYNTHESIZE_VOICE").OutputRelativePath = "voice";
        await _workspace.SaveAsync(_project, cancellationToken);
        await checkpointStore.DeleteAsync();
    }

    private VoiceSynthesisUnit CreateCueUnit(SubtitleCue cue)
    {
        var voice = LocalVoiceCatalog.Resolve(_project, cue);
        var text = cue.TranslatedText.Trim();
        return new VoiceSynthesisUnit(
            cue.CueId,
            null,
            [cue],
            text,
            voice,
            BuildCueFingerprint(_project, cue),
            false);
    }

    internal static string BuildCueFingerprint(ProjectManifest project, SubtitleCue cue)
    {
        var voice = LocalVoiceCatalog.Resolve(project, cue);
        return BuildFingerprint(project, "VOICE-V3", voice, cue.TranslatedText.Trim());
    }

    private VoiceSynthesisUnit CreatePhraseUnit(VoicePhrasePlan phrase)
    {
        var voice = LocalVoiceCatalog.Resolve(_project, phrase.Cues[0]);
        return new VoiceSynthesisUnit(
            phrase.RequestId,
            phrase.PhraseId,
            phrase.Cues,
            phrase.SynthesisText,
            voice,
            BuildPhraseFingerprint(_project, phrase),
            true);
    }

    public static string BuildPhraseFingerprint(ProjectManifest project, VoicePhrasePlan phrase)
    {
        var voice = LocalVoiceCatalog.Resolve(project, phrase.Cues[0]);
        var identityText = string.Join(
            '\n',
            phrase.PhraseId,
            phrase.SynthesisText);
        return BuildFingerprint(project, "VOICE-PHRASE-V2", voice, identityText);
    }

    private string BuildFingerprint(string version, LocalVoiceDefinition voice, string text)
        => BuildFingerprint(_project, version, voice, text);

    private static string BuildFingerprint(
        ProjectManifest project,
        string version,
        LocalVoiceDefinition voice,
        string text)
    {
        var identity = string.Join(
            '\n',
            version,
            voice.Engine,
            voice.ModelId,
            voice.ModelVersion,
            voice.ProviderVoiceId,
            voice.Engine == LocalVoiceEngines.Fpt
                ? Math.Clamp(project.Settings.VoiceSpeed, -3, 3).ToString()
                : "0",
            text);
        return Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(identity)))
            .ToLowerInvariant();
    }

    private async Task<bool> IsCachedMediaValidAsync(
        LocalMediaReference cached,
        CancellationToken cancellationToken)
    {
        if (cached.WorkspaceRelativePath is not { } relativePath)
        {
            return false;
        }

        var cachedPath = _paths.GetProjectPath(_project.ProjectId, relativePath);
        var cachedFile = new FileInfo(cachedPath);
        if (!cachedFile.Exists || cachedFile.Length != cached.SizeBytes)
        {
            return false;
        }

        // Generated artifacts are immutable inside a revision directory. Size plus
        // the stored filesystem timestamp is the fast path for thousands of cues;
        // a timestamp mismatch falls back to SHA-256 for repair/import scenarios.
        if (cached.SourceLastWriteAtUtc is { } expectedLastWrite
            && Math.Abs((cachedFile.LastWriteTimeUtc - expectedLastWrite.ToUniversalTime()).TotalMilliseconds) <= 1)
        {
            return true;
        }

        return !string.IsNullOrWhiteSpace(cached.Sha256)
            && string.Equals(
                await CalculateHashAsync(cachedPath, cancellationToken),
                cached.Sha256,
                StringComparison.OrdinalIgnoreCase);
    }

    private LocalMediaReference? RestoreCheckpointArtifact(
        VoiceSynthesisCheckpointState checkpointState,
        VoiceSynthesisUnit unit,
        SubtitleDocument track)
    {
        var artifact = checkpointState.FindArtifact(unit.RequestId, unit.Fingerprint);
        if (artifact is null
            || artifact.WorkspaceRelativePath is null
            || artifact.SourceSubtitleTrackId != track.TrackId
            || artifact.SourceSubtitleTrackRevision != track.Revision
            || !string.Equals(artifact.ContentFingerprint, unit.Fingerprint, StringComparison.Ordinal)
            || !string.Equals(
                artifact.Role,
                unit.IsPhrase ? "VOICE_PHRASE" : "VOICE_CUE",
                StringComparison.Ordinal)
            || (unit.IsPhrase
                ? !string.Equals(artifact.VoicePhraseId, unit.PhraseId, StringComparison.Ordinal)
                    || !artifact.CueIds.SequenceEqual(unit.Cues.Select(cue => cue.CueId))
                : artifact.CueId != unit.Cues[0].CueId))
        {
            return null;
        }

        if (_project.AudioTracks.Any(item =>
            string.Equals(item.WorkspaceRelativePath, artifact.WorkspaceRelativePath, StringComparison.OrdinalIgnoreCase)
            && string.Equals(item.ContentFingerprint, artifact.ContentFingerprint, StringComparison.Ordinal)))
        {
            return null;
        }

        _project.AudioTracks.Add(artifact);
        return artifact;
    }

    private int NormalizeVoiceArtifacts(
        SubtitleDocument track,
        IReadOnlySet<LocalMediaReference> retainedArtifacts) =>
        _project.AudioTracks.RemoveAll(item =>
            item.SourceSubtitleTrackId == track.TrackId
            && item.Role is "VOICE_CUE" or "VOICE_PHRASE"
            && !retainedArtifacts.Contains(item));

    private static async Task<string> CalculateHashAsync(string path, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            1024 * 1024,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        return Convert.ToHexString(await SHA256.HashDataAsync(stream, cancellationToken)).ToLowerInvariant();
    }

    private static string GetCheckpointPrefix(Guid requestId) => $"voice.fpt.{requestId:N}.";

    private static string FormatRemainingTime(double totalSeconds)
    {
        var duration = TimeSpan.FromSeconds(Math.Max(0, totalSeconds));
        return duration.TotalHours >= 1
            ? $"{(int)duration.TotalHours} giờ {duration.Minutes} phút"
            : duration.TotalMinutes >= 1
                ? $"{Math.Max(1, (int)Math.Ceiling(duration.TotalMinutes))} phút"
                : $"{Math.Max(1, (int)Math.Ceiling(duration.TotalSeconds))} giây";
    }

    private static void SetOrRemove(
        IDictionary<string, string> parameters,
        string key,
        string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            parameters.Remove(key);
        }
        else
        {
            parameters[key] = value;
        }
    }

    private sealed record VoiceSynthesisUnit(
        Guid RequestId,
        string? PhraseId,
        IReadOnlyList<SubtitleCue> Cues,
        string Text,
        LocalVoiceDefinition Voice,
        string Fingerprint,
        bool IsPhrase);
}

public sealed record WaveFileMetadata(int SampleRate, int Channels, double DurationSeconds)
{
    public static WaveFileMetadata Read(string path)
    {
        using var stream = File.OpenRead(path);
        using var reader = new BinaryReader(stream);
        if (new string(reader.ReadChars(4)) != "RIFF")
        {
            throw new LocalJobException("VOICE_WAVE_INVALID", "Bộ tổng hợp giọng tạo file WAV không hợp lệ.");
        }

        _ = reader.ReadUInt32();
        if (new string(reader.ReadChars(4)) != "WAVE")
        {
            throw new LocalJobException("VOICE_WAVE_INVALID", "Bộ tổng hợp giọng tạo file WAV không hợp lệ.");
        }

        int sampleRate = 0;
        int channels = 0;
        int blockAlign = 0;
        long dataSize = 0;
        while (stream.Position + 8 <= stream.Length)
        {
            var chunkId = new string(reader.ReadChars(4));
            var chunkSize = reader.ReadUInt32();
            var next = Math.Min(stream.Length, stream.Position + chunkSize + (chunkSize % 2));
            if (chunkId == "fmt " && chunkSize >= 16)
            {
                _ = reader.ReadUInt16();
                channels = reader.ReadUInt16();
                sampleRate = reader.ReadInt32();
                _ = reader.ReadUInt32();
                blockAlign = reader.ReadUInt16();
            }
            else if (chunkId == "data")
            {
                dataSize = chunkSize;
            }

            stream.Position = next;
        }

        if (sampleRate <= 0 || channels <= 0 || blockAlign <= 0 || dataSize <= 0)
        {
            throw new LocalJobException("VOICE_WAVE_INVALID", "Bộ tổng hợp giọng tạo file WAV không hợp lệ.");
        }

        return new WaveFileMetadata(sampleRate, channels, dataSize / (double)(sampleRate * blockAlign));
    }
}
