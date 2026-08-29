using Microsoft.EntityFrameworkCore;
using TOOL_VIETSUB.Data;
using TOOL_VIETSUB.Models;

namespace TOOL_VIETSUB.Finance;

public sealed class FinancialCostService(ToolVietSubDbContext database)
{
    private const decimal OneMillion = 1_000_000m;

    public async Task ApplyCloudCostAsync(
        CloudUsageLedger ledger,
        CancellationToken cancellationToken)
    {
        await ApplySubscriptionSnapshotAsync(
            ledger.UserId,
            ledger.OccurredAtUtc,
            (planId, subscriptionId) =>
            {
                ledger.PlanId = planId;
                ledger.SubscriptionId = subscriptionId;
            },
            cancellationToken);

        var provider = NormalizeCode(ledger.ProviderCode);
        var operation = NormalizeCode(ledger.OperationCode);
        var model = NormalizeOptional(ledger.ModelId);
        var unit = NormalizeCode(ledger.UnitCode);
        var rate = await database.FinancialCostRates.AsNoTracking()
            .Where(item => item.RateTypeCode == FinancialCostRateTypes.CloudToken
                && item.ProviderCode == provider
                && item.UnitCode == unit
                && (item.ModelId == null || item.ModelId == model)
                && (item.OperationCode == null || item.OperationCode == operation)
                && item.EffectiveFromUtc <= ledger.OccurredAtUtc
                && (item.EffectiveToUtc == null || item.EffectiveToUtc > ledger.OccurredAtUtc))
            .OrderByDescending(item => item.ModelId == model)
            .ThenByDescending(item => item.OperationCode == operation)
            .ThenByDescending(item => item.EffectiveFromUtc)
            .FirstOrDefaultAsync(cancellationToken);

        if (rate is null)
        {
            MarkCloudUnpriced(ledger);
            return;
        }

        var cachedInput = Math.Min(Math.Max(0m, ledger.CachedInputUnits), Math.Max(0m, ledger.InputUnits));
        var standardInput = Math.Max(0m, ledger.InputUnits - cachedInput);
        var providerRequests = Math.Max(0, ledger.ApiRequestCount) + Math.Max(0, ledger.RetryRequestCount);
        var cost = standardInput * rate.InputCostPerMillion / OneMillion
            + cachedInput * rate.CachedInputCostPerMillion / OneMillion
            + Math.Max(0m, ledger.OutputUnits) * rate.OutputCostPerMillion / OneMillion
            + providerRequests * rate.RequestUnitCost;

        ledger.CostRateId = rate.CostRateId;
        ledger.CostAmount = RoundCost(cost);
        ledger.CostCurrencyCode = rate.CurrencyCode;
        ledger.ExchangeRateToVnd = rate.ExchangeRateToVnd;
        ledger.CostAmountVnd = RoundVnd(cost * rate.ExchangeRateToVnd);
        ledger.CostStatusCode = FinancialCostStatuses.Priced;
    }

    public async Task ApplyUsageCostAsync(
        UsageRecord usage,
        CancellationToken cancellationToken)
    {
        await ApplySubscriptionSnapshotAsync(
            usage.UserId,
            usage.OccurredAtUtc,
            (planId, subscriptionId) =>
            {
                usage.PlanId = planId;
                usage.SubscriptionId = subscriptionId;
            },
            cancellationToken);

        var provider = NormalizeCode(usage.ProviderCode);
        var operation = NormalizeCode(usage.OperationCode);
        var unit = NormalizeCode(usage.UnitCode);
        var rate = await database.FinancialCostRates.AsNoTracking()
            .Where(item => item.RateTypeCode == FinancialCostRateTypes.UsageUnit
                && item.ProviderCode == provider
                && item.UnitCode == unit
                && (item.OperationCode == null || item.OperationCode == operation)
                && item.EffectiveFromUtc <= usage.OccurredAtUtc
                && (item.EffectiveToUtc == null || item.EffectiveToUtc > usage.OccurredAtUtc))
            .OrderByDescending(item => item.OperationCode == operation)
            .ThenByDescending(item => item.EffectiveFromUtc)
            .FirstOrDefaultAsync(cancellationToken);

        if (rate is null)
        {
            MarkUsageUnpriced(usage);
            return;
        }

        var cost = Math.Max(0m, usage.Quantity) * rate.FlatUnitCost;
        usage.CostRateId = rate.CostRateId;
        usage.UnitCost = rate.FlatUnitCost;
        usage.TotalCost = RoundCost(cost);
        usage.CurrencyCode = rate.CurrencyCode;
        usage.ExchangeRateToVnd = rate.ExchangeRateToVnd;
        usage.TotalCostVnd = RoundVnd(cost * rate.ExchangeRateToVnd);
        usage.CostStatusCode = FinancialCostStatuses.Priced;
    }

