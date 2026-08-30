using BilibiliDownloader.Application.DTOs;
using BilibiliDownloader.Application.Interfaces;
using BilibiliDownloader.Domain.Entities;
using BilibiliDownloader.Domain.Enums;
using BilibiliDownloader.Domain.Models;
using BilibiliDownloader.Infrastructure.Database;
using BilibiliDownloader.Infrastructure.Download;
using BilibiliDownloader.Infrastructure.Storage;
using BilibiliDownloader.Tests.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace BilibiliDownloader.Tests.Download;

public sealed class ChannelDownloadCoordinatorTests
{
    [Fact]
    public async Task CreatePlan_SkipCompleted_CreatesDurableIdempotentItems()
    {
        using var directory = new TemporaryDirectory();
        var factory = CreateFactory(directory.Path);
        await using (var setup = await factory.CreateDbContextAsync())
        {
            await setup.Database.EnsureCreatedAsync();
        }

        var catalogService = new ChannelCatalogService(factory);
        var channel = await catalogService.UpsertChannelAsync(new BilibiliChannelDto
        {
            ChannelId = 2,
            CanonicalUrl = "https://space.bilibili.com/2/video",
            DisplayName = "Channel"
        });
        var completedPath = Path.Combine(directory.Path, "completed.mp4");
        await File.WriteAllBytesAsync(completedPath, [1, 2, 3]);
        var now = DateTime.UtcNow;
        var completed = Item(channel.Id, "BV0000000001", completedPath, now);
        var pending = Item(channel.Id, "BV0000000002", null, now);
        await catalogService.UpsertItemsAsync(channel.Id, [completed, pending], now);
        using var manager = new FakeDownloadManager();
        using var coordinator = new ChannelDownloadCoordinator(
            factory,
            manager,
            new FakeBilibiliService(),
            new FakeQualitySelectionService(),
            new FileStorageService(NullLogger<FileStorageService>.Instance),
            new ChannelScanPolicy(DownloadPlanWindowSize: 2),
            NullLogger<ChannelDownloadCoordinator>.Instance);

        var planId = await coordinator.CreatePlanAsync(new ChannelDownloadPlanRequestDto
        {
            ChannelId = channel.Id,
            CatalogItemIds = [completed.Id, pending.Id],
            OutputDirectory = directory.Path,
            SkipCompleted = true
        });

        await using var context = await factory.CreateDbContextAsync();
        var plan = await context.ChannelDownloadPlans.SingleAsync(item => item.Id == planId);
        var items = await context.ChannelDownloadPlanItems
            .Where(item => item.PlanId == planId)
            .ToArrayAsync();
        Assert.Equal(2, plan.TotalItems);
        Assert.Equal(1, plan.CompletedItems);
        Assert.Equal(2, items.Length);
        Assert.Contains(items, item => item.Status == ChannelPlanItemStatus.SkippedDuplicate);
        Assert.Contains(items, item => item.Status == ChannelPlanItemStatus.Queued);
    }

    [Fact]
    public async Task BackgroundWorker_QueuedItem_CompletesPlanAndCatalog()
    {
        using var directory = new TemporaryDirectory();
        var factory = CreateFactory(directory.Path);
        await using (var setup = await factory.CreateDbContextAsync())
        {
            await setup.Database.EnsureCreatedAsync();
        }

        var catalogService = new ChannelCatalogService(factory);
        var channel = await catalogService.UpsertChannelAsync(new BilibiliChannelDto
        {
            ChannelId = 3,
            CanonicalUrl = "https://space.bilibili.com/3/video",
            DisplayName = "Worker channel"
        });
        var now = DateTime.UtcNow;
        var pending = Item(channel.Id, "BV0000000003", null, now);
        await catalogService.UpsertItemsAsync(channel.Id, [pending], now);
        using var manager = new CompletingDownloadManager(directory.Path);
        using var coordinator = new ChannelDownloadCoordinator(
            factory,
            manager,
            new WorkingBilibiliService(),
            new WorkingQualitySelectionService(),
            new FileStorageService(NullLogger<FileStorageService>.Instance),
            new ChannelScanPolicy(DownloadPlanWindowSize: 2),
            NullLogger<ChannelDownloadCoordinator>.Instance);
        await coordinator.StartAsync(CancellationToken.None);
        try
        {
            var planId = await coordinator.CreatePlanAsync(new ChannelDownloadPlanRequestDto
            {
                ChannelId = channel.Id,
                CatalogItemIds = [pending.Id],
                OutputDirectory = directory.Path
            });
            await WaitUntilAsync(async () =>
            {
                var plan = (await coordinator.GetPlansAsync()).Single(item => item.Id == planId);
                return plan.Status == ChannelDownloadPlanStatus.Completed;
            }, TimeSpan.FromSeconds(6));

            var item = Assert.Single(await catalogService.GetItemsAsync(channel.Id));
            Assert.Equal(ChannelCatalogState.Completed, item.CatalogState);
            Assert.NotNull(item.CompletedOutputPath);
            Assert.Single(manager.Requests);
            Assert.True(manager.Requests[0].PreservePartialOnCancellation);
        }
        finally
        {
            await coordinator.StopAsync(CancellationToken.None);
        }
    }

