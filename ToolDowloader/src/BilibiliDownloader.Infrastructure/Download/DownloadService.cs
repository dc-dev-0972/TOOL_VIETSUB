using BilibiliDownloader.Application.DTOs;
using BilibiliDownloader.Application.Errors;
using BilibiliDownloader.Application.Interfaces;
using BilibiliDownloader.Domain.Enums;
using Microsoft.Extensions.Logging;

namespace BilibiliDownloader.Infrastructure.Download;

public sealed class DownloadService(
    IHttpDownloadClient downloadClient,
    IFFmpegService ffmpegService,
    IFFmpegProvisioningService ffmpegProvisioningService,
    IFileService fileService,
    ISettingsService settingsService,
    IBilibiliService bilibiliService,
    IQualitySelectionService qualitySelectionService,
    ILogger<DownloadService> logger) : IDownloadService
{
    public async Task DownloadAsync(
        DownloadRequestDto request,
        IProgress<DownloadProgressDto> progress,
        CancellationToken cancellationToken)
    {
        if (request.JobId == Guid.Empty || string.IsNullOrWhiteSpace(request.OutputPath))
        {
            throw new AppException(AppErrorCode.DownloadError, "Download request chưa có output path hợp lệ.");
        }

        var settings = await settingsService.GetAsync(cancellationToken).ConfigureAwait(false);
        if (request.Stream.FileSize > settings.MaxFileSizeBytes)
        {
            throw new AppException(
                AppErrorCode.FileTooLarge,
                "Video vượt quá giới hạn kích thước đã cấu hình.");
        }

        if (!string.IsNullOrWhiteSpace(request.Stream.AudioUrl))
        {
            progress.Report(new DownloadProgressDto
            {
                JobId = request.JobId,
                Stage = DownloadStage.Resolving,
                Percentage = 0,
                Message = "Đang chuẩn bị FFmpeg..."
            });
            await ffmpegProvisioningService
                .EnsureAvailableAsync(cancellationToken: cancellationToken)
                .ConfigureAwait(false);
        }

        EnsureDiskSpace(request.OutputDirectory, request.Stream.FileSize);
        var jobDirectory = fileService.CreateJobTempDirectory(request.JobId, request.OutputDirectory);
        var videoPath = Path.Combine(jobDirectory, "video.part");
        var audioPath = Path.Combine(jobDirectory, "audio.part");
        var mergedPath = Path.Combine(jobDirectory, "merged.mp4");
        var progressState = new TransferState(
            request.Stream.VideoFileSize,
            request.Stream.AudioFileSize,
            !string.IsNullOrWhiteSpace(request.Stream.AudioUrl));
        Task<BilibiliStreamDto>? refreshedStreamTask = null;
        var refreshGate = new object();
        var lastLoggedProgressBucket = -1;
        var preservePartialFiles = false;

        try
        {
            logger.LogInformation("Download started for job {JobId} video {VideoId}", request.JobId, request.VideoId);
            var videoTask = DownloadComponentAsync(isAudio: false, videoPath, settings.MaxFileSizeBytes);
            Task<long>? audioTask = null;
            if (!string.IsNullOrWhiteSpace(request.Stream.AudioUrl))
            {
                audioTask = DownloadComponentAsync(isAudio: true, audioPath, settings.MaxFileSizeBytes);
                await Task.WhenAll(videoTask, audioTask).ConfigureAwait(false);
            }
            else
            {
                await videoTask.ConfigureAwait(false);
            }

            var videoBytes = await videoTask.ConfigureAwait(false);
            var audioBytes = audioTask is null ? 0 : await audioTask.ConfigureAwait(false);
            if (videoBytes + audioBytes > settings.MaxFileSizeBytes)
            {
                throw new AppException(
                    AppErrorCode.FileTooLarge,
                    "Tổng dung lượng video và audio vượt quá giới hạn đã cấu hình.");
            }

            if (audioTask is not null)
            {
                progress.Report(new DownloadProgressDto
                {
                    JobId = request.JobId,
                    Stage = DownloadStage.Merging,
                    DownloadedBytes = videoBytes + audioBytes,
                    TotalBytes = videoBytes + audioBytes,
                    Percentage = 92,
                    Message = "Đang ghép video và audio..."
                });
                var mergeProgress = new InlineProgress<double>(fraction => progress.Report(new DownloadProgressDto
                {
                    JobId = request.JobId,
                    Stage = DownloadStage.Merging,
                    DownloadedBytes = videoBytes + audioBytes,
                    TotalBytes = videoBytes + audioBytes,
                    Percentage = 92 + (Math.Clamp(fraction, 0, 1) * 6),
                    Message = $"Đang ghép video và audio: {fraction * 100:0}%"
                }));
                await ffmpegService.MergeVideoAudioAsync(
                    videoPath,
                    audioPath,
                    mergedPath,
                    cancellationToken,
                    request.Duration,
                    mergeProgress).ConfigureAwait(false);
            }
            else
            {
                File.Move(videoPath, mergedPath, overwrite: false);
            }

            progress.Report(new DownloadProgressDto
            {
                JobId = request.JobId,
                Stage = DownloadStage.Finalizing,
                DownloadedBytes = videoBytes + audioBytes,
                TotalBytes = videoBytes + audioBytes,
                Percentage = 98,
                Message = "Đang hoàn tất file..."
            });
            File.Move(mergedPath, request.OutputPath, overwrite: false);
            progress.Report(new DownloadProgressDto
            {
                JobId = request.JobId,
                Stage = DownloadStage.Completed,
                DownloadedBytes = videoBytes + audioBytes,
                TotalBytes = videoBytes + audioBytes,
                Percentage = 100,
                Message = "Hoàn tất"
            });
            logger.LogInformation("Download completed for job {JobId}", request.JobId);
        }
        catch (OperationCanceledException)
        {
            preservePartialFiles = request.PreservePartialOnCancellation;
            logger.LogInformation("Download cancelled for job {JobId}", request.JobId);
            throw;
        }
        catch (IOException exception) when (IsDiskFull(exception))
        {
            throw new AppException(AppErrorCode.DiskFull, "Ổ đĩa không còn đủ dung lượng.", exception);
        }
        finally
        {
            if (settings.DeleteTemporaryFiles && !preservePartialFiles)
            {
                try
                {
                    await fileService.CleanupJobTempDirectoryAsync(
                        request.JobId,
                        request.OutputDirectory,
                        CancellationToken.None).ConfigureAwait(false);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    logger.LogWarning(exception, "Unable to clean temp files for job {JobId}", request.JobId);
                }
            }
        }

        async Task<long> DownloadComponentAsync(bool isAudio, string destinationPath, long maximumBytes)
        {
            var initialUrls = GetUrls(request.Stream, isAudio);
            try
            {
                return await DownloadFromUrlsAsync(initialUrls, destinationPath, maximumBytes, isAudio)
                    .ConfigureAwait(false);
            }
            catch (AppException exception) when (exception.Code == AppErrorCode.VideoNotAvailable)
            {
                logger.LogInformation(
                    "Refreshing expired media URLs for job {JobId}",
                    request.JobId);
                Task<BilibiliStreamDto> refreshTask;
                lock (refreshGate)
                {
                    refreshedStreamTask ??= RefreshStreamAsync();
                    refreshTask = refreshedStreamTask;
                }

                var refreshed = await refreshTask.ConfigureAwait(false);
                return await DownloadFromUrlsAsync(GetUrls(refreshed, isAudio), destinationPath, maximumBytes, isAudio)
                    .ConfigureAwait(false);
            }
        }

        Task<long> DownloadFromUrlsAsync(
            IReadOnlyList<string> urls,
            string destinationPath,
            long maximumBytes,
            bool isAudio)
        {
            var transferProgress = new InlineProgress<TransferProgress>(value =>
            {
                var snapshot = progressState.Update(isAudio, value);
                var stage = isAudio ? DownloadStage.DownloadingAudio : DownloadStage.DownloadingVideo;
                progress.Report(new DownloadProgressDto
                {
                    JobId = request.JobId,
                    Stage = stage,
                    DownloadedBytes = snapshot.DownloadedBytes,
                    TotalBytes = snapshot.TotalBytes,
                    Percentage = snapshot.Percentage,
                    SpeedBytesPerSecond = snapshot.Speed,
                    RemainingTime = snapshot.Remaining
                });
                var bucket = (int)(snapshot.Percentage / 10);
                if (bucket > Volatile.Read(ref lastLoggedProgressBucket))
                {
                    Volatile.Write(ref lastLoggedProgressBucket, bucket);
                    logger.LogInformation(
                        "Download progress for job {JobId}: {Percentage:0}%",
                        request.JobId,
                        snapshot.Percentage);
                }
            });
            return downloadClient.DownloadFileAsync(
                urls,
                destinationPath,
                maximumBytes,
                settings.MaxRetryCount,
                TimeSpan.FromSeconds(settings.NetworkTimeoutSeconds),
                transferProgress,
                cancellationToken);
        }

        async Task<BilibiliStreamDto> RefreshStreamAsync()
        {
            var video = await bilibiliService.AnalyzeAsync(request.SourceUrl, cancellationToken).ConfigureAwait(false);
            return video.Streams.FirstOrDefault(stream => stream.Id == request.Stream.Id) ??
                   video.Streams.FirstOrDefault(stream => stream.QualityId == request.Stream.QualityId) ??
                   qualitySelectionService.SelectBest(video.Streams, HeightToQuality(request.Stream.Height));
        }
    }

    private static IReadOnlyList<string> GetUrls(BilibiliStreamDto stream, bool audio)
    {
        var candidates = audio ? stream.AudioUrls : stream.VideoUrls;
        var primary = audio ? stream.AudioUrl : stream.VideoUrl;
        return candidates
            .Prepend(primary ?? string.Empty)
            .Where(url => !string.IsNullOrWhiteSpace(url))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static void EnsureDiskSpace(string outputDirectory, long? expectedBytes)
    {
        var root = Path.GetPathRoot(Path.GetFullPath(outputDirectory));
        if (string.IsNullOrWhiteSpace(root))
        {
            throw new AppException(AppErrorCode.DownloadError, "Không xác định được ổ đĩa output.");
        }

        long required;
        try
        {
            required = expectedBytes is > 0
                ? checked((expectedBytes.Value * 2) + (256L * 1024 * 1024))
                : 512L * 1024 * 1024;
        }
        catch (OverflowException)
        {
            required = long.MaxValue;
        }

        if (new DriveInfo(root).AvailableFreeSpace < required)
        {
            throw new AppException(
                AppErrorCode.DiskFull,
                "Ổ đĩa không đủ dung lượng cho file tải xuống và dữ liệu ghép tạm.");
        }
    }

    private static VideoQuality HeightToQuality(int height) => height switch
    {
        >= 4320 => VideoQuality.P4320,
        >= 2160 => VideoQuality.P2160,
        >= 1440 => VideoQuality.P1440,
        >= 1080 => VideoQuality.P1080,
        >= 720 => VideoQuality.P720,
        >= 480 => VideoQuality.P480,
        >= 360 => VideoQuality.P360,
        _ => VideoQuality.P240
    };

    private static bool IsDiskFull(IOException exception) =>
        (exception.HResult & 0xFFFF) is 0x27 or 0x70;

    private sealed class TransferState
    {
        private readonly object _gate = new();
        private readonly bool _hasAudio;
        private long _videoBytes;
        private long _audioBytes;
        private long? _videoTotal;
        private long? _audioTotal;
        private double _videoSpeed;
        private double _audioSpeed;

        public TransferState(long? expectedVideoBytes, long? expectedAudioBytes, bool hasAudio)
        {
            _videoTotal = expectedVideoBytes;
            _audioTotal = expectedAudioBytes;
            _hasAudio = hasAudio;
        }

        public AggregateProgress Update(bool audio, TransferProgress value)
        {
            lock (_gate)
            {
                if (audio)
                {
                    _audioBytes = value.DownloadedBytes;
                    _audioTotal = value.TotalBytes ?? _audioTotal;
                    _audioSpeed = value.SpeedBytesPerSecond;
                }
                else
                {
                    _videoBytes = value.DownloadedBytes;
                    _videoTotal = value.TotalBytes ?? _videoTotal;
                    _videoSpeed = value.SpeedBytesPerSecond;
                }

                var downloaded = _videoBytes + _audioBytes;
                long? total = _videoTotal is > 0 && (!_hasAudio || _audioTotal is > 0)
                    ? _videoTotal + (_audioTotal ?? 0)
                    : null;
                var speed = _videoSpeed + _audioSpeed;
                var percentage = total is > 0
                    ? Math.Clamp(downloaded / (double)total.Value * 90, 0, 90)
                    : 0;
                TimeSpan? remaining = total is > 0 && speed > 0
                    ? TimeSpan.FromSeconds(Math.Max(0, total.Value - downloaded) / speed)
                    : null;
                return new AggregateProgress(downloaded, total, percentage, speed, remaining);
            }
        }
    }

    private sealed record AggregateProgress(
        long DownloadedBytes,
        long? TotalBytes,
        double Percentage,
        double Speed,
        TimeSpan? Remaining);

    private sealed class InlineProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }
}
