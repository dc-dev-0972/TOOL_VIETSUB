using System.Diagnostics;
using System.Globalization;
using TOOL_VIETSUB_APP.Core;

namespace TOOL_VIETSUB_APP.Media;

internal sealed record ProjectCoverRequest(
    Guid ProjectId,
    string SourcePath,
    string SourceSha256,
    double DurationSeconds);

internal sealed record ProjectCoverReady(
    Guid ProjectId,
    string SourceSha256,
    string Url);

internal sealed class ProjectCoverThumbnailService : IAsyncDisposable
{
    public const int ProfileVersion = 1;
    public const int CoverWidth = 480;
    public const int CoverHeight = 270;

    private const string MediaHostName = "media.vietsub.local";
    private readonly AppPaths _paths;
    private readonly Func<string?> _resolveFfmpegPath;
    private readonly CancellationTokenSource _lifetimeCancellation = new();
    private readonly SemaphoreSlim _queueSignal = new(0);
    private readonly object _sync = new();
    private readonly Queue<CoverWorkItem> _queue = new();
    private readonly HashSet<string> _pendingSha256 = new(StringComparer.OrdinalIgnoreCase);
    private readonly Task _worker;
    private CancellationTokenSource? _activeGenerationCancellation;
    private bool _resourcePaused;
    private bool _disposed;

    public ProjectCoverThumbnailService(AppPaths paths, Func<string?> resolveFfmpegPath)
    {
        _paths = paths;
        _resolveFfmpegPath = resolveFfmpegPath;
        _worker = Task.Run(ProcessQueueAsync);
    }

    public event EventHandler<ProjectCoverReady>? CoverReady;

    public string? TryGetCachedUrl(string? sourceSha256)
    {
        if (!TryNormalizeSha256(sourceSha256, out var normalized))
        {
            return null;
        }

        var coverPath = GetCachePath(normalized);
        if (IsUsableThumbnail(coverPath))
        {
            return GetCoverUrl(normalized);
        }

        return null;
    }

    public string? TryGetFallbackThumbnailUrl(string? sourceSha256)
    {
        if (!TryNormalizeSha256(sourceSha256, out var normalized))
        {
            return null;
        }

        var coverPath = GetCachePath(normalized);
        if (IsUsableThumbnail(coverPath))
        {
            return GetCoverUrl(normalized);
        }

        foreach (var index in new[] { 12, 8, 4, 0 })
        {
            var timelinePath = _paths.GetCachePath(
                "timeline-thumbnails",
                $"v{TimelineThumbnailService.ProfileVersion}",
                normalized,
                $"{index:D3}.jpg");
            if (IsUsableThumbnail(timelinePath))
            {
                return TimelineThumbnailService.GetThumbnailUrl(normalized, index);
            }
        }

        return null;
    }

    public void Request(IEnumerable<ProjectCoverRequest> requests)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var ffmpegPath = _resolveFfmpegPath();
        var canGenerate = !string.IsNullOrWhiteSpace(ffmpegPath) && File.Exists(ffmpegPath);
        var ready = new List<ProjectCoverReady>();
        var queued = 0;

        foreach (var request in requests)
        {
            if (!TryNormalizeSha256(request.SourceSha256, out var normalized)
                || string.IsNullOrWhiteSpace(request.SourcePath)
                || !double.IsFinite(request.DurationSeconds)
                || request.DurationSeconds <= 0)
            {
                continue;
            }

            var resolvedSourcePath = Path.GetFullPath(request.SourcePath);
            var outputPath = GetCachePath(normalized);
            if (IsUsableThumbnail(outputPath))
            {
                ready.Add(new ProjectCoverReady(request.ProjectId, normalized, GetCoverUrl(normalized)));
                continue;
            }

            if (!canGenerate || !File.Exists(resolvedSourcePath))
            {
                continue;
            }

            lock (_sync)
            {
                if (_disposed || !_pendingSha256.Add(normalized))
                {
                    continue;
                }

                _queue.Enqueue(new CoverWorkItem(
                    request.ProjectId,
                    resolvedSourcePath,
                    normalized,
                    request.DurationSeconds,
                    outputPath));
                queued += 1;
            }
        }

