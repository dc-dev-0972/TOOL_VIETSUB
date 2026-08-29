using BilibiliDownloader.Application.DTOs;
using BilibiliDownloader.Application.Errors;
using BilibiliDownloader.Application.Interfaces;
using BilibiliDownloader.Application.Services;
using BilibiliDownloader.Domain.Entities;
using BilibiliDownloader.Domain.Enums;
using BilibiliDownloader.Infrastructure.Download;
using BilibiliDownloader.Tests.FFmpeg;
using BilibiliDownloader.Tests.Storage;
using Microsoft.Extensions.Logging.Abstractions;

namespace BilibiliDownloader.Tests.Download;

public sealed class DownloadServiceLongVideoTests
{
    [Fact]
    public async Task DownloadAsync_VideoAndAudio_DownloadsBothStreamsConcurrently()
    {
        using var directory = new TemporaryDirectory();
        var client = new ConcurrentDownloadClient();
        var stream = CreateStream(
            "https://media.test/video",
            "https://media.test/audio");
        var service = CreateService(directory.Path, client, new StaticBilibiliService(stream));
        var request = CreateRequest(directory.Path, stream);

        await service.DownloadAsync(
            request,
            new InlineProgress<DownloadProgressDto>(_ => { }),
            CancellationToken.None);

        Assert.Equal(2, client.MaximumActive);
        Assert.True(File.Exists(request.OutputPath));
    }

    [Fact]
    public async Task DownloadAsync_ExpiredUrl_RefreshesStreamAndContinues()
    {
        using var directory = new TemporaryDirectory();
        var expired = CreateStream("https://media.test/expired", null);
        var fresh = CreateStream("https://media.test/fresh", null);
        var client = new RefreshingDownloadClient();
        var bilibili = new StaticBilibiliService(fresh);
        var service = CreateService(directory.Path, client, bilibili);
        var request = CreateRequest(directory.Path, expired);

        await service.DownloadAsync(
            request,
            new InlineProgress<DownloadProgressDto>(_ => { }),
            CancellationToken.None);

        Assert.Equal(1, bilibili.Calls);
        Assert.Equal(
            ["https://media.test/expired", "https://media.test/fresh"],
            client.RequestedUrls);
        Assert.True(File.Exists(request.OutputPath));
    }

    private static DownloadService CreateService(
        string root,
        IHttpDownloadClient client,
        IBilibiliService bilibiliService)
    {
        var settings = new TestSettingsService(new AppSettings
        {
            DownloadFolder = root,
            DeleteTemporaryFiles = true,
            MaxRetryCount = 0,
            MaxFileSizeBytes = 1024 * 1024
        });
        return new DownloadService(
            client,
            new MergeFFmpegService(),
            new AvailableProvisioningService(),
            new TestFileService(root),
            settings,
            bilibiliService,
            new QualitySelectionService(),
            NullLogger<DownloadService>.Instance);
    }

    private static DownloadRequestDto CreateRequest(string directory, BilibiliStreamDto stream) => new()
    {
        JobId = Guid.NewGuid(),
        VideoId = "BV1BLBeB9E9c",
        SourceUrl = "https://www.bilibili.com/video/BV1BLBeB9E9c/",
        Title = "Long video",
        Author = "Author",
        ThumbnailUrl = string.Empty,
        Duration = TimeSpan.FromHours(3),
        Stream = stream,
        OutputDirectory = directory,
        OutputPath = Path.Combine(directory, "output.mp4")
    };

    private static BilibiliStreamDto CreateStream(string videoUrl, string? audioUrl) => new()
    {
        Id = "80:avc",
        QualityId = 80,
        Width = 1920,
        Height = 1080,
        Quality = "1080P",
        VideoUrl = videoUrl,
        AudioUrl = audioUrl,
        VideoUrls = [videoUrl],
        AudioUrls = audioUrl is null ? [] : [audioUrl]
    };

    private sealed class ConcurrentDownloadClient : IHttpDownloadClient
    {
        private int _active;
        private int _maximumActive;

