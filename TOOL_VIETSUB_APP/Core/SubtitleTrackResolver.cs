namespace TOOL_VIETSUB_APP.Core;

public static class SubtitleArtifactStatuses
{
    public const string Ready = "READY";
    public const string Stale = "STALE";
    public const string LegacyUnbound = "LEGACY_UNBOUND";
}

public static class SubtitleTrackResolver
{
    public static SubtitleDocument? GetActive(ProjectManifest project)
    {
        ArgumentNullException.ThrowIfNull(project);
        if (project.ActiveSubtitleTrackId is Guid activeId)
        {
            var selected = project.SubtitleTracks.SingleOrDefault(track => track.TrackId == activeId);
            if (selected is not null)
            {
                return selected;
            }
        }

        return null;
    }

    public static SubtitleDocument RequireActive(ProjectManifest project, string missingMessage)
    {
        return GetActive(project)
            ?? throw new InvalidOperationException(missingMessage);
    }

    public static SubtitleDocument? EnsureActive(ProjectManifest project)
    {
        var current = GetActive(project);
        if (current is not null)
        {
            return current;
        }

        var fallback = project.SubtitleTracks.LastOrDefault(track => track.Cues.Count > 0)
            ?? project.SubtitleTracks.LastOrDefault();
        project.ActiveSubtitleTrackId = fallback?.TrackId;
        return fallback;
    }

    public static SubtitleDocument Activate(ProjectManifest project, Guid trackId)
    {
        var track = project.SubtitleTracks.SingleOrDefault(item => item.TrackId == trackId)
            ?? throw new InvalidOperationException("Không tìm thấy nguồn phụ đề cần chuyển.");
        project.ActiveSubtitleTrackId = track.TrackId;
        return track;
    }

    public static SubtitleDocument ResolveJobTrack(
        ProjectManifest project,
        LocalJob job,
        string missingMessage)
    {
        var track = job.InputSubtitleTrackId is Guid trackId
            ? project.SubtitleTracks.SingleOrDefault(item => item.TrackId == trackId)
            : EnsureActive(project);
        if (track is null)
        {
            throw new InvalidOperationException(missingMessage);
        }

        if (job.InputSubtitleTrackId is null)
        {
            job.InputSubtitleTrackId = track.TrackId;
            job.InputSubtitleTrackRevision = track.Revision;
        }
        else if (job.InputSubtitleTrackRevision is int revision && revision != track.Revision)
        {
            throw new InvalidOperationException(
                "Nguồn phụ đề đã thay đổi sau khi job được tạo. Hãy tạo một job mới cho phiên bản hiện tại.");
        }

        job.InputSubtitleTrackRevision ??= track.Revision;
        BindLegacyVoiceArtifacts(project);
        return track;
    }

    public static SubtitleDocument GetOrCreateSourceTrack(ProjectManifest project, string source, string languageCode)
    {
        var normalizedSource = string.IsNullOrWhiteSpace(source)
            ? "TRANSCRIPTION"
            : source.Trim().ToUpperInvariant();
        var track = project.SubtitleTracks.LastOrDefault(item =>
            string.Equals(item.Source, normalizedSource, StringComparison.OrdinalIgnoreCase));
        if (track is null)
        {
            var nowUtc = DateTime.UtcNow;
            track = new SubtitleDocument
            {
                Source = normalizedSource,
                LanguageCode = languageCode,
                DisplayName = ResolveDisplayName(normalizedSource),
                CreatedAtUtc = nowUtc,
                UpdatedAtUtc = nowUtc,
            };
            project.SubtitleTracks.Add(track);
        }

        if (project.ActiveSubtitleTrackId is null)
        {
            project.ActiveSubtitleTrackId = track.TrackId;
        }

        return track;
    }

    public static void BeginRevision(SubtitleDocument track)
    {
        track.Revision = Math.Max(1, track.Revision) + 1;
        track.UpdatedAtUtc = DateTime.UtcNow;
    }

    public static string ResolveDisplayName(string? source) => source?.Trim().ToUpperInvariant() switch
    {
        "WHISPER_LOCAL" => "Giọng nói · Whisper",
        "PADDLE_OCR_LOCAL" => "Phụ đề cứng · OCR",
        "IMPORTED_SRT" => "Phụ đề nhập · SRT",
        _ => "Nguồn phụ đề",
    };

    public static void Normalize(ProjectManifest project)
    {
        var nowUtc = DateTime.UtcNow;
        foreach (var track in project.SubtitleTracks)
        {
            track.Revision = Math.Max(1, track.Revision);
            track.DisplayName = string.IsNullOrWhiteSpace(track.DisplayName)
                ? ResolveDisplayName(track.Source)
                : track.DisplayName.Trim();
            if (track.CreatedAtUtc == default)
            {
                track.CreatedAtUtc = nowUtc;
            }
            if (track.UpdatedAtUtc == default)
            {
                track.UpdatedAtUtc = track.CreatedAtUtc;
            }
        }

        EnsureActive(project);
        BindLegacyVoiceArtifacts(project);
        BindLegacyRetryableJobs(project);
    }

    public static bool ArtifactMatches(
        LocalMediaReference artifact,
        SubtitleDocument track,
        bool includeStale = false)
    {
        return artifact.SourceSubtitleTrackId == track.TrackId
            && artifact.SourceSubtitleTrackRevision == track.Revision
            && (includeStale || !artifact.IsStale)
            && !string.Equals(
                artifact.ArtifactStatus,
                SubtitleArtifactStatuses.LegacyUnbound,
                StringComparison.OrdinalIgnoreCase);
    }