        foreach (var item in ready)
        {
            CoverReady?.Invoke(this, item);
        }

        if (queued > 0)
        {
            _queueSignal.Release();
        }
    }

    public void SetResourcePaused(bool paused)
    {
        lock (_sync)
        {
            if (_disposed || _resourcePaused == paused)
            {
                return;
            }

            _resourcePaused = paused;
            if (paused)
            {
                _activeGenerationCancellation?.Cancel();
            }
        }

        if (!paused)
        {
            _queueSignal.Release();
        }
    }

    public string? TryResolveCachedPath(string absolutePath)
    {
        if (!TryParseCoverPath(absolutePath, out var sourceSha256))
        {
            return null;
        }

        var path = GetCachePath(sourceSha256);
        return IsUsableThumbnail(path) ? path : null;
    }

    internal string GetCachePath(string normalizedSha256) => _paths.GetCachePath(
        "project-covers",
        $"v{ProfileVersion}",
        $"{normalizedSha256}.jpg");

    internal static string GetCoverUrl(string normalizedSha256) =>
        $"https://{MediaHostName}/project-thumbnail/v{ProfileVersion}/{normalizedSha256}.jpg";

    internal static double GetTimestamp(double durationSeconds)
    {
        if (!double.IsFinite(durationSeconds) || durationSeconds <= 0)
        {
            return 0.05d;
        }

        var target = Math.Min(15d, durationSeconds * 0.12d);
        return Math.Clamp(target, 0.05d, Math.Max(0.05d, durationSeconds - 0.1d));
    }

    internal static bool TryParseCoverPath(string absolutePath, out string sourceSha256)
    {
        sourceSha256 = string.Empty;
        var parts = absolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 3
            || !string.Equals(parts[0], "project-thumbnail", StringComparison.Ordinal)
            || !string.Equals(parts[1], $"v{ProfileVersion}", StringComparison.Ordinal)
            || !parts[2].EndsWith(".jpg", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var shaCandidate = parts[2][..^".jpg".Length];
        if (!TryNormalizeSha256(shaCandidate, out var normalized))
        {
            return false;
        }

        sourceSha256 = normalized;
        return true;
    }

    private async Task ProcessQueueAsync()
    {
        while (!_lifetimeCancellation.IsCancellationRequested)
        {
            try
            {
                await _queueSignal.WaitAsync(_lifetimeCancellation.Token);
            }
            catch (OperationCanceledException) when (_lifetimeCancellation.IsCancellationRequested)
            {
                break;
            }

            while (TryTakeNext(out var item, out var generationCancellation))
            {
                var requeue = false;
                try
                {
                    await GenerateAsync(item, generationCancellation.Token);
                    if (IsUsableThumbnail(item.OutputPath))
                    {
                        CoverReady?.Invoke(this, new ProjectCoverReady(
                            item.ProjectId,
                            item.SourceSha256,
                            GetCoverUrl(item.SourceSha256)));
                    }
                }
                catch (OperationCanceledException) when (!_lifetimeCancellation.IsCancellationRequested)
                {
                    requeue = IsResourcePaused();
                }
                catch (Exception)
                {
                    // Skip broken or unreadable media sources without disrupting other cards.
                }
                finally
                {
                    CompleteWorkItem(item, generationCancellation, requeue);
                }
            }
        }
    }

    private bool TryTakeNext(
        out CoverWorkItem item,
        out CancellationTokenSource generationCancellation)
    {
        lock (_sync)
        {
            if (_disposed || _resourcePaused || _queue.Count == 0)
            {
                item = null!;
                generationCancellation = null!;
                return false;
            }

            item = _queue.Dequeue();
            _activeGenerationCancellation = CancellationTokenSource.CreateLinkedTokenSource(
                _lifetimeCancellation.Token);
            generationCancellation = _activeGenerationCancellation;
            return true;
        }
    }

    private void CompleteWorkItem(
        CoverWorkItem item,
        CancellationTokenSource generationCancellation,
        bool requeue)
    {
        lock (_sync)
        {
            if (ReferenceEquals(_activeGenerationCancellation, generationCancellation))
            {
                _activeGenerationCancellation = null;
            }

            if (requeue && !_disposed)
            {
                _queue.Enqueue(item);
            }
            else
            {
                _pendingSha256.Remove(item.SourceSha256);
            }
        }

        generationCancellation.Dispose();
    }

    private bool IsResourcePaused()
    {
        lock (_sync)
        {
            return _resourcePaused;
        }
    }

    private async Task GenerateAsync(CoverWorkItem item, CancellationToken cancellationToken)
    {
        if (IsUsableThumbnail(item.OutputPath))
        {
            return;
        }

        var ffmpegPath = _resolveFfmpegPath();
        if (string.IsNullOrWhiteSpace(ffmpegPath) || !File.Exists(ffmpegPath) || !File.Exists(item.SourcePath))
        {
            return;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(item.OutputPath)!);
        var tempPath = $"{item.OutputPath}.{Guid.NewGuid():N}.tmp.jpg";
        try
        {
            var timestamp = GetTimestamp(item.DurationSeconds);
            if (!await RunFfmpegFrameAsync(ffmpegPath, item.SourcePath, timestamp, tempPath, cancellationToken)
                && timestamp > 0.1d)
            {
                await RunFfmpegFrameAsync(ffmpegPath, item.SourcePath, 0.05d, tempPath, cancellationToken);
            }

            if (IsUsableThumbnail(tempPath))
            {
                File.Move(tempPath, item.OutputPath, overwrite: true);
            }
        }
        finally
        {
            TryDeleteFile(tempPath);
        }
    }

    private static async Task<bool> RunFfmpegFrameAsync(
        string ffmpegPath,
        string sourcePath,
        double timestampSeconds,
        string tempPath,
        CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = ffmpegPath,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
        };
        startInfo.ArgumentList.Add("-hide_banner");
        startInfo.ArgumentList.Add("-loglevel");
        startInfo.ArgumentList.Add("error");
        startInfo.ArgumentList.Add("-y");
        startInfo.ArgumentList.Add("-ss");
        startInfo.ArgumentList.Add(timestampSeconds.ToString("0.###", CultureInfo.InvariantCulture));
        startInfo.ArgumentList.Add("-i");
        startInfo.ArgumentList.Add(sourcePath);
        startInfo.ArgumentList.Add("-frames:v");
        startInfo.ArgumentList.Add("1");
        startInfo.ArgumentList.Add("-vf");
        startInfo.ArgumentList.Add($"scale={CoverWidth}:{CoverHeight}:force_original_aspect_ratio=decrease");
        startInfo.ArgumentList.Add("-q:v");
        startInfo.ArgumentList.Add("4");
        startInfo.ArgumentList.Add(tempPath);

        using var process = Process.Start(startInfo);
        if (process is null)
        {
            return false;
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        try
        {
            var errorDrain = process.StandardError.ReadToEndAsync(timeout.Token);
            await process.WaitForExitAsync(timeout.Token);
            await errorDrain;
            return process.ExitCode == 0 && IsUsableThumbnail(tempPath);
        }
        catch (OperationCanceledException)
        {
            TryKill(process);
            if (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            return false;
        }
    }

    private static bool TryNormalizeSha256(string? value, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var trimmed = value.Trim();
        if (trimmed.Length != 64 || trimmed.AsSpan().IndexOfAnyExcept("0123456789abcdefABCDEF") >= 0)
        {
            return false;
        }

        normalized = trimmed.ToLowerInvariant();
        return true;
    }

    private static bool IsUsableThumbnail(string path)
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

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (InvalidOperationException)
        {
        }
        catch (System.ComponentModel.Win32Exception)
        {
        }
    }

    public async ValueTask DisposeAsync()
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _queue.Clear();
            _pendingSha256.Clear();
            _activeGenerationCancellation?.Cancel();
        }

        _lifetimeCancellation.Cancel();
        try
        {
            await _worker;
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            _queueSignal.Dispose();
            _lifetimeCancellation.Dispose();
        }
    }

    private sealed record CoverWorkItem(
        Guid ProjectId,
        string SourcePath,
        string SourceSha256,
        double DurationSeconds,
        string OutputPath);
}
