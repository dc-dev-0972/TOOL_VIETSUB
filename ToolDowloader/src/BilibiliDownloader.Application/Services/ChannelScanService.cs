using System.Globalization;
using BilibiliDownloader.Application.DTOs;
using BilibiliDownloader.Application.Errors;
using BilibiliDownloader.Application.Interfaces;
using BilibiliDownloader.Domain.Entities;
using BilibiliDownloader.Domain.Enums;
using Microsoft.Extensions.Logging;

namespace BilibiliDownloader.Application.Services;

public sealed class ChannelScanService(
    IBilibiliChannelUrlParser channelUrlParser,
    IBilibiliChannelResolver channelResolver,
    IChannelCatalogService catalogService,
    ChannelScanPolicy policy,
    ILogger<ChannelScanService> logger,
    IBilibiliRateLimitCoordinator? rateLimitCoordinator = null) : IChannelScanService
{
    public async Task<ChannelScanResultDto> ScanAsync(
        string channelInput,
        ChannelScanMode mode,
        IProgress<ChannelScanProgressDto>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var parsed = channelUrlParser.Parse(channelInput);
        if (!parsed.IsValid)
        {
            throw new AppException(
                AppErrorCode.InvalidChannel,
                parsed.Error ?? "URL kênh Bilibili không hợp lệ.");
        }

        var channelDto = await ExecuteWithRetryAsync(
            () => channelResolver.ResolveChannelAsync(parsed, cancellationToken),
            "thông tin kênh",
            progress,
            cancellationToken).ConfigureAwait(false);
        var channel = await catalogService
            .UpsertChannelAsync(channelDto, cancellationToken)
            .ConfigureAwait(false);
        var session = await catalogService
            .StartScanAsync(channel.Id, mode, cancellationToken)
            .ConfigureAwait(false);

        var pageNumber = Math.Max(1, session.NextPageNumber);
        var pagesScanned = session.PagesScanned;
        var videosDiscovered = session.VideosDiscovered;
        var partsDiscovered = session.PartsDiscovered;
        var newItems = session.NewItems;
        var duplicateItems = session.DuplicateItems;
        var totalPages = 0;

        try
        {
            while (pageNumber <= policy.MaximumPages)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var currentPage = pageNumber;
                var page = await ExecuteWithRetryAsync(
                    () => channelResolver.GetVideosPageAsync(
                        channelDto.ChannelId,
                        currentPage,
                        policy.PageSize,
                        cancellationToken),
                    $"trang {currentPage}",
                    progress,
                    cancellationToken).ConfigureAwait(false);
                totalPages = page.TotalItems > 0
                    ? Math.Max(1, (int)Math.Ceiling(page.TotalItems / (double)Math.Max(1, page.PageSize)))
                    : 0;
                if (page.Items.Count == 0)
                {
                    break;
                }

                var seenAtUtc = DateTime.UtcNow;
                var catalogItems = new List<ChannelCatalogItem>(page.Items.Count);
                foreach (var video in page.Items)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var parts = await ExecuteWithRetryAsync(
                        () => channelResolver.GetVideoPartsAsync(video.Bvid, cancellationToken),
                        video.Bvid,
                        progress,
                        cancellationToken).ConfigureAwait(false);
                    if (parts.Count == 0)
                    {
                        parts = [new BilibiliVideoPartDto
                        {
                            PageNumber = 1,
                            PartTitle = video.Title,
                            DurationSeconds = video.DurationSeconds
                        }];
                    }

                    foreach (var part in parts)
                    {
                        catalogItems.Add(new ChannelCatalogItem
                        {
                            Id = Guid.NewGuid(),
                            ChannelId = channel.Id,
                            Bvid = video.Bvid,
                            PageNumber = Math.Max(1, part.PageNumber),
                            Title = video.Title,
                            PartTitle = string.IsNullOrWhiteSpace(part.PartTitle) ? video.Title : part.PartTitle,
                            Author = channelDto.DisplayName,
                            ThumbnailUrl = video.ThumbnailUrl,
                            SourceUrl = BuildVideoUrl(video.Bvid, part.PageNumber),
                            DurationSeconds = part.DurationSeconds > 0
                                ? part.DurationSeconds
                                : video.DurationSeconds,
                            PublishedAtUtc = video.PublishedAtUtc,
                            IsMultipart = parts.Count > 1,
                            CatalogState = ChannelCatalogState.Discovered,
                            LastSeenAtUtc = seenAtUtc,
                            CreatedAtUtc = seenAtUtc,
                            UpdatedAtUtc = seenAtUtc
                        });
                    }

                    if (policy.DetailRequestDelayMilliseconds > 0)
                    {
                        await Task.Delay(
                            policy.DetailRequestDelayMilliseconds,
                            cancellationToken).ConfigureAwait(false);
                    }
                }

                var upserted = await catalogService.UpsertItemsAsync(
                    channel.Id,
                    catalogItems,
                    seenAtUtc,
                    cancellationToken).ConfigureAwait(false);
                pagesScanned++;
                videosDiscovered += page.Items.Count;
                partsDiscovered += catalogItems.Count;
                newItems += upserted.Added;
                duplicateItems += upserted.Existing;
                pageNumber++;

                if (partsDiscovered > policy.MaximumItems)
                {
                    throw new AppException(
                        AppErrorCode.ChannelScanError,
                        $"Kênh vượt giới hạn an toàn {policy.MaximumItems:N0} phần video cho một phiên quét.");
                }

                await catalogService.UpdateScanAsync(
                    session.Id,
                    ChannelScanStatus.Scanning,
                    pageNumber,
                    pagesScanned,
                    videosDiscovered,
                    partsDiscovered,
                    newItems,
                    duplicateItems,
                    cancellationToken: cancellationToken).ConfigureAwait(false);
                progress?.Report(new ChannelScanProgressDto
                {
                    SessionId = session.Id,
                    Status = ChannelScanStatus.Scanning,
                    PagesScanned = pagesScanned,
                    TotalPages = totalPages,
                    VideosDiscovered = videosDiscovered,
                    PartsDiscovered = partsDiscovered,
                    NewItems = newItems,
                    Message = $"Đã quét trang {pagesScanned}/{totalPages} · {partsDiscovered:N0} phần video"
                });

                if ((totalPages > 0 && pageNumber > totalPages) || page.Items.Count < page.PageSize)
                {
                    break;
                }

                if (policy.RequestDelayMilliseconds > 0)
                {
                    await Task.Delay(policy.RequestDelayMilliseconds, cancellationToken).ConfigureAwait(false);
                }
            }

            if (pageNumber > policy.MaximumPages && (totalPages == 0 || pageNumber <= totalPages))
            {
                throw new AppException(
                    AppErrorCode.ChannelScanError,
                    $"Phiên quét vượt giới hạn an toàn {policy.MaximumPages:N0} trang.");
            }

            await catalogService.UpdateScanAsync(
                session.Id,
                ChannelScanStatus.Completed,
                pageNumber,
                pagesScanned,
                videosDiscovered,
                partsDiscovered,
                newItems,
                duplicateItems,
                cancellationToken: cancellationToken).ConfigureAwait(false);
            progress?.Report(new ChannelScanProgressDto
            {
                SessionId = session.Id,
                Status = ChannelScanStatus.Completed,
                PagesScanned = pagesScanned,
                TotalPages = totalPages,
                VideosDiscovered = videosDiscovered,
                PartsDiscovered = partsDiscovered,
                NewItems = newItems,
                Message = $"Quét hoàn tất · {newItems:N0} phần mới"
            });
            logger.LogInformation(
                "Channel scan {SessionId} completed for {ChannelId}: {Videos} videos, {Parts} parts, {NewItems} new",
                session.Id,
                channelDto.ChannelId,
                videosDiscovered,
                partsDiscovered,
                newItems);

            return new ChannelScanResultDto
            {
                SessionId = session.Id,
                ChannelCatalogId = channel.Id,
                Channel = channelDto,
                PagesScanned = pagesScanned,
                VideosDiscovered = videosDiscovered,
                PartsDiscovered = partsDiscovered,
                NewItems = newItems
            };
        }
        catch (OperationCanceledException)
        {
            await catalogService.UpdateScanAsync(
                session.Id,
                ChannelScanStatus.Interrupted,
                pageNumber,
                pagesScanned,
                videosDiscovered,
                partsDiscovered,
                newItems,
                duplicateItems,
                errorCode: "INTERRUPTED",
                errorMessage: "Phiên quét đã tạm dừng và có thể tiếp tục từ checkpoint.",
                cancellationToken: CancellationToken.None).ConfigureAwait(false);
            throw;
        }
        catch (Exception exception)
        {
            var code = exception is AppException appException
                ? appException.PublicCode
                : "CHANNEL_SCAN_ERROR";
            await catalogService.UpdateScanAsync(
                session.Id,
                ChannelScanStatus.Failed,
                pageNumber,
                pagesScanned,
                videosDiscovered,
                partsDiscovered,
                newItems,
                duplicateItems,
                errorCode: code,
                errorMessage: exception.Message,
                cancellationToken: CancellationToken.None).ConfigureAwait(false);
            logger.LogError(exception, "Channel scan {SessionId} failed", session.Id);
            throw;
        }
    }

    private static string BuildVideoUrl(string bvid, int pageNumber) => pageNumber <= 1
        ? $"https://www.bilibili.com/video/{bvid}/"
        : $"https://www.bilibili.com/video/{bvid}/?p={pageNumber}";

    private async Task<T> ExecuteWithRetryAsync<T>(
        Func<Task<T>> action,
        string operation,
        IProgress<ChannelScanProgressDto>? progress,
        CancellationToken cancellationToken)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                if (rateLimitCoordinator is not null)
                {
                    var cooldownProgress = new Progress<TimeSpan>(remaining =>
                    {
                        if (remaining <= TimeSpan.Zero)
                        {
                            return;
                        }

                        progress?.Report(new ChannelScanProgressDto
                        {
                            Status = ChannelScanStatus.CoolingDown,
                            CooldownRemaining = remaining,
                            Message = $"Bilibili đang giới hạn request · tạm dừng còn {FormatRemaining(remaining)}"
                        });
                    });
                    await rateLimitCoordinator
                        .WaitIfNeededAsync(cooldownProgress, cancellationToken)
                        .ConfigureAwait(false);
                }

                return await action().ConfigureAwait(false);
            }
            catch (AppException exception) when (
                attempt < policy.MaximumRetries &&
                exception.Code is AppErrorCode.RateLimited or
                    AppErrorCode.NetworkError or
                    AppErrorCode.Timeout)
            {
                var baseDelayMilliseconds = exception.Code == AppErrorCode.RateLimited
                    ? policy.RateLimitRetryBaseDelayMilliseconds
                    : policy.RetryBaseDelayMilliseconds;
                if (exception.Code == AppErrorCode.RateLimited && rateLimitCoordinator is not null)
                {
                    // BilibiliClient has persisted the IP-wide cooldown. The
                    // next loop waits on it; don't rotate the fingerprint or
                    // add a short delay that would immediately hit the limit.
                    logger.LogWarning(
                        "Bilibili rate limit received for {Operation}; waiting for global cooldown before retry {Attempt}/{MaximumAttempts}",
                        operation,
                        attempt + 1,
                        policy.MaximumRetries);
                    continue;
                }

                var delayMilliseconds = Math.Min(
                    60_000,
                    baseDelayMilliseconds * Math.Pow(2, attempt)) +
                    Random.Shared.Next(50, 300);
                logger.LogWarning(
                    "Retrying channel operation {Operation} after {ErrorCode}; attempt {Attempt}/{MaximumAttempts}",
                    operation,
                    exception.PublicCode,
                    attempt + 1,
                    policy.MaximumRetries);
                await Task.Delay(TimeSpan.FromMilliseconds(delayMilliseconds), cancellationToken)
                    .ConfigureAwait(false);
            }
        }
    }

    private static string FormatRemaining(TimeSpan remaining) => remaining >= TimeSpan.FromHours(1)
        ? remaining.ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture)
        : remaining.ToString(@"mm\:ss", CultureInfo.InvariantCulture);
}