    public async Task<FinancialBackfillResult> BackfillUnpricedAsync(
        DateTime fromUtc,
        DateTime toUtc,
        CancellationToken cancellationToken)
    {
        const int maximumRowsPerType = 10_000;
        var cloudRows = await database.CloudUsageLedger
            .Where(item => item.OccurredAtUtc >= fromUtc
                && item.OccurredAtUtc < toUtc
                && item.CostStatusCode == FinancialCostStatuses.Unpriced)
            .OrderBy(item => item.OccurredAtUtc)
            .Take(maximumRowsPerType)
            .ToArrayAsync(cancellationToken);
        var usageRows = await database.UsageRecords
            .Where(item => item.OccurredAtUtc >= fromUtc
                && item.OccurredAtUtc < toUtc
                && item.CostStatusCode == FinancialCostStatuses.Unpriced)
            .OrderBy(item => item.OccurredAtUtc)
            .Take(maximumRowsPerType)
            .ToArrayAsync(cancellationToken);

        foreach (var ledger in cloudRows)
        {
            await ApplyCloudCostAsync(ledger, cancellationToken);
        }
        foreach (var usage in usageRows)
        {
            await ApplyUsageCostAsync(usage, cancellationToken);
        }

        await database.SaveChangesAsync(cancellationToken);
        return new FinancialBackfillResult(
            cloudRows.Count(item => item.CostStatusCode == FinancialCostStatuses.Priced),
            cloudRows.Count(item => item.CostStatusCode == FinancialCostStatuses.Unpriced),
            usageRows.Count(item => item.CostStatusCode == FinancialCostStatuses.Priced),
            usageRows.Count(item => item.CostStatusCode == FinancialCostStatuses.Unpriced),
            cloudRows.Length == maximumRowsPerType || usageRows.Length == maximumRowsPerType);
    }

    private async Task ApplySubscriptionSnapshotAsync(
        Guid userId,
        DateTime occurredAtUtc,
        Action<Guid?, Guid?> assign,
        CancellationToken cancellationToken)
    {
        var subscription = await database.UserSubscriptions.AsNoTracking()
            .Where(item => item.UserId == userId
                && item.StartsAtUtc <= occurredAtUtc
                && (item.EndsAtUtc == null || item.EndsAtUtc > occurredAtUtc))
            .OrderByDescending(item => item.StartsAtUtc)
            .Select(item => new { item.PlanId, item.SubscriptionId })
            .FirstOrDefaultAsync(cancellationToken);
        assign(subscription?.PlanId, subscription?.SubscriptionId);
    }

    private static void MarkCloudUnpriced(CloudUsageLedger ledger)
    {
        ledger.CostRateId = null;
        ledger.CostAmount = null;
        ledger.CostCurrencyCode = null;
        ledger.ExchangeRateToVnd = null;
        ledger.CostAmountVnd = null;
        ledger.CostStatusCode = FinancialCostStatuses.Unpriced;
    }

    private static void MarkUsageUnpriced(UsageRecord usage)
    {
        usage.CostRateId = null;
        usage.UnitCost = null;
        usage.TotalCost = null;
        usage.ExchangeRateToVnd = null;
        usage.TotalCostVnd = null;
        usage.CostStatusCode = FinancialCostStatuses.Unpriced;
    }

    private static string NormalizeCode(string value) => value.Trim().ToUpperInvariant();

    private static string? NormalizeOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static decimal RoundCost(decimal value) =>
        decimal.Round(value, 6, MidpointRounding.AwayFromZero);

    private static decimal RoundVnd(decimal value) =>
        decimal.Round(value, 2, MidpointRounding.AwayFromZero);
}

public sealed record FinancialBackfillResult(
    int PricedCloudRows,
    int RemainingUnpricedCloudRows,
    int PricedUsageRows,
    int RemainingUnpricedUsageRows,
    bool MoreRowsMayRemain);
