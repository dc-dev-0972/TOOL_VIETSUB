using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TOOL_VIETSUB.Data;
using TOOL_VIETSUB.Models;
using TOOL_VIETSUB.Purchases;

namespace TOOL_VIETSUB.Finance;

public sealed class AdminFinanceService(
    ToolVietSubDbContext database,
    FinancialCostService costService)
{
    public async Task<AdminFinanceReport> GetReportAsync(
        DateOnly fromDate,
        DateOnly toDate,
        Guid? planId,
        CancellationToken cancellationToken)
    {
        ValidateDateRange(fromDate, toDate);
        var fromUtc = FinancialReportingClock.StartOfLocalDateUtc(fromDate);
        var toUtc = FinancialReportingClock.StartOfLocalDateUtc(toDate.AddDays(1));

        var paymentRows = await database.PurchasePaymentTransactions.AsNoTracking()
            .Where(item => item.PaidAtUtc >= fromUtc
                && item.PaidAtUtc < toUtc
                && item.PaidAmount != null
                && (item.StatusCode == PurchasePaymentStatuses.Paid
                    || item.StatusCode == PurchasePaymentStatuses.Refunded)
                && (item.Order.StatusCode == PurchaseOrderStatuses.Paid
                    || item.Order.StatusCode == PurchaseOrderStatuses.Refunded)
                && item.Order.TestRunId == null
                && item.Order.SourceCode != AdminPurchaseTestService.SourceCode
                && item.Order.PaymentProviderCode != AdminPurchaseTestService.PaymentProviderCode
                && item.ProviderCode != AdminPurchaseTestService.PaymentProviderCode
                && (!planId.HasValue || item.Order.PlanId == planId.Value))
            .Select(item => new PaidPurchaseRow(
                item.OrderId,
                item.Order.UserId,
                item.Order.PlanId,
                item.Order.PlanCodeSnapshot,
                item.Order.PlanNameSnapshot,
                item.PaidAmount!.Value,
                item.Order.CurrencyCode,
                item.PaidAtUtc!.Value))
            .ToArrayAsync(cancellationToken);
        var paidPurchases = paymentRows
            .GroupBy(item => item.OrderId)
            .Select(group => group.OrderByDescending(item => item.PaidAtUtc).First())
            .ToArray();

        var adjustments = await database.FinancialAdjustments.AsNoTracking()
            .Where(item => item.OccurredAtUtc >= fromUtc
                && item.OccurredAtUtc < toUtc
                && item.StatusCode == FinancialAdjustmentStatuses.Active
                && (item.Order == null
                    || (item.Order.TestRunId == null
                        && item.Order.SourceCode != AdminPurchaseTestService.SourceCode
                        && item.Order.PaymentProviderCode != AdminPurchaseTestService.PaymentProviderCode))
                && (!planId.HasValue || (item.Order != null && item.Order.PlanId == planId.Value)))
            .Select(item => new AdjustmentRow(
                item.AdjustmentId,
                item.AdjustmentTypeCode,
                item.OrderId,
                item.Order == null ? null : item.Order.PlanId,
                item.AmountVnd,
                item.OccurredAtUtc))
            .ToArrayAsync(cancellationToken);

        var cloudRows = await database.CloudUsageLedger.AsNoTracking()
            .Where(item => item.OccurredAtUtc >= fromUtc
                && item.OccurredAtUtc < toUtc
                && (!planId.HasValue || item.PlanId == planId.Value))
            .Select(item => new CostRow(
                item.PlanId,
                "CLOUD",
                item.ProviderCode,
                item.ModelId,
                item.CostAmountVnd,
                item.CostStatusCode,
                item.OccurredAtUtc))
            .ToArrayAsync(cancellationToken);
        var usageRows = await database.UsageRecords.AsNoTracking()
            .Where(item => item.OccurredAtUtc >= fromUtc
                && item.OccurredAtUtc < toUtc
                && (!planId.HasValue || item.PlanId == planId.Value))
            .Select(item => new CostRow(
                item.PlanId,
                "USAGE",
                item.ProviderCode,
                item.OperationCode + " / " + item.UnitCode,
                item.TotalCostVnd,
                item.CostStatusCode,
                item.OccurredAtUtc))
            .ToArrayAsync(cancellationToken);
        var costRows = cloudRows.Concat(usageRows).ToArray();

        var vndPurchases = paidPurchases
            .Where(item => item.CurrencyCode == "VND")
            .ToArray();
        var grossRevenue = vndPurchases.Sum(item => item.AmountVnd);
        var refundAmount = SumAdjustment(adjustments, FinancialAdjustmentTypes.Refund);
        var paymentFees = SumAdjustment(adjustments, FinancialAdjustmentTypes.PaymentFee);
        var operatingCosts = SumAdjustment(adjustments, FinancialAdjustmentTypes.OperatingCost)
            + SumAdjustment(adjustments, FinancialAdjustmentTypes.OtherCost);
        var usageCosts = costRows.Sum(item => item.CostAmountVnd ?? 0m);
        var netRevenue = grossRevenue - refundAmount - paymentFees;
        var netProfit = netRevenue - usageCosts - operatingCosts;
        var marginPercent = netRevenue == 0m ? 0m : netProfit / netRevenue * 100m;

        var trend = BuildTrend(
            fromDate,
            toDate,
            vndPurchases,
            adjustments,
            costRows);
        var topPlans = BuildTopPlans(vndPurchases, adjustments, costRows);
        var costBreakdown = BuildCostBreakdown(costRows, adjustments);
        var recentAdjustments = await GetRecentAdjustmentsAsync(fromUtc, toUtc, planId, cancellationToken);
        var rates = await GetRatesAsync(cancellationToken);
        var plans = await database.ServicePlans.AsNoTracking()
            .OrderByDescending(item => item.IsActive)
            .ThenBy(item => item.PriceAmount)
            .Select(item => new AdminFinancePlanOption(item.PlanId, item.PlanCode, item.DisplayName, item.IsActive))
            .ToArrayAsync(cancellationToken);

        var pricedRows = costRows.Count(item => item.CostStatusCode == FinancialCostStatuses.Priced);
        var totalCostRows = costRows.Length;
        return new AdminFinanceReport(
            fromDate,
            toDate,
            planId,
            new AdminFinanceOverview(
                grossRevenue,
                refundAmount,
                paymentFees,
                netRevenue,
                usageCosts,
                operatingCosts,
                netProfit,
                marginPercent,
                paidPurchases.Length,
                paidPurchases.Select(item => item.UserId).Distinct().Count(),
                paidPurchases.Count(item => item.CurrencyCode != "VND"),
                pricedRows,
                totalCostRows - pricedRows,
                totalCostRows == 0 ? 100m : pricedRows * 100m / totalCostRows),
            trend,
            topPlans,
            costBreakdown,
            recentAdjustments,
            rates,
            plans);
    }

    public async Task<Guid> CreateCostRateAsync(
        Guid actorAdminId,
        string? rateTypeCode,
        string? displayName,
        string? providerCode,
        string? modelId,
        string? operationCode,
        string? unitCode,
        decimal inputCostPerMillion,
        decimal outputCostPerMillion,
        decimal cachedInputCostPerMillion,
        decimal requestUnitCost,
        decimal flatUnitCost,
        string? currencyCode,
        decimal exchangeRateToVnd,
        DateTime effectiveFromUtc,
        string? ipAddress,
        CancellationToken cancellationToken)
    {
        await EnsureAdminAsync(actorAdminId, cancellationToken);
        var type = NormalizeRateType(rateTypeCode);
        var name = NormalizeRequired(displayName, 120, "Tên bảng giá");
        var provider = NormalizeCode(providerCode, 30, "Provider");
        var model = NormalizeOptional(modelId, 160);
        var operation = NormalizeOptionalCode(operationCode, 40);
        var unit = NormalizeCode(unitCode, 30, "Đơn vị");
        var currency = NormalizeCurrency(currencyCode);
        var exchangeRate = currency == "VND" ? 1m : exchangeRateToVnd;
        if (exchangeRate <= 0m)
        {
            throw new InvalidOperationException("Tỷ giá quy đổi sang VND phải lớn hơn 0.");
        }
        EnsureNonNegative(
            inputCostPerMillion,
            outputCostPerMillion,
            cachedInputCostPerMillion,
            requestUnitCost,
            flatUnitCost);
        effectiveFromUtc = EnsureUtc(effectiveFromUtc);

        if (type == FinancialCostRateTypes.CloudToken)
        {
            flatUnitCost = 0m;
        }
        else
        {
            inputCostPerMillion = 0m;
            outputCostPerMillion = 0m;
            cachedInputCostPerMillion = 0m;
            requestUnitCost = 0m;
            model = null;
        }

        var overlapping = await database.FinancialCostRates
            .Where(item => item.RateTypeCode == type
                && item.ProviderCode == provider
                && item.ModelId == model
                && item.OperationCode == operation
                && item.UnitCode == unit
                && (item.EffectiveToUtc == null || item.EffectiveToUtc > effectiveFromUtc))
            .OrderByDescending(item => item.EffectiveFromUtc)
            .ToArrayAsync(cancellationToken);
        if (overlapping.Any(item => item.EffectiveFromUtc >= effectiveFromUtc))
        {
            throw new InvalidOperationException(
                "Đã có bảng giá cùng phạm vi bắt đầu tại hoặc sau thời điểm này. Hãy vô hiệu bảng giá đó trước.");
        }
        foreach (var oldRate in overlapping)
        {
            oldRate.EffectiveToUtc = effectiveFromUtc;
            oldRate.IsActive = false;
            oldRate.UpdatedAtUtc = DateTime.UtcNow;
        }

        var nowUtc = DateTime.UtcNow;
        var rate = new FinancialCostRate
        {
            CostRateId = Guid.NewGuid(),
            RateTypeCode = type,
            DisplayName = name,
            ProviderCode = provider,
            ModelId = model,
            OperationCode = operation,
            UnitCode = unit,
            InputCostPerMillion = inputCostPerMillion,
            OutputCostPerMillion = outputCostPerMillion,
            CachedInputCostPerMillion = cachedInputCostPerMillion,
            RequestUnitCost = requestUnitCost,
            FlatUnitCost = flatUnitCost,
            CurrencyCode = currency,
            ExchangeRateToVnd = exchangeRate,
            EffectiveFromUtc = effectiveFromUtc,
            IsActive = true,
            CreatedByAdminId = actorAdminId,
            CreatedAtUtc = nowUtc,
            UpdatedAtUtc = nowUtc,
        };
        database.FinancialCostRates.Add(rate);
        AddAudit(actorAdminId, "ADMIN_FINANCE_RATE_CREATE", ipAddress, new
        {
            rate.CostRateId,
            rate.RateTypeCode,
            rate.ProviderCode,
            rate.ModelId,
            rate.OperationCode,
            rate.UnitCode,
            rate.CurrencyCode,
            rate.ExchangeRateToVnd,
            rate.EffectiveFromUtc,
        });
        await database.SaveChangesAsync(cancellationToken);
        return rate.CostRateId;
    }

    public async Task DeactivateCostRateAsync(
        Guid actorAdminId,
        Guid costRateId,
        string? ipAddress,
        CancellationToken cancellationToken)
    {
        await EnsureAdminAsync(actorAdminId, cancellationToken);
        var rate = await database.FinancialCostRates.SingleOrDefaultAsync(
            item => item.CostRateId == costRateId,
            cancellationToken)
            ?? throw new InvalidOperationException("Không tìm thấy bảng giá cần vô hiệu.");
        if (!rate.IsActive)
        {
            return;
        }
        var nowUtc = DateTime.UtcNow;
        rate.IsActive = false;
        rate.EffectiveToUtc = rate.EffectiveFromUtc > nowUtc ? rate.EffectiveFromUtc : nowUtc;
        rate.UpdatedAtUtc = nowUtc;
        AddAudit(actorAdminId, "ADMIN_FINANCE_RATE_DEACTIVATE", ipAddress, new
        {
            rate.CostRateId,
            rate.EffectiveToUtc,
        });
        await database.SaveChangesAsync(cancellationToken);
    }

    public async Task<Guid> CreateAdjustmentAsync(
        Guid actorAdminId,
        string? adjustmentTypeCode,
        string? orderNumber,
        string? description,
        decimal amount,
        string? currencyCode,
        decimal exchangeRateToVnd,
        DateTime occurredAtUtc,
        string? ipAddress,
        CancellationToken cancellationToken)
    {
        await EnsureAdminAsync(actorAdminId, cancellationToken);
        var type = adjustmentTypeCode?.Trim().ToUpperInvariant() ?? string.Empty;
        if (!FinancialAdjustmentTypes.All.Contains(type))
        {
            throw new InvalidOperationException("Loại điều chỉnh tài chính không hợp lệ.");
        }
        if (amount <= 0m)
        {
            throw new InvalidOperationException("Số tiền điều chỉnh phải lớn hơn 0.");
        }
        var currency = NormalizeCurrency(currencyCode);
        var exchangeRate = currency == "VND" ? 1m : exchangeRateToVnd;
        if (exchangeRate <= 0m)
        {
            throw new InvalidOperationException("Tỷ giá quy đổi sang VND phải lớn hơn 0.");
        }
        var normalizedOrderNumber = orderNumber?.Trim();
        PurchaseOrder? order = null;
        PurchasePaymentTransaction? payment = null;
        if (!string.IsNullOrWhiteSpace(normalizedOrderNumber))
        {
            order = await database.PurchaseOrders
                .Include(item => item.PaymentTransactions)
                .SingleOrDefaultAsync(item => item.OrderNumber == normalizedOrderNumber, cancellationToken)
                ?? throw new InvalidOperationException("Không tìm thấy mã đơn hàng.");
            if (order.TestRunId is not null
                || order.SourceCode == AdminPurchaseTestService.SourceCode
                || order.PaymentProviderCode == AdminPurchaseTestService.PaymentProviderCode)
            {
                throw new InvalidOperationException("Không được ghi điều chỉnh tài chính cho đơn kiểm thử.");
            }
            payment = order.PaymentTransactions
                .Where(item => item.PaidAtUtc != null)
                .OrderByDescending(item => item.PaidAtUtc)
                .FirstOrDefault();
        }
        if (type == FinancialAdjustmentTypes.Refund && order is null)
        {
            throw new InvalidOperationException("Hoàn tiền phải gắn với một mã đơn hàng thật.");
        }

        occurredAtUtc = EnsureUtc(occurredAtUtc);
        var nowUtc = DateTime.UtcNow;
        if (occurredAtUtc > nowUtc.AddMinutes(5))
        {
            throw new InvalidOperationException("Thời điểm phát sinh không được nằm trong tương lai.");
        }
        var adjustment = new FinancialAdjustment
        {
            AdjustmentId = Guid.NewGuid(),
            AdjustmentTypeCode = type,
            OrderId = order?.OrderId,
            PaymentTransactionId = payment?.PaymentTransactionId,
            Description = NormalizeRequired(description, 300, "Mô tả"),
            Amount = decimal.Round(amount, 6, MidpointRounding.AwayFromZero),
            CurrencyCode = currency,
            ExchangeRateToVnd = exchangeRate,
            AmountVnd = decimal.Round(amount * exchangeRate, 2, MidpointRounding.AwayFromZero),
            OccurredAtUtc = occurredAtUtc,
            StatusCode = FinancialAdjustmentStatuses.Active,
            CreatedByAdminId = actorAdminId,
            CreatedAtUtc = nowUtc,
            UpdatedAtUtc = nowUtc,
        };
        database.FinancialAdjustments.Add(adjustment);
        AddAudit(actorAdminId, "ADMIN_FINANCE_ADJUSTMENT_CREATE", ipAddress, new
        {
            adjustment.AdjustmentId,
            adjustment.AdjustmentTypeCode,
            adjustment.OrderId,
            adjustment.Amount,
            adjustment.CurrencyCode,
            adjustment.ExchangeRateToVnd,
            adjustment.AmountVnd,
            adjustment.OccurredAtUtc,
        });
        await database.SaveChangesAsync(cancellationToken);
        return adjustment.AdjustmentId;
    }

    public async Task VoidAdjustmentAsync(
        Guid actorAdminId,
        Guid adjustmentId,
        string? ipAddress,
        CancellationToken cancellationToken)
    {
        await EnsureAdminAsync(actorAdminId, cancellationToken);
        var adjustment = await database.FinancialAdjustments.SingleOrDefaultAsync(
            item => item.AdjustmentId == adjustmentId,
            cancellationToken)
            ?? throw new InvalidOperationException("Không tìm thấy khoản điều chỉnh.");
        if (adjustment.StatusCode == FinancialAdjustmentStatuses.Void)
        {
            return;
        }
        var nowUtc = DateTime.UtcNow;
        adjustment.StatusCode = FinancialAdjustmentStatuses.Void;
        adjustment.VoidedByAdminId = actorAdminId;
        adjustment.VoidedAtUtc = nowUtc;
        adjustment.UpdatedAtUtc = nowUtc;
        AddAudit(actorAdminId, "ADMIN_FINANCE_ADJUSTMENT_VOID", ipAddress, new
        {
            adjustment.AdjustmentId,
            adjustment.AdjustmentTypeCode,
            adjustment.AmountVnd,
        });
        await database.SaveChangesAsync(cancellationToken);
    }

    public async Task<FinancialBackfillResult> BackfillAsync(
        Guid actorAdminId,
        DateOnly fromDate,
        DateOnly toDate,
        string? ipAddress,
        CancellationToken cancellationToken)
    {
        await EnsureAdminAsync(actorAdminId, cancellationToken);
        ValidateDateRange(fromDate, toDate);
        var result = await costService.BackfillUnpricedAsync(
            FinancialReportingClock.StartOfLocalDateUtc(fromDate),
            FinancialReportingClock.StartOfLocalDateUtc(toDate.AddDays(1)),
            cancellationToken);
        AddAudit(actorAdminId, "ADMIN_FINANCE_COST_BACKFILL", ipAddress, new
        {
            fromDate,
            toDate,
            result.PricedCloudRows,
            result.RemainingUnpricedCloudRows,
            result.PricedUsageRows,
            result.RemainingUnpricedUsageRows,
            result.MoreRowsMayRemain,
        });
        await database.SaveChangesAsync(cancellationToken);
        return result;
    }

    private async Task<IReadOnlyList<AdminFinanceAdjustmentItem>> GetRecentAdjustmentsAsync(
        DateTime fromUtc,
        DateTime toUtc,
        Guid? planId,
        CancellationToken cancellationToken) =>
        await database.FinancialAdjustments.AsNoTracking()
            .Where(item => item.OccurredAtUtc >= fromUtc
                && item.OccurredAtUtc < toUtc
                && (!planId.HasValue || (item.Order != null && item.Order.PlanId == planId.Value)))
            .OrderByDescending(item => item.OccurredAtUtc)
            .Take(50)
            .Select(item => new AdminFinanceAdjustmentItem(
                item.AdjustmentId,
                item.AdjustmentTypeCode,
                item.Description,
                item.Order == null ? null : item.Order.OrderNumber,
                item.Amount,
                item.CurrencyCode,
                item.ExchangeRateToVnd,
                item.AmountVnd,
                item.OccurredAtUtc,
                item.StatusCode,
                item.CreatedByAdmin.Email))
            .ToArrayAsync(cancellationToken);

    private async Task<IReadOnlyList<AdminFinanceCostRateItem>> GetRatesAsync(CancellationToken cancellationToken) =>
        await database.FinancialCostRates.AsNoTracking()
            .OrderByDescending(item => item.IsActive)
            .ThenByDescending(item => item.EffectiveFromUtc)
            .Take(100)
            .Select(item => new AdminFinanceCostRateItem(
                item.CostRateId,
                item.RateTypeCode,
                item.DisplayName,
                item.ProviderCode,
                item.ModelId,
                item.OperationCode,
                item.UnitCode,
                item.InputCostPerMillion,
                item.OutputCostPerMillion,
                item.CachedInputCostPerMillion,
                item.RequestUnitCost,
                item.FlatUnitCost,
                item.CurrencyCode,
                item.ExchangeRateToVnd,
                item.EffectiveFromUtc,
                item.EffectiveToUtc,
                item.IsActive))
            .ToArrayAsync(cancellationToken);

    private static IReadOnlyList<AdminFinanceTrendItem> BuildTrend(
        DateOnly fromDate,
        DateOnly toDate,
        IReadOnlyList<PaidPurchaseRow> purchases,
        IReadOnlyList<AdjustmentRow> adjustments,
        IReadOnlyList<CostRow> costs)
    {
        var purchaseByDay = purchases
            .GroupBy(item => FinancialReportingClock.ToLocalDate(item.PaidAtUtc))
            .ToDictionary(group => group.Key, group => group.Sum(item => item.AmountVnd));
        var adjustmentByDay = adjustments
            .GroupBy(item => FinancialReportingClock.ToLocalDate(item.OccurredAtUtc))
            .ToDictionary(group => group.Key, group => group.ToArray());
        var costByDay = costs
            .GroupBy(item => FinancialReportingClock.ToLocalDate(item.OccurredAtUtc))
            .ToDictionary(group => group.Key, group => group.Sum(item => item.CostAmountVnd ?? 0m));

        var result = new List<AdminFinanceTrendItem>();
        for (var day = fromDate; day <= toDate; day = day.AddDays(1))
        {
            purchaseByDay.TryGetValue(day, out var revenue);
            adjustmentByDay.TryGetValue(day, out var dayAdjustments);
            costByDay.TryGetValue(day, out var usageCost);
            dayAdjustments ??= [];
            var refunds = SumAdjustment(dayAdjustments, FinancialAdjustmentTypes.Refund);
            var fees = SumAdjustment(dayAdjustments, FinancialAdjustmentTypes.PaymentFee);
            var other = SumAdjustment(dayAdjustments, FinancialAdjustmentTypes.OperatingCost)
                + SumAdjustment(dayAdjustments, FinancialAdjustmentTypes.OtherCost);
            result.Add(new AdminFinanceTrendItem(
                day,
                revenue,
                revenue - refunds - fees - usageCost - other));
        }
        return result;
    }

    private static IReadOnlyList<AdminFinanceTopPlanItem> BuildTopPlans(
        IReadOnlyList<PaidPurchaseRow> purchases,
        IReadOnlyList<AdjustmentRow> adjustments,
        IReadOnlyList<CostRow> costs)
    {
        var adjustmentsByPlan = adjustments
            .Where(item => item.PlanId.HasValue)
            .GroupBy(item => item.PlanId!.Value)
            .ToDictionary(group => group.Key, group => group.ToArray());
        var costsByPlan = costs
            .Where(item => item.PlanId.HasValue)
            .GroupBy(item => item.PlanId!.Value)
            .ToDictionary(group => group.Key, group => group.Sum(item => item.CostAmountVnd ?? 0m));

        return purchases
            .GroupBy(item => item.PlanId)
            .Select(group =>
            {
                var lastPurchase = group.OrderByDescending(item => item.PaidAtUtc).First();
                adjustmentsByPlan.TryGetValue(group.Key, out var planAdjustments);
                costsByPlan.TryGetValue(group.Key, out var planUsageCost);
                planAdjustments ??= [];
                var revenue = group.Sum(item => item.AmountVnd);
                var deductions = planAdjustments.Sum(item => item.AmountVnd) + planUsageCost;
                return new AdminFinanceTopPlanItem(
                    group.Key,
                    lastPurchase.PlanCode,
                    lastPurchase.PlanName,
                    group.Count(),
                    group.Select(item => item.UserId).Distinct().Count(),
                    revenue,
                    deductions,
                    revenue - deductions);
            })
            .OrderByDescending(item => item.PurchaseCount)
            .ThenByDescending(item => item.RevenueVnd)
            .Take(10)
            .ToArray();
    }

    private static IReadOnlyList<AdminFinanceCostBreakdownItem> BuildCostBreakdown(
        IReadOnlyList<CostRow> costs,
        IReadOnlyList<AdjustmentRow> adjustments)
    {
        var result = costs
            .Where(item => item.CostAmountVnd.HasValue)
            .GroupBy(item => new { item.Category, item.Provider, item.Detail })
            .Select(group => new AdminFinanceCostBreakdownItem(
                group.Key.Category,
                group.Key.Provider,
                group.Key.Detail,
                group.Sum(item => item.CostAmountVnd ?? 0m),
                group.Count()))
            .ToList();
        result.AddRange(adjustments
            .Where(item => item.AdjustmentTypeCode != FinancialAdjustmentTypes.Refund)
            .GroupBy(item => item.AdjustmentTypeCode)
            .Select(group => new AdminFinanceCostBreakdownItem(
                "ADJUSTMENT",
                group.Key,
                AdjustmentTypeDisplayName(group.Key),
                group.Sum(item => item.AmountVnd),
                group.Count())));
        return result
            .OrderByDescending(item => item.AmountVnd)
            .ThenBy(item => item.Provider)
            .ToArray();
    }

    private async Task EnsureAdminAsync(Guid actorAdminId, CancellationToken cancellationToken)
    {
        var valid = await database.Users.AsNoTracking().AnyAsync(
            item => item.UserId == actorAdminId
                && item.RoleCode == "ADMIN"
                && item.StatusCode == "ACTIVE"
                && item.DeletedAtUtc == null,
            cancellationToken);
        if (!valid)
        {
            throw new UnauthorizedAccessException("Phiên quản trị không còn hợp lệ.");
        }
    }

    private void AddAudit(Guid actorAdminId, string eventCode, string? ipAddress, object details) =>
        database.SecurityAuditLogs.Add(new SecurityAuditLog
        {
            UserId = actorAdminId,
            EventCode = eventCode,
            OutcomeCode = "SUCCESS",
            IpAddress = ipAddress,
            DeviceId = "WEB_ADMIN",
            DetailsJson = JsonSerializer.Serialize(details),
            CreatedAtUtc = DateTime.UtcNow,
        });

    private static void ValidateDateRange(DateOnly fromDate, DateOnly toDate)
    {
        if (toDate < fromDate)
        {
            throw new InvalidOperationException("Ngày kết thúc phải từ ngày bắt đầu trở đi.");
        }
        if (toDate.DayNumber - fromDate.DayNumber > 366)
        {
            throw new InvalidOperationException("Mỗi báo cáo được xem tối đa 367 ngày.");
        }
    }

    private static string NormalizeRateType(string? value)
    {
        var result = value?.Trim().ToUpperInvariant() ?? string.Empty;
        if (result is not (FinancialCostRateTypes.CloudToken or FinancialCostRateTypes.UsageUnit))
        {
            throw new InvalidOperationException("Loại bảng giá không hợp lệ.");
        }
        return result;
    }

    private static string NormalizeCode(string? value, int maxLength, string fieldName)
    {
        var result = value?.Trim().ToUpperInvariant() ?? string.Empty;
        if (result.Length is < 1 || result.Length > maxLength
            || result.Any(character => !(char.IsLetterOrDigit(character) || character is '_' or '-' or '.')))
        {
            throw new InvalidOperationException($"{fieldName} không hợp lệ.");
        }
        return result;
    }

    private static string? NormalizeOptionalCode(string? value, int maxLength) =>
        string.IsNullOrWhiteSpace(value) ? null : NormalizeCode(value, maxLength, "Mã tác vụ");

    private static string? NormalizeOptional(string? value, int maxLength)
    {
        var result = value?.Trim();
        if (string.IsNullOrEmpty(result))
        {
            return null;
        }
        if (result.Length > maxLength)
        {
            throw new InvalidOperationException($"Giá trị không được vượt quá {maxLength} ký tự.");
        }
        return result;
    }

    private static string NormalizeRequired(string? value, int maxLength, string fieldName)
    {
        var result = value?.Trim() ?? string.Empty;
        if (result.Length is < 2 || result.Length > maxLength)
        {
            throw new InvalidOperationException($"{fieldName} phải dài từ 2 đến {maxLength} ký tự.");
        }
        return result;
    }

    private static string NormalizeCurrency(string? value)
    {
        var result = value?.Trim().ToUpperInvariant() ?? string.Empty;
        if (result.Length != 3 || result.Any(character => character is < 'A' or > 'Z'))
        {
            throw new InvalidOperationException("Mã tiền tệ phải gồm đúng 3 chữ cái, ví dụ VND hoặc USD.");
        }
        return result;
    }

    private static void EnsureNonNegative(params decimal[] values)
    {
        if (values.Any(value => value < 0m))
        {
            throw new InvalidOperationException("Đơn giá không được là số âm.");
        }
    }

    private static DateTime EnsureUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc),
    };

    private static decimal SumAdjustment(IEnumerable<AdjustmentRow> rows, string type) =>
        rows.Where(item => item.AdjustmentTypeCode == type).Sum(item => item.AmountVnd);

    public static string AdjustmentTypeDisplayName(string type) => type switch
    {
        FinancialAdjustmentTypes.Refund => "Hoàn tiền",
        FinancialAdjustmentTypes.PaymentFee => "Phí thanh toán",
        FinancialAdjustmentTypes.OperatingCost => "Chi phí vận hành",
        FinancialAdjustmentTypes.OtherCost => "Chi phí khác",
        _ => type,
    };

    private sealed record PaidPurchaseRow(
        Guid OrderId,
        Guid UserId,
        Guid PlanId,
        string PlanCode,
        string PlanName,
        decimal AmountVnd,
        string CurrencyCode,
        DateTime PaidAtUtc);

    private sealed record AdjustmentRow(
        Guid AdjustmentId,
        string AdjustmentTypeCode,
        Guid? OrderId,
        Guid? PlanId,
        decimal AmountVnd,
        DateTime OccurredAtUtc);

    private sealed record CostRow(
        Guid? PlanId,
        string Category,
        string Provider,
        string Detail,
        decimal? CostAmountVnd,
        string CostStatusCode,
        DateTime OccurredAtUtc);
}