    public static void MarkTrackArtifactsStale(ProjectManifest project, SubtitleDocument track)
    {
        foreach (var artifact in project.AudioTracks.Where(item =>
            item.SourceSubtitleTrackId == track.TrackId))
        {
            artifact.IsStale = true;
            artifact.ArtifactStatus = SubtitleArtifactStatuses.Stale;
        }
    }

    private static void BindLegacyVoiceArtifacts(ProjectManifest project)
    {
        var cueOwners = project.SubtitleTracks
            .SelectMany(track => track.Cues.Select(cue => (cue.CueId, Track: track)))
            .GroupBy(item => item.CueId)
            .ToDictionary(group => group.Key, group => group.Select(item => item.Track).Distinct().ToArray());

        foreach (var artifact in project.AudioTracks.Where(item => item.Role.StartsWith("VOICE_", StringComparison.Ordinal)))
        {
            if (artifact.SourceSubtitleTrackId is Guid sourceTrackId
                && project.SubtitleTracks.SingleOrDefault(track => track.TrackId == sourceTrackId) is { } sourceTrack)
            {
                artifact.SourceSubtitleTrackRevision ??= sourceTrack.Revision;
                artifact.ArtifactStatus ??= artifact.IsStale
                    ? SubtitleArtifactStatuses.Stale
                    : SubtitleArtifactStatuses.Ready;
                continue;
            }

            var cueIds = artifact.CueId is Guid cueId
                ? new[] { cueId }
                : artifact.CueIds?.ToArray() ?? [];
            var owners = cueIds
                .Where(cueOwners.ContainsKey)
                .SelectMany(id => cueOwners[id])
                .Distinct()
                .ToArray();
            var canBindByCue = cueIds.Length > 0
                && owners.Length == 1
                && cueIds.All(id => cueOwners.TryGetValue(id, out var tracks)
                    && tracks.Length == 1
                    && tracks[0].TrackId == owners[0].TrackId);
            var canBindSingleTrackTimeline = cueIds.Length == 0
                && artifact.Role == VoiceTimelinePreviewState.TimelineRole
                && project.SubtitleTracks.Count == 1;
            var canBind = canBindByCue || canBindSingleTrackTimeline;
            if (canBind)
            {
                var owner = canBindByCue ? owners[0] : project.SubtitleTracks[0];
                artifact.SourceSubtitleTrackId = owner.TrackId;
                artifact.SourceSubtitleTrackRevision = owner.Revision;
                artifact.ArtifactStatus = artifact.IsStale
                    ? SubtitleArtifactStatuses.Stale
                    : SubtitleArtifactStatuses.Ready;
            }
            else
            {
                artifact.SourceSubtitleTrackId = null;
                artifact.SourceSubtitleTrackRevision = null;
                artifact.ArtifactStatus = SubtitleArtifactStatuses.LegacyUnbound;
                artifact.IsStale = true;
            }
        }
    }

    private static void BindLegacyRetryableJobs(ProjectManifest project)
    {
        var activeTrack = GetActive(project);
        foreach (var job in project.Jobs.Where(item =>
            item.InputSubtitleTrackId is null
            && item.Status is
                LocalJobStatus.Pending or
                LocalJobStatus.Running or
                LocalJobStatus.Paused or
                LocalJobStatus.Interrupted or
                LocalJobStatus.Failed))
        {
            var track = job.JobType switch
            {
                "TRANSCRIBE_LOCAL" => project.SubtitleTracks.LastOrDefault(item =>
                    string.Equals(item.Source, "WHISPER_LOCAL", StringComparison.OrdinalIgnoreCase)),
                "OCR_LOCAL" => project.SubtitleTracks.LastOrDefault(item =>
                    string.Equals(item.Source, "PADDLE_OCR_LOCAL", StringComparison.OrdinalIgnoreCase)),
                "TRANSLATE_LOCAL" or
                "TRANSLATE_CLOUD" or
                "SYNTHESIZE_VOICE_LOCAL" or
                "SYNTHESIZE_VOICE_CLOUD" or
                "EXPORT_VIDEO_LOCAL" => InferDownstreamTrack(project, job) ?? activeTrack,
                _ => null,
            };
            if (track is null)
            {
                continue;
            }

            job.InputSubtitleTrackId = track.TrackId;
            job.InputSubtitleTrackRevision = track.Revision;
        }
    }

    private static SubtitleDocument? InferDownstreamTrack(ProjectManifest project, LocalJob job)
    {
        return project.SubtitleTracks
            .Select(track => new
            {
                Track = track,
                RecognitionJob = project.Jobs
                    .Where(candidate => IsRecognitionJobForTrack(candidate, track)
                        && candidate.CreatedAtUtc <= job.CreatedAtUtc)
                    .OrderBy(candidate => candidate.UpdatedAtUtc)
                    .LastOrDefault(),
            })
            .Where(item => item.RecognitionJob is not null)
            .OrderBy(item => item.RecognitionJob!.UpdatedAtUtc)
            .Select(item => item.Track)
            .LastOrDefault();
    }

    private static bool IsRecognitionJobForTrack(LocalJob job, SubtitleDocument track) =>
        (job.JobType == "TRANSCRIBE_LOCAL"
            && string.Equals(track.Source, "WHISPER_LOCAL", StringComparison.OrdinalIgnoreCase))
        || (job.JobType == "OCR_LOCAL"
            && string.Equals(track.Source, "PADDLE_OCR_LOCAL", StringComparison.OrdinalIgnoreCase));
}
