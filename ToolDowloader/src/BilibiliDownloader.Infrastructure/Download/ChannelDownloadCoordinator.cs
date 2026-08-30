using System.Threading.Channels;
using BilibiliDownloader.Application.DTOs;
using BilibiliDownloader.Application.Errors;
using BilibiliDownloader.Application.Interfaces;
using BilibiliDownloader.Domain.Entities;
using BilibiliDownloader.Domain.Enums;
using BilibiliDownloader.Domain.Models;
using BilibiliDownloader.Infrastructure.Database;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace BilibiliDownloader.Infrastructure.Download;

public sealed class ChannelDownloadCoordinator : BackgroundService, IChannelDownloadCoordinator
{
    private readonly IDbContextFactory<AppDbContext> _contextFactory;
    private readonly IDownloadManager _downloadManager;
    private readonly IBilibiliService _bilibiliService;
    private readonly IQualitySelectionService _qualitySelectionService;
    private readonly IFileService _fileService;
    private readonly ChannelScanPolicy _policy;
    private readonly ILogger<ChannelDownloadCoordinator> _logger;
    private readonly Channel<DownloadJobSnapshot> _jobUpdates = Channel.CreateUnbounded<DownloadJobSnapshot>(
        new UnboundedChannelOptions { SingleReader = true, SingleWriter = false });

    public ChannelDownloadCoordinator(
        IDbContextFactory<AppDbContext> contextFactory,
        IDownloadManager downloadManager,
        IBilibiliService bilibiliService,
        IQualitySelectionService qualitySelectionService,
        IFileService fileService,
        ChannelScanPolicy policy,
        ILogger<ChannelDownloadCoordinator> logger)
    {
        _contextFactory = contextFactory;
        _downloadManager = downloadManager;
        _bilibiliService = bilibiliService;
        _qualitySelectionService = qualitySelectionService;
        _fileService = fileService;
        _policy = policy;
        _logger = logger;
        _downloadManager.JobChanged += DownloadManagerJobChanged;
    }

    public event EventHandler<ChannelDownloadPlan>? PlanChanged;

    public async Task<Guid> CreatePlanAsync(
        ChannelDownloadPlanRequestDto request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.ChannelId == Guid.Empty || request.CatalogItemIds.Count == 0)
        {
            throw new AppException(
                AppErrorCode.DownloadError,
                "Hãy chọn ít nhất một video của kênh để tải.");
        }

        var outputRoot = Path.GetFullPath(request.OutputDirectory);
        Directory.CreateDirectory(outputRoot);
        await using var context = await _contextFactory
            .CreateDbContextAsync(cancellationToken)
            .ConfigureAwait(false);
        var channel = await context.Channels
            .SingleOrDefaultAsync(item => item.Id == request.ChannelId, cancellationToken)
            .ConfigureAwait(false) ?? throw new AppException(AppErrorCode.ChannelNotFound, "Kênh không còn trong catalog.");
        var ids = request.CatalogItemIds.Distinct().ToArray();
        var catalogItems = await context.ChannelCatalogItems
            .Where(item => item.ChannelId == request.ChannelId && ids.Contains(item.Id))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        if (catalogItems.Count == 0)
        {
            throw new AppException(AppErrorCode.DownloadError, "Không tìm thấy video đã chọn trong catalog.");
        }

        var catalogIds = catalogItems.Select(item => item.Id).ToArray();
        var alreadyActive = await context.ChannelDownloadPlanItems
            .Where(item => catalogIds.Contains(item.CatalogItemId) &&
                           (item.Plan!.Status == ChannelDownloadPlanStatus.Created ||
                            item.Plan.Status == ChannelDownloadPlanStatus.Running) &&
                           item.Status != ChannelPlanItemStatus.Failed &&
                           item.Status != ChannelPlanItemStatus.Cancelled &&
                           item.Status != ChannelPlanItemStatus.SkippedDuplicate)
            .Select(item => item.CatalogItemId)
            .Distinct()
            .ToArrayAsync(cancellationToken)
            .ConfigureAwait(false);
        if (alreadyActive.Length > 0)
        {
            catalogItems.RemoveAll(item => alreadyActive.Contains(item.Id));
        }

