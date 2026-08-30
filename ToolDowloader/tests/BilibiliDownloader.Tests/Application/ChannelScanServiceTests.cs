using BilibiliDownloader.Application.DTOs;
using BilibiliDownloader.Application.Errors;
using BilibiliDownloader.Application.Interfaces;
using BilibiliDownloader.Application.Services;
using BilibiliDownloader.Domain.Entities;
using BilibiliDownloader.Domain.Enums;
using BilibiliDownloader.Domain.Models;
using Microsoft.Extensions.Logging.Abstractions;

namespace BilibiliDownloader.Tests.Application;

public sealed class ChannelScanServiceTests
{
    [Fact]
    public async Task ScanAsync_MultiplePagesAndMultipart_UpsertsEveryPartWithoutDuplicates()
    {
        var catalog = new MemoryCatalogService();
        var service = new ChannelScanService(
            new FixedParser(),
            new FixedResolver(),
            catalog,
            new ChannelScanPolicy(
                PageSize: 2,
                RequestDelayMilliseconds: 0,
                DetailRequestDelayMilliseconds: 0,
                MaximumPages: 10),
            NullLogger<ChannelScanService>.Instance);

        var first = await service.ScanAsync("2", ChannelScanMode.Full);
        var second = await service.ScanAsync("2", ChannelScanMode.Incremental);

        Assert.Equal(3, first.VideosDiscovered);
        Assert.Equal(4, first.PartsDiscovered);
        Assert.Equal(4, first.NewItems);
        Assert.Equal(0, second.NewItems);
        Assert.Equal(4, catalog.Items.Count);
        Assert.Contains(catalog.Items.Values, item => item.Bvid == "BV0000000001" && item.PageNumber == 2);
    }

    [Fact]
    public async Task ScanAsync_RateLimitedPage_RetriesAndCompletes()
    {
        var resolver = new RateLimitedOnceResolver();
        var service = new ChannelScanService(
            new FixedParser(),
            resolver,
            new MemoryCatalogService(),
            new ChannelScanPolicy(
                PageSize: 2,
                RequestDelayMilliseconds: 0,
                DetailRequestDelayMilliseconds: 0,
                MaximumRetries: 1,
                RetryBaseDelayMilliseconds: 1,
                RateLimitRetryBaseDelayMilliseconds: 1),
            NullLogger<ChannelScanService>.Instance);

        var result = await service.ScanAsync("2", ChannelScanMode.Full);

        Assert.Equal(2, resolver.PageRequestCount);
        Assert.Equal(1, result.VideosDiscovered);
    }

    private sealed class FixedParser : IBilibiliChannelUrlParser
    {
        public BilibiliChannelInput Parse(string input) => new(
            2,
            true,
            "https://space.bilibili.com/2/video");
    }

    private sealed class FixedResolver : IBilibiliChannelResolver
    {
        public Task<BilibiliChannelDto> ResolveChannelAsync(
            BilibiliChannelInput input,
            CancellationToken cancellationToken) => Task.FromResult(new BilibiliChannelDto
            {
                ChannelId = 2,
                CanonicalUrl = "https://space.bilibili.com/2/video",
                DisplayName = "Test channel",
                ReportedVideoCount = 3
            });

        public Task<BilibiliChannelPageDto> GetVideosPageAsync(
            long channelId,
            int pageNumber,
            int pageSize,
            CancellationToken cancellationToken)
        {
            IReadOnlyList<BilibiliChannelVideoDto> items = pageNumber switch
            {
                1 =>
                [
                    Video("BV0000000001", true),
                    Video("BV0000000002", false)
                ],
                2 => [Video("BV0000000003", false)],
                _ => []
            };
            return Task.FromResult(new BilibiliChannelPageDto
            {
                PageNumber = pageNumber,
                PageSize = pageSize,
                TotalItems = 3,
                Items = items
            });
        }

        public Task<IReadOnlyList<BilibiliVideoPartDto>> GetVideoPartsAsync(
            string bvid,
            CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<BilibiliVideoPartDto>>(
            bvid == "BV0000000001"
                ?
                [
                    new() { PageNumber = 1, PartTitle = "Part 1", DurationSeconds = 10 },
                    new() { PageNumber = 2, PartTitle = "Part 2", DurationSeconds = 20 }
                ]
                : [new() { PageNumber = 1, PartTitle = bvid, DurationSeconds = 30 }]);

        private static BilibiliChannelVideoDto Video(string bvid, bool multipart) => new()
        {
            Bvid = bvid,
            Title = bvid,
            DurationSeconds = 30,
            IsMultipart = multipart
        };
    }

