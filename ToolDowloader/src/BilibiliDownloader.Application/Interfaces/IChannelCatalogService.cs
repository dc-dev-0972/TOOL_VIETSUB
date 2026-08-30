using BilibiliDownloader.Application.DTOs;
using BilibiliDownloader.Domain.Entities;
using BilibiliDownloader.Domain.Enums;

namespace BilibiliDownloader.Application.Interfaces;

public interface IChannelCatalogService
{
    Task<BilibiliChannel> UpsertChannelAsync(
        BilibiliChannelDto channel,
        CancellationToken cancellationToken = default);

    Task<ChannelScanSession> StartScanAsync(
        Guid channelId,
        ChannelScanMode mode,
        CancellationToken cancellationToken = default);

    Task<(int Added, int Existing)> UpsertItemsAsync(
        Guid channelId,
        IReadOnlyList<ChannelCatalogItem> items,
        DateTime seenAtUtc,
        CancellationToken cancellationToken = default);

    Task UpdateScanAsync(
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
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<BilibiliChannel>> GetChannelsAsync(
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ChannelCatalogItem>> GetItemsAsync(
        Guid channelId,
        string? search = null,
        ChannelCatalogState? state = null,
        int maximumCount = 20_000,
        CancellationToken cancellationToken = default);

    Task MarkInterruptedAsync(CancellationToken cancellationToken = default);
}
