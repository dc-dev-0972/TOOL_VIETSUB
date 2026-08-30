using System.Data;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TOOL_VIETSUB.Contracts;
using TOOL_VIETSUB.Data;
using TOOL_VIETSUB.Models;

namespace TOOL_VIETSUB.Cloud.Translation;

public sealed class CloudTranslationWorker(
    IServiceScopeFactory scopeFactory,
    IOptions<CloudTranslationOptions> options,
    ILogger<CloudTranslationWorker> logger) : BackgroundService
{
    private readonly CloudTranslationOptions _options = options.Value;
    private bool _schemaWarningLogged;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (!_options.Enabled)
                {
                    await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
                    continue;
                }

                using var scope = scopeFactory.CreateScope();
                var processor = scope.ServiceProvider.GetRequiredService<CloudTranslationJobProcessor>();
                var processed = await processor.ProcessNextAsync(stoppingToken);
                if (!processed)
                {
                    await Task.Delay(_options.WorkerPollMilliseconds, stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (SqlException exception) when (exception.Number == 208)
            {
                if (!_schemaWarningLogged)
                {
                    logger.LogWarning(
                        exception,
                        "Cloud translation schema V13 is not available. The worker will wait for migration.");
                    _schemaWarningLogged = true;
                }
                await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Cloud translation worker iteration failed.");
                await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
            }
        }
    }
}