    private sealed class RateLimitedOnceResolver : IBilibiliChannelResolver
    {
        public int PageRequestCount { get; private set; }

        public Task<BilibiliChannelDto> ResolveChannelAsync(
            BilibiliChannelInput input,
            CancellationToken cancellationToken) => Task.FromResult(new BilibiliChannelDto
            {
                ChannelId = 2,
                CanonicalUrl = "https://space.bilibili.com/2/video",
                DisplayName = "Rate limited channel",
                ReportedVideoCount = 1
            });

        public Task<BilibiliChannelPageDto> GetVideosPageAsync(
            long channelId,
            int pageNumber,
            int pageSize,
            CancellationToken cancellationToken)
        {
            PageRequestCount++;
            if (PageRequestCount == 1)
            {
                throw new AppException(AppErrorCode.RateLimited, "Rate limited");
            }

            return Task.FromResult(new BilibiliChannelPageDto
            {
                PageNumber = pageNumber,
                PageSize = pageSize,
                TotalItems = 1,
                Items =
                [
                    new BilibiliChannelVideoDto
                    {
                        Bvid = "BV0000000001",
                        Title = "Video after retry",
                        DurationSeconds = 30
                    }
                ]
            });
        }

        public Task<IReadOnlyList<BilibiliVideoPartDto>> GetVideoPartsAsync(
            string bvid,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<BilibiliVideoPartDto>>(
                [new() { PageNumber = 1, PartTitle = "Video after retry", DurationSeconds = 30 }]);
    }

    private sealed class MemoryCatalogService : IChannelCatalogService
    {
        private readonly Guid _channelId = Guid.NewGuid();
        public Dictionary<(string Bvid, int Page), ChannelCatalogItem> Items { get; } = [];

        public Task<BilibiliChannel> UpsertChannelAsync(
            BilibiliChannelDto channel,
            CancellationToken cancellationToken = default) => Task.FromResult(new BilibiliChannel
            {
                Id = _channelId,
                RemoteChannelId = channel.ChannelId,
                CanonicalUrl = channel.CanonicalUrl,
                DisplayName = channel.DisplayName
            });

        public Task<ChannelScanSession> StartScanAsync(
            Guid channelId,
            ChannelScanMode mode,
            CancellationToken cancellationToken = default) => Task.FromResult(new ChannelScanSession
            {
                Id = Guid.NewGuid(),
                ChannelId = channelId,
                Mode = mode,
                Status = ChannelScanStatus.Scanning,
                StartedAtUtc = DateTime.UtcNow
            });

        public Task<(int Added, int Existing)> UpsertItemsAsync(
            Guid channelId,
            IReadOnlyList<ChannelCatalogItem> items,
            DateTime seenAtUtc,
            CancellationToken cancellationToken = default)
        {
            var added = 0;
            var existing = 0;
            foreach (var item in items)
            {
                if (Items.ContainsKey((item.Bvid, item.PageNumber)))
                {
                    existing++;
                }
                else
                {
                    Items[(item.Bvid, item.PageNumber)] = item;
                    added++;
                }
            }

            return Task.FromResult((added, existing));
        }

        public Task UpdateScanAsync(
            Guid sessionId,
            ChannelScanStatus status,
            int nextPageNumber,
            int pagesScanned,
            int videosDiscovered,
            int partsDiscovered,
            int newItems,
            int duplicateItems,
            string? errorCode = null,
            string? errorMessage = null,
            CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task<IReadOnlyList<BilibiliChannel>> GetChannelsAsync(
            CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<BilibiliChannel>>([]);

        public Task<IReadOnlyList<ChannelCatalogItem>> GetItemsAsync(
            Guid channelId,
            string? search = null,
            ChannelCatalogState? state = null,
            int maximumCount = 20_000,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ChannelCatalogItem>>(Items.Values.ToArray());

        public Task MarkInterruptedAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