        if (catalogItems.Count == 0)
        {
            throw new AppException(
                AppErrorCode.DownloadError,
                "Các video đã chọn đang nằm trong một kế hoạch tải khác.");
        }

        var channelFolderName = _fileService.SanitizeFileName(
            $"{channel.DisplayName} [{channel.RemoteChannelId}]",
            120);
        var outputDirectory = Path.GetFullPath(Path.Combine(outputRoot, channelFolderName));
        Directory.CreateDirectory(outputDirectory);
        var now = DateTime.UtcNow;
        var plan = new ChannelDownloadPlan
        {
            Id = Guid.NewGuid(),
            ChannelId = channel.Id,
            Status = ChannelDownloadPlanStatus.Created,
            RequestedQuality = request.RequestedQuality,
            OutputDirectory = outputDirectory,
            SkipCompleted = request.SkipCompleted,
            CreatedAtUtc = now
        };
        foreach (var catalog in catalogItems)
        {
            var completedFileExists = catalog.CatalogState == ChannelCatalogState.Completed &&
                                      !string.IsNullOrWhiteSpace(catalog.CompletedOutputPath) &&
                                      File.Exists(catalog.CompletedOutputPath);
            var status = request.SkipCompleted && completedFileExists
                ? ChannelPlanItemStatus.SkippedDuplicate
                : ChannelPlanItemStatus.Queued;
            if (catalog.CatalogState == ChannelCatalogState.Completed && !completedFileExists)
            {
                catalog.CatalogState = ChannelCatalogState.MissingOutput;
                catalog.UpdatedAtUtc = now;
            }

            context.ChannelDownloadPlanItems.Add(new ChannelDownloadPlanItem
            {
                Id = Guid.NewGuid(),
                PlanId = plan.Id,
                CatalogItemId = catalog.Id,
                Status = status,
                UpdatedAtUtc = now
            });
        }

