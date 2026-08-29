using Microsoft.EntityFrameworkCore;
using TOOL_VIETSUB.Data;
using TOOL_VIETSUB.Finance;
using TOOL_VIETSUB.Models;
using TOOL_VIETSUB.Purchases;

namespace TOOL_VIETSUB_APP.Tests;

[Collection("SQL Server integration")]
public sealed class AdminFinanceServiceTests
{
    [SqlServerFact]
    public async Task Report_UsesPaidAmount_SubtractsCosts_AndRanksPlan()
    {
        var suffix = Guid.NewGuid().ToString("N");
        var userId = Guid.NewGuid();
        var orderId = Guid.NewGuid();
        var paymentId = Guid.NewGuid();
        var subscriptionId = Guid.NewGuid();
        Guid? adjustmentId = null;
        var nowUtc = DateTime.UtcNow.AddMinutes(-1);
        try
        {
            await using var database = CreateDatabase();
            var adminId = await GetActiveAdminIdAsync(database);
            var plan = await database.ServicePlans.AsNoTracking()
                .Where(item => item.IsActive)
                .OrderByDescending(item => item.PriceAmount)
                .FirstAsync();
            database.Users.Add(new User
            {
                UserId = userId,
                Email = $"finance-{suffix}@local.invalid",
                PasswordHash = "finance-test-not-a-login",
                DisplayName = "Finance test user",
                RoleCode = "USER",
                StatusCode = "ACTIVE",
                EmailConfirmed = true,
                CreatedAtUtc = nowUtc,
                UpdatedAtUtc = nowUtc,
            });
            database.PurchaseOrders.Add(new PurchaseOrder
            {
                OrderId = orderId,
                OrderNumber = $"FIN{suffix[..24].ToUpperInvariant()}",
                UserId = userId,
                PlanId = plan.PlanId,
                StatusCode = PurchaseOrderStatuses.Paid,
                PaymentProviderCode = "SEPAY",
                ExternalPaymentId = $"finance-ext-{suffix}",
                IdempotencyKey = $"finance-idem-{suffix}",
                PriceAmount = 100_000m,
                CurrencyCode = "VND",
                BillingPeriodDays = 30,
                PlanCodeSnapshot = plan.PlanCode,
                PlanNameSnapshot = plan.DisplayName,
                SourceCode = "WEB_CHECKOUT",
                ActivatedSubscriptionId = subscriptionId,
                CreatedAtUtc = nowUtc,
                UpdatedAtUtc = nowUtc,
                PaidAtUtc = nowUtc,
            });
            database.UserSubscriptions.Add(new UserSubscription
            {
                SubscriptionId = subscriptionId,
                UserId = userId,
                PlanId = plan.PlanId,
                StatusCode = "ACTIVE",
                StartsAtUtc = nowUtc,
                EndsAtUtc = nowUtc.AddDays(30),
                CreatedAtUtc = nowUtc,
                UpdatedAtUtc = nowUtc,
            });
            database.PurchasePaymentTransactions.Add(new PurchasePaymentTransaction
            {
                PaymentTransactionId = paymentId,
                OrderId = orderId,
                ProviderCode = "SEPAY",
                StatusCode = PurchasePaymentStatuses.Paid,
                TransactionCode = $"FINTX{suffix[..24].ToUpperInvariant()}",
                ProviderTransactionId = $"finance-provider-{suffix}",
                BankCode = "TEST",
                ReceiverBankName = "Test bank",
                ReceiverAccountNumber = "000000",
                ReceiverAccountName = "Test receiver",
                QrUrl = "https://local.invalid/qr",
                TransferContent = $"FIN{suffix[..12].ToUpperInvariant()}",
                ExpectedAmount = 100_000m,
                PaidAmount = 100_000m,
                ExpiresAtUtc = nowUtc.AddMinutes(10),
                PaidAtUtc = nowUtc,
                CreatedAtUtc = nowUtc,
                UpdatedAtUtc = nowUtc,
            });
            database.UsageRecords.Add(new UsageRecord
            {
                UsageRecordId = Guid.NewGuid(),
                UserId = userId,
                ProviderCode = "DESKTOP_APP",
                OperationCode = "MEDIA_PROCESSING",
                Quantity = 10m,
                UnitCode = "MINUTE",
                UnitCost = 3_000m,
                TotalCost = 30_000m,
                CurrencyCode = "VND",
                ExchangeRateToVnd = 1m,
                TotalCostVnd = 30_000m,
                CostStatusCode = FinancialCostStatuses.Priced,
                PlanId = plan.PlanId,
                ExternalRequestId = Guid.NewGuid().ToString("N"),
                OccurredAtUtc = nowUtc,
                CreatedAtUtc = nowUtc,
            });
            await database.SaveChangesAsync();

            var service = new AdminFinanceService(database, new FinancialCostService(database));
            adjustmentId = await service.CreateAdjustmentAsync(
                adminId,
                FinancialAdjustmentTypes.PaymentFee,
                $"FIN{suffix[..24].ToUpperInvariant()}",
                "Phí thanh toán kiểm thử",
                5_000m,
                "VND",
                1m,
                nowUtc,
                "127.0.0.1",
                CancellationToken.None);

            database.ChangeTracker.Clear();
            var day = FinancialReportingClock.ToLocalDate(nowUtc);
            var report = await service.GetReportAsync(day, day, null, CancellationToken.None);

            Assert.Equal(100_000m, report.Overview.GrossRevenueVnd);
            Assert.Equal(5_000m, report.Overview.PaymentFeeVnd);
            Assert.Equal(95_000m, report.Overview.NetRevenueVnd);
            Assert.Equal(30_000m, report.Overview.UsageCostVnd);
            Assert.Equal(65_000m, report.Overview.NetProfitVnd);
            Assert.Equal(1, report.Overview.PaidOrders);
            var topPlan = Assert.Single(report.TopPlans, item => item.PlanId == plan.PlanId);
            Assert.Equal(1, topPlan.PurchaseCount);
            Assert.Equal(65_000m, topPlan.ProfitVnd);
        }
        finally
        {
            await using var cleanup = CreateDatabase();
            if (adjustmentId.HasValue)
            {
                var idText = adjustmentId.Value.ToString();
                await cleanup.SecurityAuditLogs
                    .Where(item => item.DetailsJson != null && item.DetailsJson.Contains(idText))
                    .ExecuteDeleteAsync();
                await cleanup.FinancialAdjustments
                    .Where(item => item.AdjustmentId == adjustmentId.Value)
                    .ExecuteDeleteAsync();
            }
            await cleanup.UsageRecords.Where(item => item.UserId == userId).ExecuteDeleteAsync();
            await cleanup.PurchasePaymentTransactions.Where(item => item.OrderId == orderId).ExecuteDeleteAsync();
            await cleanup.PurchaseOrders.Where(item => item.OrderId == orderId).ExecuteDeleteAsync();
            await cleanup.UserSubscriptions.Where(item => item.SubscriptionId == subscriptionId).ExecuteDeleteAsync();
            await cleanup.Users.Where(item => item.UserId == userId).ExecuteDeleteAsync();
        }
    }