    private static ChannelCatalogItem Item(
        Guid channelId,
        string bvid,
        string? completedPath,
        DateTime now) => new()
        {
            Id = Guid.NewGuid(),
            ChannelId = channelId,
            Bvid = bvid,
            PageNumber = 1,
            Title = bvid,
            PartTitle = bvid,
            Author = "Author",
            ThumbnailUrl = string.Empty,
            SourceUrl = $"https://www.bilibili.com/video/{bvid}/",
            CatalogState = completedPath is null ? ChannelCatalogState.Discovered : ChannelCatalogState.Completed,
            CompletedOutputPath = completedPath,
            LastSeenAtUtc = now,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };

    private static TestDbContextFactory CreateFactory(string directory)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite($"Data Source={Path.Combine(directory, "test.db")};Pooling=False")
            .Options;
        return new TestDbContextFactory(options);
    }

    private sealed class TestDbContextFactory(DbContextOptions<AppDbContext> options)
        : IDbContextFactory<AppDbContext>
    {
        public AppDbContext CreateDbContext() => new(options);

        public Task<AppDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(CreateDbContext());
    }

    private sealed class FakeDownloadManager : IDownloadManager, IDisposable
    {
        public event EventHandler<DownloadJobSnapshot>? JobChanged;

        public ValueTask<Guid> EnqueueAsync(
            DownloadRequestDto request,
            CancellationToken cancellationToken = default) => ValueTask.FromResult(Guid.NewGuid());

        public bool Cancel(Guid jobId) => true;
        public IReadOnlyList<DownloadJobSnapshot> GetJobs() => [];
        public void Dispose() => GC.KeepAlive(JobChanged);
    }

    private sealed class CompletingDownloadManager(string outputDirectory) : IDownloadManager, IDisposable
    {
        public event EventHandler<DownloadJobSnapshot>? JobChanged;
        public List<DownloadRequestDto> Requests { get; } = [];

        public ValueTask<Guid> EnqueueAsync(
            DownloadRequestDto request,
            CancellationToken cancellationToken = default)
        {
            Requests.Add(request);
            var id = request.JobId == Guid.Empty ? Guid.NewGuid() : request.JobId;
            _ = Task.Run(async () =>
            {
                await Task.Delay(30, CancellationToken.None);
                var outputPath = Path.Combine(outputDirectory, $"{id:N}.mp4");
                await File.WriteAllBytesAsync(outputPath, [1, 2, 3]);
                JobChanged?.Invoke(this, Snapshot(id, DownloadStatus.Completed, outputPath));
            }, CancellationToken.None);
            return ValueTask.FromResult(id);
        }

        public bool Cancel(Guid jobId) => true;
        public IReadOnlyList<DownloadJobSnapshot> GetJobs() => [];
        public void Dispose() => GC.KeepAlive(JobChanged);

        private static DownloadJobSnapshot Snapshot(Guid id, DownloadStatus status, string outputPath) => new(
            id,
            "BV0000000003",
            "Video",
            "1080P",
            "MP4",
            status,
            DownloadStage.Completed,
            3,
            3,
            100,
            0,
            null,
            outputPath,
            null);
    }

    private sealed class FakeBilibiliService : IBilibiliService
    {
        public Task<BilibiliVideoDto> AnalyzeAsync(string url, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private sealed class FakeQualitySelectionService : IQualitySelectionService
    {
        public BilibiliStreamDto SelectBest(
            IReadOnlyList<BilibiliStreamDto> streams,
            VideoQuality preferredQuality) => throw new NotSupportedException();
    }

    private sealed class WorkingBilibiliService : IBilibiliService
    {
        public Task<BilibiliVideoDto> AnalyzeAsync(string url, CancellationToken cancellationToken) =>
            Task.FromResult(new BilibiliVideoDto
            {
                Id = "BV0000000003",
                SourceUrl = url,
                Title = "Video",
                Author = "Author",
                ThumbnailUrl = string.Empty,
                Duration = TimeSpan.FromSeconds(10),
                Streams = [WorkingQualitySelectionService.Stream]
            });
    }

    private sealed class WorkingQualitySelectionService : IQualitySelectionService
    {
        public static BilibiliStreamDto Stream { get; } = new()
        {
            Id = "80:avc",
            QualityId = 80,
            Width = 1920,
            Height = 1080,
            Quality = "1080P",
            VideoUrl = "https://video.bilivideo.com/video"
        };

        public BilibiliStreamDto SelectBest(
            IReadOnlyList<BilibiliStreamDto> streams,
            VideoQuality preferredQuality) => streams[0];
    }

    private static async Task WaitUntilAsync(
        Func<Task<bool>> condition,
        TimeSpan timeout)
    {
        using var cancellation = new CancellationTokenSource(timeout);
        while (!await condition())
        {
            await Task.Delay(30, cancellation.Token);
        }
    }
}
