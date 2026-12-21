using BilibiliDownloader.Application.DTOs;
using BilibiliDownloader.Application.Interfaces;
using BilibiliDownloader.Domain.Entities;
using BilibiliDownloader.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace BilibiliDownloader.Infrastructure.Database;

public sealed class ChannelCatalogService(IDbContextFactory<AppDbContext> contextFactory)
    : IChannelCatalogService
{
    public async Task<BilibiliChannel> UpsertChannelAsync(
        BilibiliChannelDto channel,
        CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var existing = await context.Channels
            .SingleOrDefaultAsync(
                item => item.RemoteChannelId == channel.ChannelId,
                cancellationToken)
            .ConfigureAwait(false);
        if (existing is null)
        {
            existing = new BilibiliChannel
            {
                Id = Guid.NewGuid(),
                RemoteChannelId = channel.ChannelId,
                CanonicalUrl = channel.CanonicalUrl,
                DisplayName = channel.DisplayName,
                AvatarUrl = channel.AvatarUrl,
                ReportedVideoCount = channel.ReportedVideoCount,
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            };
            context.Channels.Add(existing);
        }
        else
        {
            existing.CanonicalUrl = channel.CanonicalUrl;
            existing.DisplayName = channel.DisplayName;
            existing.AvatarUrl = channel.AvatarUrl;
            existing.ReportedVideoCount = channel.ReportedVideoCount;
            existing.UpdatedAtUtc = now;
        }

        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Clone(existing);
    }

    public async Task<ChannelScanSession> StartScanAsync(
        Guid channelId,
        ChannelScanMode mode,
        CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var channel = await context.Channels.FindAsync([channelId], cancellationToken).ConfigureAwait(false) ??
            throw new InvalidOperationException("Channel does not exist in the catalog.");
        var session = await context.ChannelScanSessions
            .Where(item => item.ChannelId == channelId &&
                           item.Mode == mode &&
                           (item.Status == ChannelScanStatus.Interrupted ||
                            item.Status == ChannelScanStatus.CoolingDown))
            .OrderByDescending(item => item.StartedAtUtc)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (session is null)
        {
            session = new ChannelScanSession
            {
                Id = Guid.NewGuid(),
                ChannelId = channelId,
                Mode = mode,
                Status = ChannelScanStatus.Scanning,
                NextPageNumber = 1,
                StartedAtUtc = now
            };
            context.ChannelScanSessions.Add(session);
        }
        else
        {
            session.Status = ChannelScanStatus.Scanning;
            session.CompletedAtUtc = null;
            session.ErrorCode = null;
            session.ErrorMessage = null;
        }

        channel.LastScanStartedAtUtc = now;
        channel.LastScanStatus = ChannelScanStatus.Scanning;
        channel.UpdatedAtUtc = now;
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return session;
    }

    public async Task<(int Added, int Existing)> UpsertItemsAsync(
        Guid channelId,
        IReadOnlyList<ChannelCatalogItem> items,
        DateTime seenAtUtc,
        CancellationToken cancellationToken = default)
    {
        if (items.Count == 0)
        {
            return (0, 0);
        }

        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var bvids = items.Select(item => item.Bvid).Distinct(StringComparer.Ordinal).ToArray();
        var existingItems = await context.ChannelCatalogItems
            .Where(item => item.ChannelId == channelId && bvids.Contains(item.Bvid))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var existingByKey = existingItems.ToDictionary(
            item => (item.Bvid, item.PageNumber),
            item => item);
        var added = 0;
        var existing = 0;
        foreach (var item in items)
        {
            if (existingByKey.TryGetValue((item.Bvid, item.PageNumber), out var stored))
            {
                stored.Title = item.Title;
                stored.PartTitle = item.PartTitle;
                stored.Author = item.Author;
                stored.ThumbnailUrl = item.ThumbnailUrl;
                stored.SourceUrl = item.SourceUrl;
                stored.DurationSeconds = item.DurationSeconds;
                stored.PublishedAtUtc = item.PublishedAtUtc;
                stored.IsMultipart = item.IsMultipart;
                stored.LastSeenAtUtc = seenAtUtc;
                stored.UpdatedAtUtc = seenAtUtc;
                existing++;
                continue;
            }

            item.Id = item.Id == Guid.Empty ? Guid.NewGuid() : item.Id;
            item.ChannelId = channelId;
            item.LastSeenAtUtc = seenAtUtc;
            item.CreatedAtUtc = item.CreatedAtUtc == default ? seenAtUtc : item.CreatedAtUtc;
            item.UpdatedAtUtc = seenAtUtc;
            context.ChannelCatalogItems.Add(item);
            existingByKey[(item.Bvid, item.PageNumber)] = item;
            added++;
        }

        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return (added, existing);
    }

    public async Task UpdateScanAsync(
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
        CancellationToken cancellationToken = default)
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var session = await context.ChannelScanSessions
            .SingleOrDefaultAsync(item => item.Id == sessionId, cancellationToken)
            .ConfigureAwait(false);
        if (session is null)
        {
            return;
        }

        session.Status = status;
        session.NextPageNumber = Math.Max(1, nextPageNumber);
        session.PagesScanned = pagesScanned;
        session.VideosDiscovered = videosDiscovered;
        session.PartsDiscovered = partsDiscovered;
        session.NewItems = newItems;
        session.DuplicateItems = duplicateItems;
        session.ErrorCode = errorCode;
        session.ErrorMessage = errorMessage;
        var terminal = status is ChannelScanStatus.Completed or ChannelScanStatus.Cancelled or ChannelScanStatus.Failed;
        if (terminal)
        {
            session.CompletedAtUtc = DateTime.UtcNow;
        }

        var channel = await context.Channels.FindAsync([session.ChannelId], cancellationToken).ConfigureAwait(false);
        if (channel is not null)
        {
            channel.LastScanStatus = status;
            channel.UpdatedAtUtc = DateTime.UtcNow;
            if (terminal)
            {
                channel.LastScanCompletedAtUtc = DateTime.UtcNow;
            }
        }

        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<BilibiliChannel>> GetChannelsAsync(
        CancellationToken cancellationToken = default)
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        return await context.Channels
            .AsNoTracking()
            .OrderBy(item => item.DisplayName)
            .ToArrayAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<ChannelCatalogItem>> GetItemsAsync(
        Guid channelId,
        string? search = null,
        ChannelCatalogState? state = null,
        int maximumCount = 20_000,
        CancellationToken cancellationToken = default)
    {
        maximumCount = Math.Clamp(maximumCount, 1, 100_000);
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var query = context.ChannelCatalogItems
            .AsNoTracking()
            .Where(item => item.ChannelId == channelId);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(item =>
                item.Title.Contains(term) ||
                item.PartTitle.Contains(term) ||
                item.Bvid.Contains(term));
        }

        if (state is not null)
        {
            query = query.Where(item => item.CatalogState == state.Value);
        }

        return await query
            .OrderByDescending(item => item.PublishedAtUtc)
            .ThenBy(item => item.Bvid)
            .ThenBy(item => item.PageNumber)
            .Take(maximumCount)
            .ToArrayAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task MarkInterruptedAsync(CancellationToken cancellationToken = default)
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var activeScans = await context.ChannelScanSessions
            .Where(item => item.Status == ChannelScanStatus.ResolvingChannel ||
                           item.Status == ChannelScanStatus.Scanning ||
                           item.Status == ChannelScanStatus.CoolingDown)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        foreach (var scan in activeScans)
        {
            scan.Status = ChannelScanStatus.Interrupted;
            scan.CompletedAtUtc = DateTime.UtcNow;
            scan.ErrorCode = "INTERRUPTED";
            scan.ErrorMessage = "Ứng dụng đã đóng trước khi quét hoàn tất.";
        }

        var activePlans = await context.ChannelDownloadPlans
            .Where(item => item.Status == ChannelDownloadPlanStatus.Created ||
                           item.Status == ChannelDownloadPlanStatus.Running)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        foreach (var plan in activePlans)
        {
            plan.Status = ChannelDownloadPlanStatus.Interrupted;
        }

        var activeItems = await context.ChannelDownloadPlanItems
            .Where(item => (item.Status == ChannelPlanItemStatus.Queued && item.DownloadJobId != null) ||
                           item.Status == ChannelPlanItemStatus.Resolving ||
                           item.Status == ChannelPlanItemStatus.Downloading ||
                           item.Status == ChannelPlanItemStatus.Merging)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        foreach (var item in activeItems)
        {
            item.Status = ChannelPlanItemStatus.Interrupted;
            item.LastErrorCode = "INTERRUPTED";
            item.LastErrorMessage = "Ứng dụng đã đóng trước khi tải hoàn tất.";
            item.UpdatedAtUtc = DateTime.UtcNow;
        }

        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    private static BilibiliChannel Clone(BilibiliChannel source) => new()
    {
        Id = source.Id,
        RemoteChannelId = source.RemoteChannelId,
        CanonicalUrl = source.CanonicalUrl,
        DisplayName = source.DisplayName,
        AvatarUrl = source.AvatarUrl,
        ReportedVideoCount = source.ReportedVideoCount,
        LastScanStartedAtUtc = source.LastScanStartedAtUtc,
        LastScanCompletedAtUtc = source.LastScanCompletedAtUtc,
        LastScanStatus = source.LastScanStatus,
        CreatedAtUtc = source.CreatedAtUtc,
        UpdatedAtUtc = source.UpdatedAtUtc
    };
}