    [SqlServerFact]
    public async Task UsageRate_CreatesImmutableCostSnapshotInVnd()
    {
        var provider = $"TEST_{Guid.NewGuid():N}"[..30].ToUpperInvariant();
        Guid? costRateId = null;
        try
        {
            await using var database = CreateDatabase();
            var adminId = await GetActiveAdminIdAsync(database);
            var service = new AdminFinanceService(database, new FinancialCostService(database));
            var effectiveUtc = DateTime.UtcNow.AddMinutes(-5);
            costRateId = await service.CreateCostRateAsync(
                adminId,
                FinancialCostRateTypes.UsageUnit,
                "Test minute rate",
                provider,
                null,
                "MEDIA_PROCESSING",
                "MINUTE",
                0m,
                0m,
                0m,
                0m,
                2m,
                "USD",
                25_000m,
                effectiveUtc,
                "127.0.0.1",
                CancellationToken.None);
            var usage = new UsageRecord
            {
                UsageRecordId = Guid.NewGuid(),
                UserId = adminId,
                ProviderCode = provider,
                OperationCode = "MEDIA_PROCESSING",
                UnitCode = "MINUTE",
                Quantity = 1.5m,
                CurrencyCode = "USD",
                OccurredAtUtc = DateTime.UtcNow,
                CreatedAtUtc = DateTime.UtcNow,
            };

            await new FinancialCostService(database).ApplyUsageCostAsync(usage, CancellationToken.None);

            Assert.Equal(FinancialCostStatuses.Priced, usage.CostStatusCode);
            Assert.Equal(costRateId, usage.CostRateId);
            Assert.Equal(2m, usage.UnitCost);
            Assert.Equal(3m, usage.TotalCost);
            Assert.Equal(75_000m, usage.TotalCostVnd);
        }
        finally
        {
            if (costRateId.HasValue)
            {
                await using var cleanup = CreateDatabase();
                var idText = costRateId.Value.ToString();
                await cleanup.SecurityAuditLogs
                    .Where(item => item.DetailsJson != null && item.DetailsJson.Contains(idText))
                    .ExecuteDeleteAsync();
                await cleanup.FinancialCostRates
                    .Where(item => item.CostRateId == costRateId.Value)
                    .ExecuteDeleteAsync();
            }
        }
    }

    private static async Task<Guid> GetActiveAdminIdAsync(ToolVietSubDbContext database) =>
        await database.Users.AsNoTracking()
            .Where(item => item.RoleCode == "ADMIN"
                && item.StatusCode == "ACTIVE"
                && item.DeletedAtUtc == null)
            .Select(item => item.UserId)
            .FirstAsync();

    private static ToolVietSubDbContext CreateDatabase()
    {
        var options = new DbContextOptionsBuilder<ToolVietSubDbContext>()
            .UseSqlServer(TestDatabase.ConnectionString)
            .EnableDetailedErrors()
            .Options;
        return new ToolVietSubDbContext(options);
    }
}
