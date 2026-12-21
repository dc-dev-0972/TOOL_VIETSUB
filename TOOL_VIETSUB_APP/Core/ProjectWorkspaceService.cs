using System.Collections.Concurrent;
using System.Text.Json;
using TOOL_VIETSUB_APP.Jobs;
using TOOL_VIETSUB_APP.Media;

namespace TOOL_VIETSUB_APP.Core;

public sealed class ProjectWorkspaceService
{
    private const string ManifestFileName = "project.json";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
    };
    private readonly AppPaths _paths;
    private readonly ProjectSubtitleStore _subtitleStore;
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> _projectLocks = new();
    private static readonly TimeSpan[] ManifestPublishRetryDelays =
    [
        TimeSpan.FromMilliseconds(50),
        TimeSpan.FromMilliseconds(100),
        TimeSpan.FromMilliseconds(200),
        TimeSpan.FromMilliseconds(400),
    ];

    public ProjectWorkspaceService(AppPaths paths)
    {
        _paths = paths;
        _subtitleStore = new ProjectSubtitleStore(paths);
    }

    public async Task<ProjectManifest> CreateAsync(
        Guid ownerUserId,
        string name,
        Guid? projectId = null,
        CancellationToken cancellationToken = default)
    {
        if (ownerUserId == Guid.Empty)
        {
            throw new ArgumentException("Tài khoản sở hữu dự án không hợp lệ.", nameof(ownerUserId));
        }

        var normalizedName = NormalizeName(name);
        var nowUtc = DateTime.UtcNow;
        var manifest = new ProjectManifest
        {
            ProjectId = projectId ?? Guid.NewGuid(),
            OwnerUserId = ownerUserId,
            Name = normalizedName,
            CreatedAtUtc = nowUtc,
            UpdatedAtUtc = nowUtc,
            LastOpenedAtUtc = nowUtc,
            LastCleanShutdown = true,
        };

        var projectDirectory = _paths.GetProjectDirectory(manifest.ProjectId);
        if (Directory.Exists(projectDirectory))
        {
            throw new InvalidOperationException("Mã dự án đã tồn tại trên máy.");
        }

        CreateWorkspaceDirectories(manifest.ProjectId);
        await SaveAsync(manifest, cancellationToken);
        return manifest;
    }

    public async Task<ProjectManifest> OpenAsync(
        Guid projectId,
        CancellationToken cancellationToken = default)
    {
        var projectLock = _projectLocks.GetOrAdd(projectId, _ => new SemaphoreSlim(1, 1));
        await projectLock.WaitAsync(cancellationToken);
        try
        {
            var manifest = await LoadBestManifestAsync(projectId, cancellationToken)
                ?? throw new FileNotFoundException("Không tìm thấy hoặc không thể phục hồi dự án.");
            manifest.RecoveryRequired = !manifest.LastCleanShutdown;
            manifest.LastOpenedAtUtc = DateTime.UtcNow;
            manifest.LastCleanShutdown = false;
            await SaveCoreAsync(manifest, cancellationToken);
            return manifest;
        }
        finally
        {
            projectLock.Release();
        }
    }

    public async Task<ProjectManifest> RenameAsync(
        Guid projectId,
        string name,
        CancellationToken cancellationToken = default) =>
        await RenameCoreAsync(projectId, expectedOwnerUserId: null, name, cancellationToken);

    public async Task<ProjectManifest> RenameOwnedAsync(
        Guid projectId,
        Guid ownerUserId,
        string name,
        CancellationToken cancellationToken = default) =>
        await RenameCoreAsync(projectId, ownerUserId, name, cancellationToken);

    private async Task<ProjectManifest> RenameCoreAsync(
        Guid projectId,
        Guid? expectedOwnerUserId,
        string name,
        CancellationToken cancellationToken)
    {
        var projectLock = _projectLocks.GetOrAdd(projectId, _ => new SemaphoreSlim(1, 1));
        await projectLock.WaitAsync(cancellationToken);
        try
        {
            var manifest = await LoadBestManifestAsync(
                projectId,
                cancellationToken,
                loadSubtitles: false)
                ?? throw new FileNotFoundException("Không tìm thấy dự án.");
            if (expectedOwnerUserId is Guid ownerId && manifest.OwnerUserId != ownerId)
            {
                throw new UnauthorizedAccessException("Dự án không thuộc tài khoản đang đăng nhập.");
            }

            manifest.Name = NormalizeName(name);
            await SaveCoreAsync(manifest, cancellationToken);
            return manifest;
        }
        finally
        {
            projectLock.Release();
        }
    }

    public async Task DeleteAsync(
        Guid projectId,
        Guid ownerUserId,
        CancellationToken cancellationToken = default)
    {
        if (ownerUserId == Guid.Empty)
        {
            throw new ArgumentException("Tài khoản sở hữu dự án không hợp lệ.", nameof(ownerUserId));
        }

        var projectLock = _projectLocks.GetOrAdd(projectId, _ => new SemaphoreSlim(1, 1));
        await projectLock.WaitAsync(cancellationToken);
        try
        {
            var manifest = await LoadBestManifestAsync(
                projectId,
                cancellationToken,
                loadSubtitles: false)
                ?? throw new FileNotFoundException("Không tìm thấy dự án.");
            if (manifest.OwnerUserId != ownerUserId)
            {
                throw new UnauthorizedAccessException("Dự án không thuộc tài khoản đang đăng nhập.");
            }

            using (AcquireExclusiveLock(projectId))
            {
                // Verify no other TOOL VIETSUB instance holds this workspace before deleting it.
            }

            var directory = _paths.GetProjectDirectory(projectId);
            if (!Directory.Exists(directory))
            {
                return;
            }

            Exception? lastException = null;
            for (var attempt = 0; attempt < ManifestPublishRetryDelays.Length; attempt++)
            {
                try
                {
                    Directory.Delete(directory, recursive: true);
                    lastException = null;
                    break;
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    lastException = exception;
                    await Task.Delay(ManifestPublishRetryDelays[attempt], cancellationToken);
                }
            }

            if (lastException is not null && Directory.Exists(directory))
            {
                throw new InvalidOperationException(
                    "Không thể xóa thư mục dự án vì tệp đang được sử dụng bởi tiến trình khác.",
                    lastException);
            }
        }
        finally
        {
            projectLock.Release();
        }
    }

    public async Task<(string DirectoryPath, string? FileToSelectPath)> ResolveOpenTargetAsync(
        Guid projectId,
        Guid ownerUserId,
        bool preferExport,
        CancellationToken cancellationToken = default)
    {
        var projectLock = _projectLocks.GetOrAdd(projectId, _ => new SemaphoreSlim(1, 1));
        await projectLock.WaitAsync(cancellationToken);
        ProjectManifest? manifest;
        try
        {
            manifest = await LoadBestManifestAsync(
                projectId,
                cancellationToken,
                loadSubtitles: false);
        }
        finally
        {
            projectLock.Release();
        }

        if (manifest is null)
        {
            throw new FileNotFoundException("Không tìm thấy dự án.");
        }

        if (manifest.OwnerUserId != ownerUserId)
        {
            throw new UnauthorizedAccessException("Dự án không thuộc tài khoản đang đăng nhập.");
        }

        var directory = _paths.GetProjectDirectory(projectId);
        Directory.CreateDirectory(directory);
        if (preferExport)
        {
            var exportPath = ResolveLatestExportPath(manifest);
            if (!string.IsNullOrWhiteSpace(exportPath) && File.Exists(exportPath))
            {
                var exportDirectory = Path.GetDirectoryName(exportPath) ?? directory;
                return (exportDirectory, exportPath);
            }
        }

        return (directory, null);
    }

    public async Task SaveAsync(
        ProjectManifest manifest,
        CancellationToken cancellationToken = default)
    {
        ValidateManifest(manifest);
        var projectLock = _projectLocks.GetOrAdd(manifest.ProjectId, _ => new SemaphoreSlim(1, 1));
        await projectLock.WaitAsync(cancellationToken);
        try
        {
            await SaveCoreAsync(manifest, cancellationToken);
        }
        finally
        {
            projectLock.Release();
        }
    }

    public async Task MarkClosedAsync(
        ProjectManifest manifest,
        CancellationToken cancellationToken = default)
    {
        manifest.LastCleanShutdown = true;
        await SaveAsync(manifest, cancellationToken);
    }

    public async Task<IReadOnlyList<ProjectSummary>> ListAsync(
        Guid ownerUserId,
        CancellationToken cancellationToken = default)
    {
        var results = new List<ProjectSummary>();
        if (!Directory.Exists(_paths.ProjectsDirectory))
        {
            return results;
        }

        foreach (var directory in Directory.EnumerateDirectories(_paths.ProjectsDirectory))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!Guid.TryParseExact(Path.GetFileName(directory), "N", out var projectId))
            {
                continue;
            }

            var projectLock = _projectLocks.GetOrAdd(projectId, _ => new SemaphoreSlim(1, 1));
            await projectLock.WaitAsync(cancellationToken);
            ProjectManifest? manifest;
            try
            {
                manifest = await LoadBestManifestAsync(
                    projectId,
                    cancellationToken,
                    loadSubtitles: false);
            }
            finally
            {
                projectLock.Release();
            }
            if (manifest is null || manifest.OwnerUserId != ownerUserId)
            {
                continue;
            }

            var needsRecovery = !manifest.LastCleanShutdown;
            var sourceVideo = manifest.SourceVideo;
            var latestExportPath = ResolveLatestExportPath(manifest);
            var workflowStage = ResolveWorkflowStage(manifest, needsRecovery, latestExportPath);
            var thumbnailUrl = TryResolveExistingThumbnailUrl(sourceVideo?.Sha256);

            results.Add(new ProjectSummary(
                manifest.ProjectId,
                manifest.Name,
                manifest.Status,
                manifest.UpdatedAtUtc,
                needsRecovery,
                sourceVideo?.FileName,
                sourceVideo?.Metadata.DurationSeconds,
                sourceVideo is { Metadata.Width: > 0 } ? sourceVideo.Metadata.Width : null,
                sourceVideo is { Metadata.Height: > 0 } ? sourceVideo.Metadata.Height : null,
                sourceVideo?.Sha256,
                workflowStage,
                thumbnailUrl,
                latestExportPath));
        }

        return results.OrderByDescending(item => item.UpdatedAtUtc).ToArray();
    }

    internal async Task<IReadOnlyList<ProjectCoverRequest>> ListCoverRequestsAsync(
        Guid ownerUserId,
        CancellationToken cancellationToken = default)
    {
        var results = new List<ProjectCoverRequest>();
        if (!Directory.Exists(_paths.ProjectsDirectory))
        {
            return results;
        }

        foreach (var directory in Directory.EnumerateDirectories(_paths.ProjectsDirectory))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!Guid.TryParseExact(Path.GetFileName(directory), "N", out var projectId))
            {
                continue;
            }

            var projectLock = _projectLocks.GetOrAdd(projectId, _ => new SemaphoreSlim(1, 1));
            await projectLock.WaitAsync(cancellationToken);
            ProjectManifest? manifest;
            try
            {
                manifest = await LoadBestManifestAsync(
                    projectId,
                    cancellationToken,
                    loadSubtitles: false);
            }
            finally
            {
                projectLock.Release();
            }

            if (manifest is null
                || manifest.OwnerUserId != ownerUserId
                || manifest.SourceVideo is not { } source
                || string.IsNullOrWhiteSpace(source.Sha256)
                || source.Metadata.DurationSeconds <= 0)
            {
                continue;
            }

            var sourcePath = ResolveSourceVideoPath(manifest);
            if (sourcePath is null)
            {
                continue;
            }

            results.Add(new ProjectCoverRequest(
                manifest.ProjectId,
                sourcePath,
                source.Sha256,
                source.Metadata.DurationSeconds));
        }

        return results;
    }

    internal string? ResolveSourceVideoPath(ProjectManifest manifest)
    {
        var source = manifest.SourceVideo;
        if (source is null)
        {
            return null;
        }

        if (!string.IsNullOrWhiteSpace(source.WorkspaceRelativePath))
        {
            try
            {
                var workspacePath = _paths.GetProjectPath(manifest.ProjectId, source.WorkspaceRelativePath);
                if (File.Exists(workspacePath))
                {
                    return workspacePath;
                }
            }
            catch (InvalidOperationException)
            {
                // Ignore invalid legacy relative paths.
            }
        }

        if (!string.IsNullOrWhiteSpace(source.OriginalPath))
        {
            try
            {
                var originalPath = Path.GetFullPath(source.OriginalPath);
                if (File.Exists(originalPath))
                {
                    return originalPath;
                }
            }
            catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
            {
                // Ignore unreadable legacy paths.
            }
        }

        return null;
    }

    internal static string ResolveWorkflowStage(
        ProjectManifest manifest,
        bool needsRecovery,
        string? latestExportPath = null)
    {
        if (needsRecovery)
        {
            return ProjectWorkflowStages.Recovery;
        }

        var hasCompletedExport = !string.IsNullOrWhiteSpace(latestExportPath)
            || manifest.Jobs.Any(job =>
                string.Equals(job.JobType, "EXPORT_VIDEO_LOCAL", StringComparison.OrdinalIgnoreCase)
                && job.Status == LocalJobStatus.Completed);
        if (hasCompletedExport)
        {
            return ProjectWorkflowStages.Exported;
        }

        var hasCompletedVoice = manifest.Jobs.Any(job =>
                (string.Equals(job.JobType, "SYNTHESIZE_VOICE_LOCAL", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(job.JobType, "SYNTHESIZE_VOICE_CLOUD", StringComparison.OrdinalIgnoreCase))
                && job.Status == LocalJobStatus.Completed)
            || manifest.AudioTracks.Any(track =>
                track.Role is "VOICE_TIMELINE" or "VOICE_CUE" or "VOICE_PHRASE");
        if (hasCompletedVoice)
        {
            return ProjectWorkflowStages.Voiced;
        }

        var hasCompletedTranslation = manifest.Jobs.Any(job =>
            (string.Equals(job.JobType, "TRANSLATE_LOCAL", StringComparison.OrdinalIgnoreCase)
                || string.Equals(job.JobType, "TRANSLATE_CLOUD", StringComparison.OrdinalIgnoreCase))
            && job.Status == LocalJobStatus.Completed);
        if (hasCompletedTranslation)
        {
            return ProjectWorkflowStages.Translated;
        }

        if (manifest.SourceVideo is not null || manifest.Jobs.Count > 0)
        {
            return ProjectWorkflowStages.Editing;
        }

        return ProjectWorkflowStages.Draft;
    }

    internal static string? ResolveLatestExportPath(ProjectManifest manifest)
    {
        for (var index = manifest.Jobs.Count - 1; index >= 0; index--)
        {
            var job = manifest.Jobs[index];
            if (!string.Equals(job.JobType, "EXPORT_VIDEO_LOCAL", StringComparison.OrdinalIgnoreCase)
                || job.Status != LocalJobStatus.Completed)
            {
                continue;
            }

            if (job.Parameters.TryGetValue(VideoExportJobExecutor.DestinationParameter, out var destination)
                && !string.IsNullOrWhiteSpace(destination)
                && File.Exists(destination))
            {
                return destination;
            }
        }

        return null;
    }

    private string? TryResolveExistingThumbnailUrl(string? sourceSha256)
    {
        if (string.IsNullOrWhiteSpace(sourceSha256))
        {
            return null;
        }

        var trimmed = sourceSha256.Trim();
        if (trimmed.Length != 64 || trimmed.AsSpan().IndexOfAnyExcept("0123456789abcdefABCDEF") >= 0)
        {
            return null;
        }

        var normalized = trimmed.ToLowerInvariant();
        var coverPath = _paths.GetCachePath(
            "project-covers",
            $"v{ProjectCoverThumbnailService.ProfileVersion}",
            $"{normalized}.jpg");
        if (IsUsableCacheImage(coverPath))
        {
            return ProjectCoverThumbnailService.GetCoverUrl(normalized);
        }

        foreach (var index in new[] { 12, 8, 4, 0 })
        {
            var timelinePath = _paths.GetCachePath(
                "timeline-thumbnails",
                $"v{TimelineThumbnailService.ProfileVersion}",
                normalized,
                $"{index:D3}.jpg");
            if (IsUsableCacheImage(timelinePath))
            {
                return TimelineThumbnailService.GetThumbnailUrl(normalized, index);
            }
        }

        return null;
    }

    private static bool IsUsableCacheImage(string path)
    {
        try
        {
            return File.Exists(path) && new FileInfo(path).Length > 128;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    public FileStream AcquireExclusiveLock(Guid projectId)
    {
        var lockPath = _paths.GetProjectPath(projectId, "workspace.lock");
        try
        {
            return new FileStream(
                lockPath,
                FileMode.OpenOrCreate,
                FileAccess.ReadWrite,
                FileShare.None,
                bufferSize: 1,
                FileOptions.WriteThrough);
        }
        catch (IOException exception)
        {
            throw new InvalidOperationException(
                "Dự án đang được mở bởi một cửa sổ TOOL VIETSUB khác.",
                exception);
        }
    }

    private async Task<ProjectManifest?> LoadBestManifestAsync(
        Guid projectId,
        CancellationToken cancellationToken,
        bool loadSubtitles = true)
    {
        var manifestPath = _paths.GetProjectPath(projectId, ManifestFileName);
        var candidates = new[] { manifestPath, manifestPath + ".tmp", manifestPath + ".bak" }
            .Where(File.Exists)
            .OrderByDescending(File.GetLastWriteTimeUtc);

        foreach (var candidate in candidates)
        {
            try
            {
                ProjectManifest? manifest;
                await using (var stream = new FileStream(
                    candidate,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.Read | FileShare.Delete,
                    64 * 1024,
                    FileOptions.Asynchronous | FileOptions.SequentialScan))
                {
                    manifest = await JsonSerializer.DeserializeAsync<ProjectManifest>(
                        stream,
                        JsonOptions,
                        cancellationToken);
                }

                if (manifest is null || manifest.ProjectId != projectId)
                {
                    continue;
                }

                if (loadSubtitles
                    && await _subtitleStore.TryLoadAsync(projectId, cancellationToken) is { } storedTracks)
                {
                    manifest.SubtitleTracks = storedTracks.ToList();
                }

                foreach (var job in manifest.Jobs.Where(job => job.ProjectId == Guid.Empty))
                {
                    job.ProjectId = manifest.ProjectId;
                }

                ValidateManifest(manifest);
                if (loadSubtitles
                    && !string.Equals(candidate, manifestPath, StringComparison.OrdinalIgnoreCase))
                {
                    await SaveCoreAsync(manifest, cancellationToken);
                }

                return manifest;
            }
            catch (Exception exception) when (
                exception is JsonException
                    or IOException
                    or UnauthorizedAccessException
                    or InvalidDataException)
            {
                // Try the next atomic-save candidate.
            }
        }

        return null;
    }

    private async Task SaveCoreAsync(
        ProjectManifest manifest,
        CancellationToken cancellationToken,
        bool persistSubtitles = true)
    {
        ValidateManifest(manifest);
        CreateWorkspaceDirectories(manifest.ProjectId);
        manifest.UpdatedAtUtc = DateTime.UtcNow;
        if (persistSubtitles)
        {
            await _subtitleStore.SaveAsync(manifest, cancellationToken);
        }

        var manifestPath = _paths.GetProjectPath(manifest.ProjectId, ManifestFileName);
        var temporaryPath = manifestPath + ".tmp";
        var backupPath = manifestPath + ".bak";
        var temporaryManifestComplete = false;
        try
        {
            await using (var stream = new FileStream(
                temporaryPath,
                FileMode.Create,
                FileAccess.Write,
                FileShare.None,
                64 * 1024,
                FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                await JsonSerializer.SerializeAsync(stream, manifest, JsonOptions, cancellationToken);
                await stream.FlushAsync(cancellationToken);
                stream.Flush(flushToDisk: true);
            }
            temporaryManifestComplete = true;

            await PublishManifestWithRetryAsync(
                temporaryPath,
                manifestPath,
                backupPath,
                cancellationToken);
            temporaryManifestComplete = false;
        }
        finally
        {
            // A complete temporary manifest is intentionally retained if atomic
            // publication fails; LoadBestManifestAsync can recover it next time.
            if (!temporaryManifestComplete && File.Exists(temporaryPath))
            {
                try
                {
                    File.Delete(temporaryPath);
                }
                catch (Exception exception) when (
                    exception is IOException or UnauthorizedAccessException)
                {
                    // Cleanup must not replace a successful save or its root error.
                }
            }
        }
    }

    /// <summary>
    /// Persists manifest/job/artifact metadata without rebuilding the subtitle
    /// snapshot. Long-running media jobs use this when subtitle cues are unchanged.
    /// </summary>
    public async Task SaveManifestAsync(
        ProjectManifest manifest,
        CancellationToken cancellationToken = default)
    {
        ValidateManifest(manifest);
        var projectLock = _projectLocks.GetOrAdd(manifest.ProjectId, _ => new SemaphoreSlim(1, 1));
        await projectLock.WaitAsync(cancellationToken);
        try
        {
            await SaveCoreAsync(manifest, cancellationToken, persistSubtitles: false);
        }
        finally
        {
            projectLock.Release();
        }
    }

    public async Task<ProjectManifest> LoadForBackgroundAsync(
        Guid projectId,
        CancellationToken cancellationToken = default)
    {
        var projectLock = _projectLocks.GetOrAdd(projectId, _ => new SemaphoreSlim(1, 1));
        await projectLock.WaitAsync(cancellationToken);
        try
        {
            return await LoadBestManifestAsync(projectId, cancellationToken)
                ?? throw new FileNotFoundException("Không tìm thấy dự án để xử lý hàng loạt.");
        }
        finally
        {
            projectLock.Release();
        }
    }

    private static async Task PublishManifestWithRetryAsync(
        string temporaryPath,
        string manifestPath,
        string backupPath,
        CancellationToken cancellationToken)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                if (File.Exists(manifestPath))
                {
                    try
                    {
                        File.Replace(temporaryPath, manifestPath, backupPath, ignoreMetadataErrors: true);
                    }
                    catch (IOException)
                    {
                        File.Copy(manifestPath, backupPath, overwrite: true);
                        File.Move(temporaryPath, manifestPath, overwrite: true);
                    }
                    catch (PlatformNotSupportedException)
                    {
                        File.Copy(manifestPath, backupPath, overwrite: true);
                        File.Move(temporaryPath, manifestPath, overwrite: true);
                    }
                }
                else
                {
                    File.Move(temporaryPath, manifestPath);
                }

                return;
            }
            catch (Exception exception) when (
                (exception is IOException or UnauthorizedAccessException)
                && attempt < ManifestPublishRetryDelays.Length)
            {
                await Task.Delay(ManifestPublishRetryDelays[attempt], cancellationToken);
            }
        }
    }

    private void CreateWorkspaceDirectories(Guid projectId)
    {
        foreach (var directory in new[]
        {
            "source", "audio", "subtitles", "voice", "cache", "output", "temp", "logs",
        })
        {
            Directory.CreateDirectory(_paths.GetProjectPath(projectId, directory));
        }
    }

    private static string NormalizeName(string name)
    {
        var normalized = (name ?? string.Empty).Trim();
        if (normalized.Length is < 1 or > 120)
        {
            throw new ArgumentException("Tên dự án phải có từ 1 đến 120 ký tự.", nameof(name));
        }

        if (normalized.Any(char.IsControl))
        {
            throw new ArgumentException("Tên dự án chứa ký tự không hợp lệ.", nameof(name));
        }

        return normalized;
    }

    private static void ValidateManifest(ProjectManifest manifest)
    {
        if (manifest.SchemaVersion is < 1 or > 2
            || manifest.ProjectId == Guid.Empty
            || manifest.OwnerUserId == Guid.Empty)
        {
            throw new InvalidDataException("Manifest dự án không hợp lệ hoặc chưa được hỗ trợ.");
        }

        _ = NormalizeName(manifest.Name);
        manifest.SchemaVersion = 2;
        manifest.Settings ??= new ProjectSettings();
        manifest.Settings.OcrRegion = OcrRegionResolver.Normalize(
            manifest.Settings.OcrRegion,
            manifest.Settings.OcrCropTopRatio);
        manifest.Settings.OcrProcessingProfile = OcrProcessingProfiles.Normalize(
            manifest.Settings.OcrProcessingProfile);
        manifest.Settings.VoiceSpeed = Math.Clamp(manifest.Settings.VoiceSpeed, -3, 3);
        manifest.Settings.VoiceTimelinePreferredTempo = double.IsFinite(
            manifest.Settings.VoiceTimelinePreferredTempo)
            ? Math.Clamp(manifest.Settings.VoiceTimelinePreferredTempo, 1.0, 1.12)
            : 1.12;
        manifest.Settings.VoiceTimelineMaximumTempo = double.IsFinite(
            manifest.Settings.VoiceTimelineMaximumTempo)
            ? Math.Clamp(manifest.Settings.VoiceTimelineMaximumTempo, 1.0, 1.20)
            : 1.20;
        manifest.Settings.VoiceTimelinePreferredTempo = Math.Min(
            manifest.Settings.VoiceTimelinePreferredTempo,
            manifest.Settings.VoiceTimelineMaximumTempo);
        manifest.Settings.VoiceTimelineMaximumBorrowMilliseconds = Math.Clamp(
            manifest.Settings.VoiceTimelineMaximumBorrowMilliseconds,
            0,
            2_000);
        manifest.Settings.VoiceTimelineMinimumGapMilliseconds = Math.Clamp(
            manifest.Settings.VoiceTimelineMinimumGapMilliseconds,
            0,
            500);
        manifest.Settings.VoicePhraseGapMilliseconds = Math.Clamp(
            manifest.Settings.VoicePhraseGapMilliseconds,
            0,
            2_000);
        manifest.Settings.VoicePhraseMaximumDurationSeconds = double.IsFinite(
            manifest.Settings.VoicePhraseMaximumDurationSeconds)
            ? Math.Clamp(manifest.Settings.VoicePhraseMaximumDurationSeconds, 1, 20)
            : 8;
        manifest.Settings.BackgroundMusicVolumePercent = NormalizeFinite(
            manifest.Settings.BackgroundMusicVolumePercent,
            0,
            100,
            20);
        manifest.Settings.BackgroundMusicStartSeconds = NormalizeFinite(
            manifest.Settings.BackgroundMusicStartSeconds,
            0,
            24 * 60 * 60,
            0);
        manifest.Settings.BackgroundMusicTrimStartSeconds = NormalizeFinite(
            manifest.Settings.BackgroundMusicTrimStartSeconds,
            0,
            24 * 60 * 60,
            0);
        manifest.Settings.BackgroundMusicFadeInSeconds = NormalizeFinite(
            manifest.Settings.BackgroundMusicFadeInSeconds,
            0,
            30,
            1);
        manifest.Settings.BackgroundMusicFadeOutSeconds = NormalizeFinite(
            manifest.Settings.BackgroundMusicFadeOutSeconds,
            0,
            30,
            2);
        foreach (var timing in manifest.SubtitleTracks
            .SelectMany(track => track.Cues)
            .Select(cue => cue.VoiceTiming)
            .Where(timing => timing is not null)
            .Cast<VoiceTimingAnalysis>())
        {
            if (!double.IsFinite(timing.RawDurationSeconds) || timing.RawDurationSeconds <= 0)
            {
                timing.RawDurationSeconds = Math.Max(0, timing.SourceDurationSeconds);
            }

            if (!double.IsFinite(timing.EffectiveWindowSeconds) || timing.EffectiveWindowSeconds <= 0)
            {
                timing.EffectiveWindowSeconds = Math.Max(0, timing.TargetDurationSeconds);
            }

            if (!double.IsFinite(timing.RenderDurationSeconds) || timing.RenderDurationSeconds <= 0)
            {
                timing.RenderDurationSeconds = Math.Max(0, timing.TargetDurationSeconds);
            }

            if (!double.IsFinite(timing.TrimEndSeconds) || timing.TrimEndSeconds <= 0)
            {
                timing.TrimEndSeconds = timing.RawDurationSeconds;
            }

            timing.BaseTtsSpeed = Math.Clamp(timing.BaseTtsSpeed, -3, 3);
            timing.AppliedTtsSpeed = Math.Clamp(timing.AppliedTtsSpeed, -3, 3);
            timing.ResolutionAction = string.IsNullOrWhiteSpace(timing.ResolutionAction)
                ? "NONE"
                : timing.ResolutionAction;
        }
        manifest.Settings.SpeakerVoiceIds = manifest.Settings.SpeakerVoiceIds is null
            ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, string>(
                manifest.Settings.SpeakerVoiceIds,
                StringComparer.OrdinalIgnoreCase);
        foreach (var media in manifest.AudioTracks)
        {
            media.CueIds ??= [];
        }
        SubtitleTrackResolver.Normalize(manifest);
        manifest.VoicePhraseBoundaries ??= [];
        var adjacentCuePairs = manifest.SubtitleTracks
            .SelectMany(track => track.Cues
                .OrderBy(cue => cue.StartMilliseconds)
                .ThenBy(cue => cue.EndMilliseconds)
                .Zip(
                    track.Cues
                        .OrderBy(cue => cue.StartMilliseconds)
                        .ThenBy(cue => cue.EndMilliseconds)
                        .Skip(1),
                    (previous, next) => (previous.CueId, next.CueId)))
            .ToHashSet();
        manifest.VoicePhraseBoundaries = manifest.VoicePhraseBoundaries
            .Where(boundary => boundary is not null
                && boundary.PreviousCueId != Guid.Empty
                && boundary.NextCueId != Guid.Empty
                && adjacentCuePairs.Contains((boundary.PreviousCueId, boundary.NextCueId))
                && VoicePhraseBoundaryModes.Normalize(boundary.Mode) is
                    VoicePhraseBoundaryModes.Join or VoicePhraseBoundaryModes.Break)
            .GroupBy(boundary => (boundary.PreviousCueId, boundary.NextCueId))
            .Select(group => group.Last())
            .Select(boundary => new VoicePhraseBoundaryOverride
            {
                PreviousCueId = boundary.PreviousCueId,
                NextCueId = boundary.NextCueId,
                Mode = VoicePhraseBoundaryModes.Normalize(boundary.Mode),
            })
            .ToList();
        manifest.Settings.OriginalSubtitleRemovalRegions ??= [];
        var validRemovalRegions = manifest.Settings.OriginalSubtitleRemovalRegions
            .Where(region => IsValidSubtitleRemovalRegion(region))
            .Take(DesktopWorkspaceCoordinator.MaxSubtitleRemovalRegions)
            .ToList();
        if (manifest.Settings.RemoveOriginalSubtitles && validRemovalRegions.Count == 0)
        {
            var legacyRegion = new SubtitleRemovalRegionSettings
            {
                Id = "legacy",
                X = manifest.Settings.OriginalSubtitleRegionX,
                Y = manifest.Settings.OriginalSubtitleRegionY,
                Width = manifest.Settings.OriginalSubtitleRegionWidth,
                Height = manifest.Settings.OriginalSubtitleRegionHeight,
            };
            validRemovalRegions.Add(IsValidSubtitleRemovalRegion(legacyRegion)
                ? legacyRegion
                : new SubtitleRemovalRegionSettings());
        }

        var usedRemovalRegionIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var region in validRemovalRegions)
        {
            var id = region.Id?.Trim() ?? string.Empty;
            if (id.Length is < 1 or > 64 || id.Any(char.IsControl) || !usedRemovalRegionIds.Add(id))
            {
                do
                {
                    id = Guid.NewGuid().ToString("N");
                }
                while (!usedRemovalRegionIds.Add(id));
            }
            region.Id = id;
        }

        manifest.Settings.OriginalSubtitleRemovalRegions = validRemovalRegions;
        if (validRemovalRegions.Count > 0)
        {
            var primaryRemovalRegion = validRemovalRegions[0];
            manifest.Settings.OriginalSubtitleRegionX = primaryRemovalRegion.X;
            manifest.Settings.OriginalSubtitleRegionY = primaryRemovalRegion.Y;
            manifest.Settings.OriginalSubtitleRegionWidth = primaryRemovalRegion.Width;
            manifest.Settings.OriginalSubtitleRegionHeight = primaryRemovalRegion.Height;
        }
        foreach (var cue in manifest.SubtitleTracks.SelectMany(track => track.Cues))
        {
            if (string.IsNullOrWhiteSpace(cue.Speaker))
            {
                cue.Speaker = "speaker_1";
            }
        }
    }

    private static bool IsValidSubtitleRemovalRegion(SubtitleRemovalRegionSettings region) =>
        double.IsFinite(region.X)
        && double.IsFinite(region.Y)
        && double.IsFinite(region.Width)
        && double.IsFinite(region.Height)
        && region.X >= 0
        && region.Y >= 0
        && region.Width >= 0.05
        && region.Height >= 0.04
        && region.X + region.Width <= 1.000001
        && region.Y + region.Height <= 1.000001;

    private static double NormalizeFinite(double value, double minimum, double maximum, double fallback) =>
        double.IsFinite(value) ? Math.Clamp(value, minimum, maximum) : fallback;
}