public sealed class CloudTranslationJobProcessor(
    ToolVietSubDbContext database,
    CloudAccessService cloudAccess,
    CloudCredentialProtector credentialProtector,
    CloudTranslationPayloadProtector payloadProtector,
    CloudTranslationProviderFactory providerFactory,
    IOptions<CloudTranslationOptions> options,
    ILogger<CloudTranslationJobProcessor> logger)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly CloudTranslationOptions _options = options.Value;

    public async Task<bool> ProcessNextAsync(CancellationToken cancellationToken)
    {
        await RecoverStaleProcessingJobsAsync(cancellationToken);
        var jobId = await ClaimNextAsync(cancellationToken);
        if (jobId is null)
        {
            return false;
        }

        try
        {
            await ProcessClaimedAsync(jobId.Value, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            await MarkUnknownAsync(
                jobId.Value,
                "CLOUD_TRANSLATION_WORKER_STOPPED",
                "Server dừng khi yêu cầu có thể đã được gửi tới nhà cung cấp.",
                CancellationToken.None);
            throw;
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Cloud translation job {TranslationJobId} failed unexpectedly.", jobId);
        }

        return true;
    }

    private async Task<Guid?> ClaimNextAsync(CancellationToken cancellationToken)
    {
        var nowUtc = DateTime.UtcNow;
        await using var transaction = await database.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);
        var job = await database.CloudTranslationJobs
            .Where(item => item.StatusCode == CloudTranslationJobStatuses.Queued
                || (item.StatusCode == CloudTranslationJobStatuses.Settling
                    && (item.LeaseExpiresAtUtc == null || item.LeaseExpiresAtUtc <= nowUtc)))
            .OrderBy(item => item.StatusCode == CloudTranslationJobStatuses.Settling ? 0 : 1)
            .ThenBy(item => item.CreatedAtUtc)
            .FirstOrDefaultAsync(cancellationToken);
        if (job is null)
        {
            await transaction.CommitAsync(cancellationToken);
            return null;
        }

        if (job.StatusCode == CloudTranslationJobStatuses.Queued)
        {
            job.StatusCode = CloudTranslationJobStatuses.Processing;
            job.StartedAtUtc ??= nowUtc;
        }
        job.LeaseId = Guid.NewGuid();
        job.LeaseExpiresAtUtc = nowUtc.AddMinutes(_options.WorkerLeaseMinutes);
        job.AttemptCount++;
        job.UpdatedAtUtc = nowUtc;
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return job.TranslationJobId;
    }

    private async Task ProcessClaimedAsync(Guid jobId, CancellationToken cancellationToken)
    {
        var job = await database.CloudTranslationJobs
            .Include(item => item.Reservation)
                .ThenInclude(item => item.Credential)
            .SingleAsync(item => item.TranslationJobId == jobId, cancellationToken);
        if (job.StatusCode == CloudTranslationJobStatuses.Settling)
        {
            await SettleSuccessfulJobAsync(job, cancellationToken);
            return;
        }
        if (job.StatusCode != CloudTranslationJobStatuses.Processing)
        {
            return;
        }

        var nowUtc = DateTime.UtcNow;
        if (job.Reservation.StatusCode != "HELD" || job.Reservation.ExpiresAtUtc <= nowUtc)
        {
            await FailAndReleaseAsync(
                job,
                "CLOUD_TRANSLATION_RESERVATION_EXPIRED",
                "Lượt giữ token đã hết hạn trước khi tác vụ bắt đầu.",
                cancellationToken);
            return;
        }
        if (job.Reservation.Credential.StatusCode != "ACTIVE")
        {
            await FailAndReleaseAsync(
                job,
                "CLOUD_CREDENTIAL_DISABLED",
                "API key Cloud đã bị vô hiệu hóa trước khi tác vụ bắt đầu.",
                cancellationToken);
            return;
        }

        TranslationSceneRequest scene;
        try
        {
            scene = JsonSerializer.Deserialize<TranslationSceneRequest>(
                payloadProtector.Unprotect(job.EncryptedRequestPayload),
                JsonOptions) ?? throw new JsonException("Cloud translation payload is empty.");
        }
        catch (Exception exception) when (exception is JsonException or System.Security.Cryptography.CryptographicException)
        {
            logger.LogError(exception, "Could not read Cloud translation payload for job {TranslationJobId}.", jobId);
            await FailAndReleaseAsync(
                job,
                "CLOUD_TRANSLATION_PAYLOAD_INVALID",
                "Server không thể đọc dữ liệu tác vụ dịch.",
                cancellationToken);
            return;
        }

        var apiKey = credentialProtector.Unprotect(job.Reservation.Credential.EncryptedApiKey);
        var provider = providerFactory.Create(job.ProviderCode, apiKey, job.ModelId);
        try
        {
            var result = await provider.TranslateAsync(scene, cancellationToken);
            var estimate = CloudTranslationJobService.EstimateUsage(scene);
            var providerUsage = result.Usage ?? TranslationUsage.Empty;
            var usageIsEstimated = TotalTokens(providerUsage) == 0;
            var usage = usageIsEstimated
                ? new TranslationUsage(
                    estimate.FallbackInputTokens,
                    estimate.FallbackOutputTokens,
                    ApiRequests: Math.Max(1, providerUsage.ApiRequests),
                    RetryRequests: Math.Max(0, providerUsage.RetryRequests))
                : providerUsage;
            var normalizedResult = result with { Usage = usage };

            job.EncryptedResultPayload = payloadProtector.Protect(
                JsonSerializer.Serialize(normalizedResult, JsonOptions));
            ApplyUsage(job, usage, usageIsEstimated);
            job.StatusCode = CloudTranslationJobStatuses.Settling;
            job.ErrorCode = null;
            job.ErrorMessage = null;
            job.LeaseExpiresAtUtc = DateTime.UtcNow.AddMinutes(_options.WorkerLeaseMinutes);
            job.UpdatedAtUtc = DateTime.UtcNow;
            await database.SaveChangesAsync(cancellationToken);
            await SettleSuccessfulJobAsync(job, cancellationToken);
        }
        catch (TranslationProviderException exception)
        {
            await HandleProviderFailureAsync(job, scene, exception, cancellationToken);
        }
    }

    private async Task SettleSuccessfulJobAsync(
        CloudTranslationJob job,
        CancellationToken cancellationToken)
    {
        if (job.ActualInputUnits is null
            || job.ActualOutputUnits is null
            || job.ActualInputUnits + job.ActualOutputUnits <= 0
            || string.IsNullOrWhiteSpace(job.EncryptedResultPayload))
        {
            await MarkUnknownAsync(
                job.TranslationJobId,
                "CLOUD_TRANSLATION_SETTLEMENT_INVALID",
                "Tác vụ thiếu dữ liệu để chốt usage an toàn.",
                cancellationToken);
            return;
        }

        var result = await cloudAccess.CommitAsync(
            job.UserId,
            job.ReservationId,
            new CommitCloudUsageRequest(
                ToLong(job.ActualInputUnits.Value),
                ToLong(job.ActualOutputUnits.Value),
                ToLong(job.CachedInputUnits ?? 0),
                job.ApiRequestCount,
                job.RetryRequestCount,
                ProviderRequestId: null),
            cancellationToken);
        if (!result.Succeeded)
        {
            throw new InvalidOperationException(
                $"Could not settle Cloud translation usage: {result.ErrorCode} - {result.ErrorMessage}");
        }

        job.StatusCode = CloudTranslationJobStatuses.Succeeded;
        job.CompletedAtUtc = DateTime.UtcNow;
        job.ResultExpiresAtUtc = job.CompletedAtUtc.Value.AddHours(_options.ResultRetentionHours);
        job.LeaseId = null;
        job.LeaseExpiresAtUtc = null;
        job.UpdatedAtUtc = job.CompletedAtUtc.Value;
        await database.SaveChangesAsync(cancellationToken);
    }

    private async Task HandleProviderFailureAsync(
        CloudTranslationJob job,
        TranslationSceneRequest scene,
        TranslationProviderException exception,
        CancellationToken cancellationToken)
    {
        var usage = exception.Usage;
        if (TotalTokens(usage) > 0)
        {
            ApplyUsage(job, usage!, usageIsEstimated: false);
            var committed = await cloudAccess.CommitAsync(
                job.UserId,
                job.ReservationId,
                new CommitCloudUsageRequest(
                    usage!.InputTokens,
                    usage.OutputTokens,
                    usage.CachedInputTokens,
                    usage.ApiRequests,
                    usage.RetryRequests,
                    ProviderRequestId: null),
                cancellationToken);
            if (!committed.Succeeded)
            {
                throw new InvalidOperationException(
                    $"Could not commit failed Provider usage: {committed.ErrorCode} - {committed.ErrorMessage}");
            }

            await MarkFailedAsync(job, exception.Code, exception.Message, cancellationToken);
            return;
        }

        if (exception.Code is "TRANSLATION_PROVIDER_TIMEOUT" or "TRANSLATION_NETWORK_ERROR")
        {
            var estimate = CloudTranslationJobService.EstimateUsage(scene);
            var estimatedUsage = new TranslationUsage(
                estimate.FallbackInputTokens,
                estimate.FallbackOutputTokens,
                ApiRequests: 1);
            ApplyUsage(job, estimatedUsage, usageIsEstimated: true);
            var committed = await cloudAccess.CommitAsync(
                job.UserId,
                job.ReservationId,
                new CommitCloudUsageRequest(
                    estimatedUsage.InputTokens,
                    estimatedUsage.OutputTokens,
                    0,
                    1,
                    0,
                    ProviderRequestId: null),
                cancellationToken);
            if (!committed.Succeeded)
            {
                throw new InvalidOperationException(
                    $"Could not conservatively commit unknown Provider usage: {committed.ErrorCode} - {committed.ErrorMessage}");
            }
            await MarkUnknownAsync(job.TranslationJobId, exception.Code, exception.Message, cancellationToken);
            return;
        }

        await FailAndReleaseAsync(job, exception.Code, exception.Message, cancellationToken);
    }

    private async Task FailAndReleaseAsync(
        CloudTranslationJob job,
        string errorCode,
        string errorMessage,
        CancellationToken cancellationToken)
    {
        var released = await cloudAccess.ReleaseAsync(
            job.UserId,
            job.ReservationId,
            cancellationToken);
        if (!released.Succeeded && released.ErrorCode != "CLOUD_RESERVATION_NOT_RELEASABLE")
        {
            throw new InvalidOperationException(
                $"Could not release Cloud translation quota: {released.ErrorCode} - {released.ErrorMessage}");
        }
        await MarkFailedAsync(job, errorCode, errorMessage, cancellationToken);
    }

    private async Task MarkFailedAsync(
        CloudTranslationJob job,
        string errorCode,
        string errorMessage,
        CancellationToken cancellationToken)
    {
        job.StatusCode = CloudTranslationJobStatuses.Failed;
        job.ErrorCode = Limit(errorCode, 80);
        job.ErrorMessage = Limit(errorMessage, 500);
        job.CompletedAtUtc = DateTime.UtcNow;
        job.LeaseId = null;
        job.LeaseExpiresAtUtc = null;
        job.UpdatedAtUtc = job.CompletedAtUtc.Value;
        await database.SaveChangesAsync(cancellationToken);
    }

    private async Task MarkUnknownAsync(
        Guid jobId,
        string errorCode,
        string errorMessage,
        CancellationToken cancellationToken)
    {
        await database.CloudTranslationJobs
            .Where(item => item.TranslationJobId == jobId
                && (item.StatusCode == CloudTranslationJobStatuses.Processing
                    || item.StatusCode == CloudTranslationJobStatuses.Settling))
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(item => item.StatusCode, CloudTranslationJobStatuses.Unknown)
                .SetProperty(item => item.ErrorCode, Limit(errorCode, 80))
                .SetProperty(item => item.ErrorMessage, Limit(errorMessage, 500))
                .SetProperty(item => item.CompletedAtUtc, DateTime.UtcNow)
                .SetProperty(item => item.LeaseId, (Guid?)null)
                .SetProperty(item => item.LeaseExpiresAtUtc, (DateTime?)null)
                .SetProperty(item => item.UpdatedAtUtc, DateTime.UtcNow),
                cancellationToken);
    }

    private async Task RecoverStaleProcessingJobsAsync(CancellationToken cancellationToken)
    {
        var nowUtc = DateTime.UtcNow;
        var stale = await database.CloudTranslationJobs
            .Where(item => item.StatusCode == CloudTranslationJobStatuses.Processing
                && item.LeaseExpiresAtUtc != null
                && item.LeaseExpiresAtUtc <= nowUtc)
            .Take(20)
            .ToArrayAsync(cancellationToken);
        foreach (var job in stale)
        {
            var committed = await database.CloudUsageReservations.AsNoTracking()
                .Where(item => item.ReservationId == job.ReservationId)
                .Select(item => item.StatusCode == "COMMITTED")
                .SingleAsync(cancellationToken);
            job.StatusCode = committed
                ? CloudTranslationJobStatuses.Failed
                : CloudTranslationJobStatuses.Unknown;
            job.ErrorCode = committed
                ? "CLOUD_TRANSLATION_RESULT_LOST"
                : "CLOUD_TRANSLATION_OUTCOME_UNKNOWN";
            job.ErrorMessage = committed
                ? "Provider usage đã được chốt nhưng kết quả dịch không còn khả dụng."
                : "Worker bị gián đoạn khi Provider có thể đã xử lý yêu cầu.";
            job.CompletedAtUtc = nowUtc;
            job.LeaseId = null;
            job.LeaseExpiresAtUtc = null;
            job.UpdatedAtUtc = nowUtc;
        }
        if (stale.Length > 0)
        {
            await database.SaveChangesAsync(cancellationToken);
        }
    }

    private static void ApplyUsage(
        CloudTranslationJob job,
        TranslationUsage usage,
        bool usageIsEstimated)
    {
        job.ActualInputUnits = Math.Max(0, usage.InputTokens);
        job.ActualOutputUnits = Math.Max(0, usage.OutputTokens);
        job.CachedInputUnits = Math.Clamp(
            usage.CachedInputTokens,
            0,
            Math.Max(0, usage.InputTokens));
        job.ApiRequestCount = Math.Max(1, usage.ApiRequests);
        job.RetryRequestCount = Math.Max(0, usage.RetryRequests);
        job.UsageSourceCode = usageIsEstimated
            ? CloudTranslationUsageSources.Estimated
            : CloudTranslationUsageSources.Provider;
    }

    private static long TotalTokens(TranslationUsage? usage) => usage is null
        ? 0
        : Math.Max(0, usage.InputTokens) + Math.Max(0, usage.OutputTokens);

    private static long ToLong(decimal value) => decimal.ToInt64(decimal.Truncate(value));

    private static string Limit(string value, int maximumLength)
    {
        var normalized = value.Trim();
        return normalized.Length <= maximumLength ? normalized : normalized[..maximumLength];
    }
}