public static class FinancialReportingClock
{
    public static readonly TimeZoneInfo TimeZone = ResolveTimeZone();

    public static DateTime StartOfLocalDateUtc(DateOnly date) =>
        TimeZoneInfo.ConvertTimeToUtc(
            DateTime.SpecifyKind(date.ToDateTime(TimeOnly.MinValue), DateTimeKind.Unspecified),
            TimeZone);

    public static DateOnly ToLocalDate(DateTime utc) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(
            DateTime.SpecifyKind(utc, DateTimeKind.Utc),
            TimeZone));

    public static DateTime ToLocalDateTime(DateTime utc) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), TimeZone);

    public static DateTime LocalDateTimeToUtc(DateTime local) =>
        TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), TimeZone);

    private static TimeZoneInfo ResolveTimeZone()
    {
        foreach (var id in new[] { "SE Asia Standard Time", "Asia/Bangkok" })
        {
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById(id);
            }
            catch (TimeZoneNotFoundException)
            {
            }
        }
        return TimeZoneInfo.Utc;
    }
}

public sealed record AdminFinanceReport(
    DateOnly FromDate,
    DateOnly ToDate,
    Guid? PlanId,
    AdminFinanceOverview Overview,
    IReadOnlyList<AdminFinanceTrendItem> Trend,
    IReadOnlyList<AdminFinanceTopPlanItem> TopPlans,
    IReadOnlyList<AdminFinanceCostBreakdownItem> CostBreakdown,
    IReadOnlyList<AdminFinanceAdjustmentItem> RecentAdjustments,
    IReadOnlyList<AdminFinanceCostRateItem> CostRates,
    IReadOnlyList<AdminFinancePlanOption> Plans);