        public int MaximumActive => Volatile.Read(ref _maximumActive);

        public async Task<long> DownloadFileAsync(
            IReadOnlyList<string> urls,
            string destinationPath,
            long maximumFileSize,
            int maximumRetries,
            TimeSpan inactivityTimeout,
            IProgress<TransferProgress> progress,
            CancellationToken cancellationToken)
        {
            var active = Interlocked.Increment(ref _active);
            UpdateMaximum(active);
            try
            {
                await Task.Delay(100, cancellationToken);
                await File.WriteAllBytesAsync(destinationPath, [1, 2, 3], cancellationToken);
                progress.Report(new TransferProgress(3, 3, 30));
                return 3;
            }
            finally
            {
                Interlocked.Decrement(ref _active);
            }
        }

        private void UpdateMaximum(int value)
        {
            while (true)
            {
                var current = Volatile.Read(ref _maximumActive);
                if (current >= value ||
                    Interlocked.CompareExchange(ref _maximumActive, value, current) == current)
                {
                    return;
                }
            }
        }
    }

    private sealed class RefreshingDownloadClient : IHttpDownloadClient
    {
        public List<string> RequestedUrls { get; } = [];

        public async Task<long> DownloadFileAsync(
            IReadOnlyList<string> urls,
            string destinationPath,
            long maximumFileSize,
            int maximumRetries,
            TimeSpan inactivityTimeout,
            IProgress<TransferProgress> progress,
            CancellationToken cancellationToken)
        {
            RequestedUrls.Add(urls[0]);
            if (urls[0].EndsWith("/expired", StringComparison.Ordinal))
            {
                throw new AppException(AppErrorCode.VideoNotAvailable, "Expired URL");
            }

            await File.WriteAllBytesAsync(destinationPath, [1, 2, 3], cancellationToken);
            progress.Report(new TransferProgress(3, 3, 30));
            return 3;
        }
    }

    private sealed class StaticBilibiliService(BilibiliStreamDto stream) : IBilibiliService
    {
        public int Calls { get; private set; }

        public Task<BilibiliVideoDto> AnalyzeAsync(string url, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(new BilibiliVideoDto
            {
                Id = "BV1BLBeB9E9c",
                SourceUrl = url,
                Title = "Long video",
                Author = "Author",
                ThumbnailUrl = string.Empty,
                Duration = TimeSpan.FromHours(3),
                Streams = [stream]
            });
        }
    }

    private sealed class MergeFFmpegService : IFFmpegService
    {
        public async Task<string> MergeVideoAudioAsync(
            string videoPath,
            string audioPath,
            string outputPath,
            CancellationToken cancellationToken,
            TimeSpan? duration = null,
            IProgress<double>? progress = null)
        {
            var video = await File.ReadAllBytesAsync(videoPath, cancellationToken);
            var audio = await File.ReadAllBytesAsync(audioPath, cancellationToken);
            await File.WriteAllBytesAsync(outputPath, [.. video, .. audio], cancellationToken);
            progress?.Report(1);
            return outputPath;
        }

        public Task<(bool IsValid, string Message)> ValidateAsync(
            string? configuredPath,
            CancellationToken cancellationToken) => Task.FromResult((true, "OK"));
    }

    private sealed class AvailableProvisioningService : IFFmpegProvisioningService
    {
        private static readonly FFmpegProvisioningResultDto Result = new()
        {
            ExecutablePath = "ffmpeg.exe",
            Version = "test",
            Source = FFmpegSource.Custom
        };

        public Task<FFmpegProvisioningResultDto?> FindAvailableAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<FFmpegProvisioningResultDto?>(Result);

        public Task<FFmpegProvisioningResultDto> EnsureAvailableAsync(
            IProgress<FFmpegProvisioningProgressDto>? progress = null,
            CancellationToken cancellationToken = default) => Task.FromResult(Result);
    }

    private sealed class InlineProgress<T>(Action<T> action) : IProgress<T>
    {
        public void Report(T value) => action(value);
    }
}