        plan.TotalItems = catalogItems.Count;
        plan.CompletedItems = request.SkipCompleted
            ? context.ChangeTracker.Entries<ChannelDownloadPlanItem>()
                .Count(entry => entry.Entity.PlanId == plan.Id &&
                                entry.Entity.Status == ChannelPlanItemStatus.SkippedDuplicate)
            : 0;
        if (plan.CompletedItems == plan.TotalItems)
        {
            plan.Status = ChannelDownloadPlanStatus.Completed;
            plan.CompletedAtUtc = now;
        }
        context.ChannelDownloadPlans.Add(plan);
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        Publish(plan);
        _logger.LogInformation(
            "Created channel download plan {PlanId} with {ItemCount} items for channel {ChannelId}",
            plan.Id,
            plan.TotalItems,
            channel.RemoteChannelId);
        return plan.Id;
    }

    public async Task<IReadOnlyList<ChannelDownloadPlan>> GetPlansAsync(
        Guid? channelId = null,
        CancellationToken cancellationToken = default)
    {
        await using var context = await _contextFactory
            .CreateDbContextAsync(cancellationToken)
            .ConfigureAwait(false);
        var query = context.ChannelDownloadPlans.AsNoTracking();
        if (channelId is not null)
        {
            query = query.Where(item => item.ChannelId == channelId.Value);
        }

        return await query
            .OrderByDescending(item => item.CreatedAtUtc)
            .Take(200)
            .ToArrayAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<bool> CancelPlanAsync(
        Guid planId,
        CancellationToken cancellationToken = default)
    {
        await using var context = await _contextFactory
            .CreateDbContextAsync(cancellationToken)
            .ConfigureAwait(false);
        var plan = await context.ChannelDownloadPlans
            .SingleOrDefaultAsync(item => item.Id == planId, cancellationToken)
            .ConfigureAwait(false);
        if (plan is null || plan.Status is ChannelDownloadPlanStatus.Completed or
            ChannelDownloadPlanStatus.CompletedWithErrors or ChannelDownloadPlanStatus.Cancelled)
        {
            return false;
        }

        var activeItems = await context.ChannelDownloadPlanItems
            .Where(item => item.PlanId == planId &&
                           item.Status != ChannelPlanItemStatus.Completed &&
                           item.Status != ChannelPlanItemStatus.Failed &&
                           item.Status != ChannelPlanItemStatus.Cancelled &&
                           item.Status != ChannelPlanItemStatus.SkippedDuplicate)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        foreach (var item in activeItems)
        {
            if (item.DownloadJobId is Guid jobId)
            {
                _downloadManager.Cancel(jobId);
            }

            item.Status = ChannelPlanItemStatus.Cancelled;
            item.UpdatedAtUtc = DateTime.UtcNow;
        }

        plan.Status = ChannelDownloadPlanStatus.Cancelled;
        plan.FailedItems = activeItems.Count;
        plan.CompletedAtUtc = DateTime.UtcNow;
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        Publish(plan);
        return true;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await RestoreInterruptedPlansAsync(stoppingToken).ConfigureAwait(false);
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                while (_jobUpdates.Reader.TryRead(out var snapshot))
                {
                    await ApplyJobSnapshotAsync(snapshot, stoppingToken).ConfigureAwait(false);
                }

                await FillWindowAsync(stoppingToken).ConfigureAwait(false);
                var waitForUpdate = _jobUpdates.Reader.WaitToReadAsync(stoppingToken).AsTask();
                var poll = Task.Delay(TimeSpan.FromMilliseconds(750), stoppingToken);
                await Task.WhenAny(waitForUpdate, poll).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal host shutdown.
        }
    }

    private async Task RestoreInterruptedPlansAsync(CancellationToken cancellationToken)
    {
        await using var context = await _contextFactory
            .CreateDbContextAsync(cancellationToken)
            .ConfigureAwait(false);
        var plans = await context.ChannelDownloadPlans
            .Where(item => item.Status == ChannelDownloadPlanStatus.Interrupted)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        foreach (var plan in plans)
        {
            plan.Status = ChannelDownloadPlanStatus.Running;
            plan.StartedAtUtc ??= DateTime.UtcNow;
        }

        var items = await context.ChannelDownloadPlanItems
            .Where(item => item.Status == ChannelPlanItemStatus.Interrupted)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        foreach (var item in items)
        {
            item.Status = ChannelPlanItemStatus.Queued;
            item.UpdatedAtUtc = DateTime.UtcNow;
        }

        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task FillWindowAsync(CancellationToken cancellationToken)
    {
        await using var context = await _contextFactory
            .CreateDbContextAsync(cancellationToken)
            .ConfigureAwait(false);
        var activeCount = await context.ChannelDownloadPlanItems.CountAsync(
            item => item.DownloadJobId != null &&
                    item.LastErrorCode != "INTERRUPTED" &&
                    item.Status != ChannelPlanItemStatus.Completed &&
                    item.Status != ChannelPlanItemStatus.Failed &&
                    item.Status != ChannelPlanItemStatus.Cancelled &&
                    item.Status != ChannelPlanItemStatus.SkippedDuplicate,
            cancellationToken).ConfigureAwait(false);
        var available = Math.Max(0, _policy.DownloadPlanWindowSize - activeCount);
        if (available == 0)
        {
            return;
        }

        var pending = await context.ChannelDownloadPlanItems
            .Include(item => item.CatalogItem)
            .Include(item => item.Plan)
            .Where(item => item.Status == ChannelPlanItemStatus.Queued &&
                           (item.DownloadJobId == null || item.LastErrorCode == "INTERRUPTED") &&
                           (item.Plan!.Status == ChannelDownloadPlanStatus.Created ||
                            item.Plan.Status == ChannelDownloadPlanStatus.Running))
            .OrderBy(item => item.Plan!.CreatedAtUtc)
            .ThenBy(item => item.CatalogItem!.PublishedAtUtc)
            .Take(available)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        foreach (var item in pending)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var plan = item.Plan!;
            var catalog = item.CatalogItem!;
            try
            {
                plan.Status = ChannelDownloadPlanStatus.Running;
                plan.StartedAtUtc ??= DateTime.UtcNow;
                item.Status = ChannelPlanItemStatus.Resolving;
                item.AttemptCount++;
                item.UpdatedAtUtc = DateTime.UtcNow;
                await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

                var video = await _bilibiliService
                    .AnalyzeAsync(catalog.SourceUrl, cancellationToken)
                    .ConfigureAwait(false);
                var stream = _qualitySelectionService.SelectBest(video.Streams, plan.RequestedQuality);
                var title = catalog.IsMultipart
                    ? $"{catalog.Title} [P{catalog.PageNumber:00}] - {catalog.PartTitle}"
                    : catalog.Title;
                var jobId = item.DownloadJobId ?? Guid.NewGuid();
                item.DownloadJobId = jobId;
                item.UpdatedAtUtc = DateTime.UtcNow;
                await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                await _downloadManager.EnqueueAsync(new DownloadRequestDto
                {
                    JobId = jobId,
                    VideoId = catalog.Bvid,
                    SourceUrl = catalog.SourceUrl,
                    Title = title,
                    Author = catalog.Author,
                    ThumbnailUrl = catalog.ThumbnailUrl,
                    Duration = TimeSpan.FromSeconds(Math.Max(0, catalog.DurationSeconds)),
                    Stream = stream,
                    OutputDirectory = plan.OutputDirectory,
                    Format = "MP4",
                    PreservePartialOnCancellation = true
                }, cancellationToken).ConfigureAwait(false);
                item.Status = ChannelPlanItemStatus.Queued;
                item.LastErrorCode = null;
                item.LastErrorMessage = null;
                item.UpdatedAtUtc = DateTime.UtcNow;
                catalog.LastDownloadJobId = jobId;
                catalog.UpdatedAtUtc = DateTime.UtcNow;
                await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                item.Status = ChannelPlanItemStatus.Failed;
                item.LastErrorCode = exception is AppException appException
                    ? appException.PublicCode
                    : "DOWNLOAD_PLAN_ERROR";
                item.LastErrorMessage = exception.Message;
                item.UpdatedAtUtc = DateTime.UtcNow;
                catalog.CatalogState = ChannelCatalogState.Failed;
                catalog.UpdatedAtUtc = DateTime.UtcNow;
                _logger.LogWarning(
                    exception,
                    "Unable to enqueue catalog item {CatalogItemId} in plan {PlanId}",
                    item.CatalogItemId,
                    item.PlanId);
                await context.SaveChangesAsync(CancellationToken.None).ConfigureAwait(false);
            }

            await RecalculatePlanAsync(context, plan, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task ApplyJobSnapshotAsync(
        DownloadJobSnapshot snapshot,
        CancellationToken cancellationToken)
    {
        await using var context = await _contextFactory
            .CreateDbContextAsync(cancellationToken)
            .ConfigureAwait(false);
        var item = await context.ChannelDownloadPlanItems
            .Include(value => value.CatalogItem)
            .Include(value => value.Plan)
            .SingleOrDefaultAsync(value => value.DownloadJobId == snapshot.Id, cancellationToken)
            .ConfigureAwait(false);
        if (item is null)
        {
            return;
        }

        item.Status = snapshot.Status switch
        {
            DownloadStatus.Queued => ChannelPlanItemStatus.Queued,
            DownloadStatus.Resolving => ChannelPlanItemStatus.Resolving,
            DownloadStatus.Downloading => ChannelPlanItemStatus.Downloading,
            DownloadStatus.Merging => ChannelPlanItemStatus.Merging,
            DownloadStatus.Completed => ChannelPlanItemStatus.Completed,
            DownloadStatus.Cancelled => ChannelPlanItemStatus.Cancelled,
            _ => ChannelPlanItemStatus.Failed
        };
        item.LastErrorMessage = snapshot.ErrorMessage;
        item.LastErrorCode = snapshot.Status == DownloadStatus.Failed ? "DOWNLOAD_FAILED" : null;
        item.UpdatedAtUtc = DateTime.UtcNow;
        var catalog = item.CatalogItem!;
        if (snapshot.Status == DownloadStatus.Completed)
        {
            catalog.CatalogState = ChannelCatalogState.Completed;
            catalog.CompletedOutputPath = snapshot.OutputPath;
        }
        else if (snapshot.Status == DownloadStatus.Failed)
        {
            catalog.CatalogState = ChannelCatalogState.Failed;
        }
        else if (snapshot.Status == DownloadStatus.Cancelled &&
                 item.Plan!.Status == ChannelDownloadPlanStatus.Cancelled &&
                 item.DownloadJobId is Guid cancelledJobId)
        {
            try
            {
                await _fileService.CleanupJobTempDirectoryAsync(
                    cancelledJobId,
                    item.Plan.OutputDirectory,
                    CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                _logger.LogWarning(exception, "Unable to clean cancelled channel job {JobId}", cancelledJobId);
            }
        }

        catalog.UpdatedAtUtc = DateTime.UtcNow;
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await RecalculatePlanAsync(context, item.Plan!, cancellationToken).ConfigureAwait(false);
    }

    private async Task RecalculatePlanAsync(
        AppDbContext context,
        ChannelDownloadPlan plan,
        CancellationToken cancellationToken)
    {
        var statuses = await context.ChannelDownloadPlanItems
            .Where(item => item.PlanId == plan.Id)
            .Select(item => item.Status)
            .ToArrayAsync(cancellationToken)
            .ConfigureAwait(false);
        plan.TotalItems = statuses.Length;
        plan.CompletedItems = statuses.Count(status =>
            status is ChannelPlanItemStatus.Completed or ChannelPlanItemStatus.SkippedDuplicate);
        plan.FailedItems = statuses.Count(status =>
            status is ChannelPlanItemStatus.Failed or ChannelPlanItemStatus.Cancelled);
        var terminal = statuses.All(status => status is
            ChannelPlanItemStatus.Completed or
            ChannelPlanItemStatus.Failed or
            ChannelPlanItemStatus.Cancelled or
            ChannelPlanItemStatus.SkippedDuplicate);
        if (terminal)
        {
            if (plan.Status != ChannelDownloadPlanStatus.Cancelled)
            {
                plan.Status = plan.FailedItems > 0
                    ? ChannelDownloadPlanStatus.CompletedWithErrors
                    : ChannelDownloadPlanStatus.Completed;
            }

            plan.CompletedAtUtc = DateTime.UtcNow;
        }
        else if (plan.Status == ChannelDownloadPlanStatus.Created)
        {
            plan.Status = ChannelDownloadPlanStatus.Running;
            plan.StartedAtUtc ??= DateTime.UtcNow;
        }

        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        Publish(plan);
    }

    private void DownloadManagerJobChanged(object? sender, DownloadJobSnapshot snapshot) =>
        _jobUpdates.Writer.TryWrite(snapshot);

    private void Publish(ChannelDownloadPlan plan)
    {
        var handlers = PlanChanged?.GetInvocationList();
        if (handlers is null)
        {
            return;
        }

        foreach (var handler in handlers.Cast<EventHandler<ChannelDownloadPlan>>())
        {
            try
            {
                handler(this, plan);
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                _logger.LogWarning(exception, "A channel plan observer failed");
            }
        }
    }

    public override void Dispose()
    {
        _downloadManager.JobChanged -= DownloadManagerJobChanged;
        base.Dispose();
    }
}