public sealed record AdminFinanceOverview(
    decimal GrossRevenueVnd,
    decimal RefundVnd,
    decimal PaymentFeeVnd,
    decimal NetRevenueVnd,
    decimal UsageCostVnd,
    decimal OperatingCostVnd,
    decimal NetProfitVnd,
    decimal MarginPercent,
    int PaidOrders,
    int UniqueBuyers,
    int UnsupportedCurrencyOrders,
    int PricedUsageRows,
    int UnpricedUsageRows,
    decimal CostCoveragePercent);

public sealed record AdminFinanceTrendItem(DateOnly Date, decimal RevenueVnd, decimal ProfitVnd);

public sealed record AdminFinanceTopPlanItem(
    Guid PlanId,
    string PlanCode,
    string PlanName,
    int PurchaseCount,
    int UniqueBuyers,
    decimal RevenueVnd,
    decimal TotalDeductionsVnd,
    decimal ProfitVnd);

public sealed record AdminFinanceCostBreakdownItem(
    string Category,
    string Provider,
    string Detail,
    decimal AmountVnd,
    int RecordCount);

public sealed record AdminFinanceAdjustmentItem(
    Guid AdjustmentId,
    string TypeCode,
    string Description,
    string? OrderNumber,
    decimal Amount,
    string CurrencyCode,
    decimal ExchangeRateToVnd,
    decimal AmountVnd,
    DateTime OccurredAtUtc,
    string StatusCode,
    string CreatedByEmail);

public sealed record AdminFinanceCostRateItem(
    Guid CostRateId,
    string RateTypeCode,
    string DisplayName,
    string ProviderCode,
    string? ModelId,
    string? OperationCode,
    string UnitCode,
    decimal InputCostPerMillion,
    decimal OutputCostPerMillion,
    decimal CachedInputCostPerMillion,
    decimal RequestUnitCost,
    decimal FlatUnitCost,
    string CurrencyCode,
    decimal ExchangeRateToVnd,
    DateTime EffectiveFromUtc,
    DateTime? EffectiveToUtc,
    bool IsActive);

public sealed record AdminFinancePlanOption(Guid PlanId, string PlanCode, string DisplayName, bool IsActive);
