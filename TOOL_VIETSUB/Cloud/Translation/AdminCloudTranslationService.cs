using Microsoft.EntityFrameworkCore;
using TOOL_VIETSUB.Data;
using TOOL_VIETSUB.Models;

namespace TOOL_VIETSUB.Cloud.Translation;

public sealed class AdminCloudTranslationService(ToolVietSubDbContext database)
{
    public async Task<AdminCloudTranslationReport> GetReportAsync(
        string? status,
        string? provider,
        int page,
        int pageSize,
        CancellationToken cancellationToken)
    {
        var nowUtc = DateTime.UtcNow;
        var todayUtc = nowUtc.Date;
        var periodStart = new DateTime(nowUtc.Year, nowUtc.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        var overview = await database.CloudTranslationJobs.AsNoTracking()
            .GroupBy(_ => 1)
            .Select(group => new AdminCloudTranslationOverview(
                group.Count(item => item.StatusCode == CloudTranslationJobStatuses.Queued),
                group.Count(item => item.StatusCode == CloudTranslationJobStatuses.Processing
                    || item.StatusCode == CloudTranslationJobStatuses.Settling),
                group.Count(item => item.StatusCode == CloudTranslationJobStatuses.Succeeded
                    && item.CompletedAtUtc >= todayUtc),
                group.Count(item => item.StatusCode == CloudTranslationJobStatuses.Failed
                    && item.CompletedAtUtc >= todayUtc),
                group.Count(item => item.StatusCode == CloudTranslationJobStatuses.Unknown),
                group.Where(item => item.CreatedAtUtc >= periodStart)
                    .Sum(item => (decimal?)((item.ActualInputUnits ?? 0) + (item.ActualOutputUnits ?? 0))) ?? 0))
            .SingleOrDefaultAsync(cancellationToken)
            ?? new AdminCloudTranslationOverview(0, 0, 0, 0, 0, 0);

        var normalizedStatus = status?.Trim().ToUpperInvariant();
        var normalizedProvider = provider?.Trim().ToLowerInvariant();
        var query = database.CloudTranslationJobs.AsNoTracking()
            .Where(item => string.IsNullOrEmpty(normalizedStatus) || item.StatusCode == normalizedStatus)
            .Where(item => string.IsNullOrEmpty(normalizedProvider) || item.ProviderCode == normalizedProvider);
        var totalCount = await query.CountAsync(cancellationToken);
        var safePageSize = Math.Clamp(pageSize, 10, 100);
        var totalPages = Math.Max(1, (int)Math.Ceiling(totalCount / (double)safePageSize));
        var safePage = Math.Clamp(page, 1, totalPages);
        var rows = await (
            from job in query
            join user in database.Users.AsNoTracking() on job.UserId equals user.UserId
            orderby job.CreatedAtUtc descending, job.TranslationJobId descending
            select new
            {
                job.TranslationJobId,
                user.Email,
                job.ProviderCode,
                job.ModelId,
                job.StatusCode,
                ReservedTokens = job.EstimatedInputUnits + job.EstimatedOutputUnits,
                ActualTokens = job.ActualInputUnits == null || job.ActualOutputUnits == null
                    ? null
                    : job.ActualInputUnits + job.ActualOutputUnits,
                job.UsageSourceCode,
                job.ApiRequestCount,
                job.RetryRequestCount,
                job.ErrorCode,
                job.ErrorMessage,
                job.CreatedAtUtc,
                job.StartedAtUtc,
                job.CompletedAtUtc,
            })
            .Skip((safePage - 1) * safePageSize)
            .Take(safePageSize)
            .ToArrayAsync(cancellationToken);
        var items = rows.Select(item => new AdminCloudTranslationItem(
            item.TranslationJobId,
            item.Email,
            item.ProviderCode,
            item.ModelId,
            item.StatusCode,
            decimal.ToInt64(decimal.Truncate(item.ReservedTokens)),
            item.ActualTokens is null
                ? null
                : decimal.ToInt64(decimal.Truncate(item.ActualTokens.Value)),
            item.UsageSourceCode,
            item.ApiRequestCount,
            item.RetryRequestCount,
            item.ErrorCode,
            item.ErrorMessage,
            item.CreatedAtUtc,
            item.StartedAtUtc,
            item.CompletedAtUtc)).ToArray();
        return new AdminCloudTranslationReport(
            overview,
            items,
            totalCount,
            safePage,
            safePageSize,
            totalPages);
    }
}

public sealed record AdminCloudTranslationOverview(
    int QueuedJobs,
    int ActiveJobs,
    int SucceededToday,
    int FailedToday,
    int UnknownJobs,
    decimal UsedTokensThisMonth);

public sealed record AdminCloudTranslationItem(
    Guid TranslationJobId,
    string UserEmail,
    string ProviderCode,
    string ModelId,
    string Status,
    long ReservedTokens,
    long? ActualTokens,
    string? UsageSource,
    int ApiRequests,
    int RetryRequests,
    string? ErrorCode,
    string? ErrorMessage,
    DateTime CreatedAtUtc,
    DateTime? StartedAtUtc,
    DateTime? CompletedAtUtc);

public sealed record AdminCloudTranslationReport(
    AdminCloudTranslationOverview Overview,
    IReadOnlyList<AdminCloudTranslationItem> Items,
    int TotalCount,
    int Page,
    int PageSize,
    int TotalPages);
