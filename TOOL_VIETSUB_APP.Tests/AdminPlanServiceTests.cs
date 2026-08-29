using Microsoft.EntityFrameworkCore;
using TOOL_VIETSUB.Auth;
using TOOL_VIETSUB.Data;

namespace TOOL_VIETSUB_APP.Tests;

[Collection("SQL Server integration")]
public sealed class AdminPlanServiceTests
{
    [SqlServerFact]
    public async Task CreateEditAndDisablePlan_ClonesTemplateAndWritesAudit()
    {
        var suffix = Guid.NewGuid().ToString("N")[..12].ToUpperInvariant();
        var planCode = $"TEST_{suffix}";
        Guid? createdPlanId = null;
        try
        {
            await using var database = CreateDatabase();
            var adminId = await GetActiveAdminIdAsync(database);
            var template = await database.ServicePlans.AsNoTracking()
                .Include(item => item.CloudPolicies)
                .Include(item => item.CloudPoolLinks)
                .Where(item => item.IsActive)
                .OrderByDescending(item => item.CloudPolicies.Count)
                .ThenByDescending(item => item.CloudPoolLinks.Count)
                .FirstAsync();
            var service = new AdminPlanService(database);

            createdPlanId = await service.CreatePlanAsync(
                adminId,
                planCode.ToLowerInvariant(),
                "Gói kiểm thử",
                "Tạo từ gói mẫu",
                template.PlanId,
                1,
                1,
                149_000,
                "vnd",
                30,
                false,
                true,
                "ocr.detect",
                "127.0.0.1",
                CancellationToken.None);

            database.ChangeTracker.Clear();
            var created = await database.ServicePlans.AsNoTracking()
                .Include(item => item.CloudPolicies)
                .Include(item => item.CloudPoolLinks)
                .SingleAsync(item => item.PlanId == createdPlanId.Value);
            Assert.Equal(planCode, created.PlanCode);
            Assert.Equal(template.MonthlyQuotaMinutes, created.MonthlyQuotaMinutes);
            Assert.Equal(template.MaxVideoMinutes, created.MaxVideoMinutes);
            Assert.Equal(template.FeaturesJson, created.FeaturesJson);
            Assert.Equal(template.CloudPolicies.Count, created.CloudPolicies.Count);
            Assert.Equal(template.CloudPoolLinks.Count, created.CloudPoolLinks.Count);

            await service.SavePlanAsync(
                adminId,
                created.PlanId,
                "Gói kiểm thử đã đổi tên",
                "Mô tả đã cập nhật",
                456,
                90,
                199_000,
                "VND",
                45,
                true,
                "subtitle.transcribe,video.export",
                "127.0.0.1",
                CancellationToken.None);
            await service.SetPlanActiveAsync(
                adminId,
                created.PlanId,
                false,
                "127.0.0.1",
                CancellationToken.None);

            database.ChangeTracker.Clear();
            var updated = await database.ServicePlans.AsNoTracking()
                .SingleAsync(item => item.PlanId == created.PlanId);
            Assert.Equal("Gói kiểm thử đã đổi tên", updated.DisplayName);
            Assert.Equal("Mô tả đã cập nhật", updated.Description);
            Assert.Equal(456, updated.MonthlyQuotaMinutes);
            Assert.Equal(90, updated.MaxVideoMinutes);
            Assert.Equal(199_000, updated.PriceAmount);
            Assert.Equal(45, updated.BillingPeriodDays);
            Assert.True(updated.IsPublic);
            Assert.False(updated.IsActive);
            Assert.Contains("subtitle.transcribe", updated.FeaturesJson);
            Assert.Contains("video.export", updated.FeaturesJson);
            Assert.True(await database.SecurityAuditLogs.AsNoTracking().AnyAsync(item =>
                item.EventCode == "ADMIN_PLAN_CREATE"
                && item.DetailsJson != null
                && item.DetailsJson.Contains(planCode)));
            Assert.True(await database.SecurityAuditLogs.AsNoTracking().AnyAsync(item =>
                item.EventCode == "ADMIN_PLAN_UPDATE"
                && item.DetailsJson != null
                && item.DetailsJson.Contains(planCode)));
            Assert.True(await database.SecurityAuditLogs.AsNoTracking().AnyAsync(item =>
                item.EventCode == "ADMIN_PLAN_STATUS_UPDATE"
                && item.DetailsJson != null
                && item.DetailsJson.Contains(planCode)));
        }
        finally
        {
            await CleanupAsync(planCode, createdPlanId);
        }
    }

    [SqlServerFact]
    public async Task CreatePlanRejectsDuplicateCode_AndFreePlanCannotBeDisabled()
    {
        var suffix = Guid.NewGuid().ToString("N")[..12].ToUpperInvariant();
        var planCode = $"TEST_{suffix}";
        Guid? createdPlanId = null;
        try
        {
            await using var database = CreateDatabase();
            var adminId = await GetActiveAdminIdAsync(database);
            var freePlanId = await database.ServicePlans.AsNoTracking()
                .Where(item => item.PlanCode == "FREE")
                .Select(item => item.PlanId)
                .SingleAsync();
            var service = new AdminPlanService(database);

            createdPlanId = await service.CreatePlanAsync(
                adminId,
                planCode,
                "Gói kiểm tra trùng mã",
                null,
                null,
                20,
                10,
                0,
                "VND",
                30,
                false,
                true,
                "ocr.detect",
                null,
                CancellationToken.None);

            var duplicate = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.CreatePlanAsync(
                    adminId,
                    planCode.ToLowerInvariant(),
                    "Tên khác",
                    null,
                    null,
                    null,
                    null,
                    0,
                    "VND",
                    30,
                    false,
                    true,
                    null,
                    null,
                    CancellationToken.None));
            Assert.Contains("đã tồn tại", duplicate.Message);

            var freeProtection = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.SetPlanActiveAsync(
                    adminId,
                    freePlanId,
                    false,
                    null,
                    CancellationToken.None));
            Assert.Contains("FREE", freeProtection.Message);
        }
        finally
        {
            await CleanupAsync(planCode, createdPlanId);
        }
    }

    private static async Task<Guid> GetActiveAdminIdAsync(ToolVietSubDbContext database) =>
        await database.Users.AsNoTracking()
            .Where(item => item.RoleCode == "ADMIN"
                && item.StatusCode == "ACTIVE"
                && item.DeletedAtUtc == null)
            .Select(item => item.UserId)
            .FirstAsync();

    private static async Task CleanupAsync(string planCode, Guid? planId)
    {
        await using var cleanup = CreateDatabase();
        await cleanup.SecurityAuditLogs
            .Where(item => item.DetailsJson != null && item.DetailsJson.Contains(planCode))
            .ExecuteDeleteAsync();
        if (planId.HasValue)
        {
            await cleanup.ServicePlans
                .Where(item => item.PlanId == planId.Value)
                .ExecuteDeleteAsync();
        }
    }

    private static ToolVietSubDbContext CreateDatabase()
    {
        var options = new DbContextOptionsBuilder<ToolVietSubDbContext>()
            .UseSqlServer(TestDatabase.ConnectionString)
            .EnableDetailedErrors()
            .Options;
        return new ToolVietSubDbContext(options);
    }
}
