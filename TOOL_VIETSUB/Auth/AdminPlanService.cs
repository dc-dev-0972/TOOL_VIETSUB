using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TOOL_VIETSUB.Cloud;
using TOOL_VIETSUB.Data;
using TOOL_VIETSUB.Models;

namespace TOOL_VIETSUB.Auth;

public sealed class AdminPlanService(ToolVietSubDbContext database)
{
    private static readonly string[] Providers = ["openai", "gemini", "deepseek", "groq"];

    public async Task<IReadOnlyList<AdminServicePlan>> GetPlansAsync(
        CancellationToken cancellationToken)
    {
        var nowUtc = DateTime.UtcNow;
        var activeSubscriberCounts = await database.UserSubscriptions.AsNoTracking()
            .Where(item => item.StatusCode == "ACTIVE"
                && item.StartsAtUtc <= nowUtc
                && (item.EndsAtUtc == null || item.EndsAtUtc > nowUtc))
            .GroupBy(item => item.PlanId)
            .Select(group => new { PlanId = group.Key, Count = group.Count() })
            .ToDictionaryAsync(item => item.PlanId, item => item.Count, cancellationToken);

        var plans = await database.ServicePlans.AsNoTracking()
            .Include(item => item.CloudPolicies)
            .Include(item => item.CloudPoolLinks)
                .ThenInclude(link => link.Pool)
            .OrderByDescending(item => item.IsActive)
            .ThenBy(item => item.PriceAmount)
            .ThenBy(item => item.DisplayName)
            .ToArrayAsync(cancellationToken);

        return plans.Select(plan => new AdminServicePlan(
            plan.PlanId,
            plan.PlanCode,
            plan.DisplayName,
            plan.Description,
            plan.MonthlyQuotaMinutes,
            plan.MaxVideoMinutes,
            plan.PriceAmount,
            plan.CurrencyCode,
            plan.BillingPeriodDays,
            plan.IsPublic,
            plan.IsActive,
            activeSubscriberCounts.GetValueOrDefault(plan.PlanId),
            ParseFeatures(plan.FeaturesJson),
            plan.CloudPolicies.OrderBy(item => item.ProviderCode).Select(policy =>
                new AdminServicePlanCloudPolicy(
                    policy.ProviderCode,
                    policy.AllocationMode,
                    decimal.ToInt64(policy.MonthlyTokenLimit),
                    ParseModels(policy.AllowedModelsJson),
                    policy.AllowSharedFallback,
                    policy.IsActive,
                    plan.CloudPoolLinks
                        .Where(link => link.Pool.ProviderCode == policy.ProviderCode)
                        .Select(link => link.Pool.DisplayName)
                        .Order(StringComparer.OrdinalIgnoreCase)
                        .ToArray()))
                .ToArray()))
            .ToArray();
    }

    public async Task<Guid> CreatePlanAsync(
        Guid actorAdminId,
        string? planCode,
        string? displayName,
        string? description,
        Guid? templatePlanId,
        decimal? monthlyQuotaMinutes,
        decimal? maxVideoMinutes,
        decimal priceAmount,
        string? currencyCode,
        int billingPeriodDays,
        bool isPublic,
        bool isActive,
        string? features,
        string? ipAddress,
        CancellationToken cancellationToken)
    {
        var code = NormalizePlanCode(planCode);
        var planName = NormalizeDisplayName(displayName);
        var planDescription = NormalizeDescription(description);
        var currency = ValidateCommercialSettings(
            monthlyQuotaMinutes,
            maxVideoMinutes,
            priceAmount,
            currencyCode,
            billingPeriodDays);

        await using var transaction = await database.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);
        await EnsureAdminAsync(actorAdminId, cancellationToken);

        if (await database.ServicePlans.AnyAsync(item => item.PlanCode == code, cancellationToken))
        {
            throw new InvalidOperationException($"Mã gói {code} đã tồn tại. Hãy chọn một mã khác.");
        }

        ServicePlan? template = null;
        if (templatePlanId.HasValue)
        {
            template = await database.ServicePlans
                .Include(item => item.CloudPolicies)
                .Include(item => item.CloudPoolLinks)
                .SingleOrDefaultAsync(item => item.PlanId == templatePlanId.Value, cancellationToken)
                ?? throw new InvalidOperationException("Không tìm thấy gói mẫu đã chọn.");
        }

        var nowUtc = DateTime.UtcNow;
        var plan = new ServicePlan
        {
            PlanId = Guid.NewGuid(),
            PlanCode = code,
            DisplayName = planName,
            Description = planDescription,
            MonthlyQuotaMinutes = template?.MonthlyQuotaMinutes ?? monthlyQuotaMinutes,
            MaxVideoMinutes = template?.MaxVideoMinutes ?? maxVideoMinutes,
            FeaturesJson = template?.FeaturesJson ?? JsonSerializer.Serialize(ParseList(features)),
            PriceAmount = priceAmount,
            CurrencyCode = currency,
            BillingPeriodDays = billingPeriodDays,
            IsPublic = isPublic,
            IsActive = isActive,
            CreatedAtUtc = nowUtc,
            UpdatedAtUtc = nowUtc,
        };
        database.ServicePlans.Add(plan);

        if (template is not null)
        {
            database.ServicePlanCloudPolicies.AddRange(template.CloudPolicies.Select(policy =>
                new ServicePlanCloudPolicy
                {
                    PlanId = plan.PlanId,
                    ProviderCode = policy.ProviderCode,
                    AllocationMode = policy.AllocationMode,
                    MonthlyTokenLimit = policy.MonthlyTokenLimit,
                    AllowedModelsJson = policy.AllowedModelsJson,
                    AllowSharedFallback = policy.AllowSharedFallback,
                    IsActive = policy.IsActive,
                    CreatedAtUtc = nowUtc,
                    UpdatedAtUtc = nowUtc,
                }));
            database.CloudKeyPoolPlans.AddRange(template.CloudPoolLinks.Select(link =>
                new CloudKeyPoolPlan
                {
                    PoolId = link.PoolId,
                    PlanId = plan.PlanId,
                    CreatedAtUtc = nowUtc,
                }));
        }
        else
        {
            database.ServicePlanCloudPolicies.AddRange(Providers.Select(provider =>
                new ServicePlanCloudPolicy
                {
                    PlanId = plan.PlanId,
                    ProviderCode = provider,
                    AllocationMode = CloudCredentialAllocationModes.Shared,
                    MonthlyTokenLimit = 0,
                    AllowedModelsJson = "[\"*\"]",
                    AllowSharedFallback = false,
                    IsActive = false,
                    CreatedAtUtc = nowUtc,
                    UpdatedAtUtc = nowUtc,
                }));
        }

        AddAudit(actorAdminId, "ADMIN_PLAN_CREATE", ipAddress, new
        {
            plan.PlanId,
            plan.PlanCode,
            plan.DisplayName,
            templatePlanId,
            templatePlanCode = template?.PlanCode,
            clonedCloudPolicyCount = template?.CloudPolicies.Count ?? 0,
            clonedPoolLinkCount = template?.CloudPoolLinks.Count ?? 0,
            plan.IsPublic,
            plan.IsActive,
        });
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return plan.PlanId;
    }

    public async Task SavePlanAsync(
        Guid actorAdminId,
        Guid planId,
        string? displayName,
        string? description,
        decimal? monthlyQuotaMinutes,
        decimal? maxVideoMinutes,
        decimal priceAmount,
        string? currencyCode,
        int billingPeriodDays,
        bool isPublic,
        string? features,
        string? ipAddress,
        CancellationToken cancellationToken)
    {
        var planName = NormalizeDisplayName(displayName);
        var planDescription = NormalizeDescription(description);
        var currency = ValidateCommercialSettings(
            monthlyQuotaMinutes,
            maxVideoMinutes,
            priceAmount,
            currencyCode,
            billingPeriodDays);

        await EnsureAdminAsync(actorAdminId, cancellationToken);
        var plan = await database.ServicePlans.SingleOrDefaultAsync(
            item => item.PlanId == planId,
            cancellationToken)
            ?? throw new InvalidOperationException("Không tìm thấy gói dịch vụ.");

        var previous = new
        {
            plan.DisplayName,
            plan.Description,
            plan.MonthlyQuotaMinutes,
            plan.MaxVideoMinutes,
            plan.PriceAmount,
            plan.CurrencyCode,
            plan.BillingPeriodDays,
            plan.IsPublic,
            plan.FeaturesJson,
        };
        plan.DisplayName = planName;
        plan.Description = planDescription;
        plan.MonthlyQuotaMinutes = monthlyQuotaMinutes;
        plan.MaxVideoMinutes = maxVideoMinutes;
        plan.PriceAmount = priceAmount;
        plan.CurrencyCode = currency;
        plan.BillingPeriodDays = billingPeriodDays;
        plan.IsPublic = isPublic;
        plan.FeaturesJson = JsonSerializer.Serialize(ParseList(features));
        plan.UpdatedAtUtc = DateTime.UtcNow;
        AddAudit(actorAdminId, "ADMIN_PLAN_UPDATE", ipAddress, new
        {
            plan.PlanId,
            plan.PlanCode,
            previous,
            current = new
            {
                plan.DisplayName,
                plan.Description,
                plan.MonthlyQuotaMinutes,
                plan.MaxVideoMinutes,
                plan.PriceAmount,
                plan.CurrencyCode,
                plan.BillingPeriodDays,
                plan.IsPublic,
                plan.FeaturesJson,
            },
        });
        await database.SaveChangesAsync(cancellationToken);
    }

    public async Task SetPlanActiveAsync(
        Guid actorAdminId,
        Guid planId,
        bool isActive,
        string? ipAddress,
        CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);
        await EnsureAdminAsync(actorAdminId, cancellationToken);
        var plan = await database.ServicePlans.SingleOrDefaultAsync(
            item => item.PlanId == planId,
            cancellationToken)
            ?? throw new InvalidOperationException("Không tìm thấy gói dịch vụ.");

        if (plan.IsActive == isActive)
        {
            await transaction.CommitAsync(cancellationToken);
            return;
        }
        if (!isActive && plan.PlanCode.Equals("FREE", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Không thể tắt gói FREE vì hệ thống dùng gói này làm quyền mặc định.");
        }

        var activeSubscriberCount = 0;
        if (!isActive)
        {
            var nowUtc = DateTime.UtcNow;
            activeSubscriberCount = await database.UserSubscriptions.CountAsync(
                item => item.PlanId == planId
                    && item.StatusCode == "ACTIVE"
                    && item.StartsAtUtc <= nowUtc
                    && (item.EndsAtUtc == null || item.EndsAtUtc > nowUtc),
                cancellationToken);
            if (activeSubscriberCount > 0)
            {
                throw new InvalidOperationException(
                    $"Không thể tắt gói khi còn {activeSubscriberCount} thuê bao đang hoạt động. Hãy chuyển gói cho người dùng trước.");
            }
        }

        plan.IsActive = isActive;
        plan.UpdatedAtUtc = DateTime.UtcNow;
        AddAudit(actorAdminId, "ADMIN_PLAN_STATUS_UPDATE", ipAddress, new
        {
            plan.PlanId,
            plan.PlanCode,
            previousIsActive = !isActive,
            isActive,
            activeSubscriberCount,
        });
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task SavePolicyAsync(
        Guid actorAdminId,
        Guid planId,
        string? providerCode,
        string? allocationMode,
        long monthlyTokenLimit,
        string? allowedModels,
        bool allowSharedFallback,
        bool isActive,
        string? ipAddress,
        CancellationToken cancellationToken)
    {
        var provider = providerCode?.Trim().ToLowerInvariant() ?? string.Empty;
        var mode = allocationMode?.Trim().ToUpperInvariant() ?? string.Empty;
        if (!Providers.Contains(provider, StringComparer.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Nhà cung cấp Cloud không hợp lệ.");
        }
        if (mode is not (CloudCredentialAllocationModes.Shared or CloudCredentialAllocationModes.Dedicated))
        {
            throw new InvalidOperationException("Chế độ key của gói không hợp lệ.");
        }
        if (monthlyTokenLimit is < 0 or > 1_000_000_000_000)
        {
            throw new InvalidOperationException("Hạn mức token nằm ngoài giới hạn cho phép.");
        }
        var models = ParseList(allowedModels);
        if (models.Length == 0)
        {
            throw new InvalidOperationException("Hãy cấu hình ít nhất một model hoặc ký tự *.");
        }

        await EnsureAdminAsync(actorAdminId, cancellationToken);
        var policy = await database.ServicePlanCloudPolicies.SingleOrDefaultAsync(
            item => item.PlanId == planId && item.ProviderCode == provider,
            cancellationToken);
        if (policy is null)
        {
            var planExists = await database.ServicePlans.AnyAsync(
                item => item.PlanId == planId,
                cancellationToken);
            if (!planExists)
            {
                throw new InvalidOperationException("Không tìm thấy gói dịch vụ.");
            }
            policy = new ServicePlanCloudPolicy
            {
                PlanId = planId,
                ProviderCode = provider,
                CreatedAtUtc = DateTime.UtcNow,
            };
            database.ServicePlanCloudPolicies.Add(policy);
        }

        policy.AllocationMode = mode;
        policy.MonthlyTokenLimit = monthlyTokenLimit;
        policy.AllowedModelsJson = JsonSerializer.Serialize(models);
        policy.AllowSharedFallback = allowSharedFallback;
        policy.IsActive = isActive;
        policy.UpdatedAtUtc = DateTime.UtcNow;
        AddAudit(actorAdminId, "ADMIN_PLAN_CLOUD_POLICY_UPDATE", ipAddress, new
        {
            planId,
            provider,
            mode,
            monthlyTokenLimit,
            models,
            allowSharedFallback,
            isActive,
        });
        await database.SaveChangesAsync(cancellationToken);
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

    private void AddAudit(
        Guid actorAdminId,
        string eventCode,
        string? ipAddress,
        object details) => database.SecurityAuditLogs.Add(new SecurityAuditLog
        {
            UserId = actorAdminId,
            EventCode = eventCode,
            OutcomeCode = "SUCCESS",
            IpAddress = ipAddress,
            DeviceId = "WEB_ADMIN",
            DetailsJson = JsonSerializer.Serialize(details),
            CreatedAtUtc = DateTime.UtcNow,
        });

    private static string NormalizePlanCode(string? planCode)
    {
        var code = planCode?.Trim().ToUpperInvariant() ?? string.Empty;
        if (code.Length is < 1 or > 30
            || code.Any(character => !((character is >= 'A' and <= 'Z')
                || (character is >= '0' and <= '9')
                || character is '_' or '-')))
        {
            throw new InvalidOperationException(
                "Mã gói phải dài 1-30 ký tự và chỉ gồm chữ in hoa, số, dấu gạch ngang hoặc gạch dưới.");
        }
        return code;
    }

    private static string NormalizeDisplayName(string? displayName)
    {
        var name = displayName?.Trim() ?? string.Empty;
        if (name.Length is < 1 or > 100)
        {
            throw new InvalidOperationException("Tên gói phải dài từ 1 đến 100 ký tự.");
        }
        return name;
    }

    private static string? NormalizeDescription(string? description)
    {
        var value = description?.Trim();
        if (value?.Length > 500)
        {
            throw new InvalidOperationException("Mô tả gói không được vượt quá 500 ký tự.");
        }
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }

    private static string ValidateCommercialSettings(
        decimal? monthlyQuotaMinutes,
        decimal? maxVideoMinutes,
        decimal priceAmount,
        string? currencyCode,
        int billingPeriodDays)
    {
        if (monthlyQuotaMinutes is < 0 or > 1_000_000
            || maxVideoMinutes is < 1 or > 10_000
            || priceAmount is < 0 or > 1_000_000_000_000m
            || billingPeriodDays is < 1 or > 3650)
        {
            throw new InvalidOperationException("Thông số gói dịch vụ nằm ngoài giới hạn cho phép.");
        }
        var currency = currencyCode?.Trim().ToUpperInvariant() ?? string.Empty;
        if (currency.Length != 3 || currency.Any(character => character is < 'A' or > 'Z'))
        {
            throw new InvalidOperationException("Mã tiền tệ phải gồm đúng 3 chữ cái.");
        }
        return currency;
    }

    private static string[] ParseList(string? value) =>
        (value ?? string.Empty)
            .Split([',', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(item => item.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

    private static IReadOnlyList<string> ParseFeatures(string json) => ParseJsonList(json);

    private static IReadOnlyList<string> ParseModels(string json) => ParseJsonList(json);

    private static IReadOnlyList<string> ParseJsonList(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<string[]>(json) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}

public sealed record AdminServicePlan(
    Guid PlanId,
    string PlanCode,
    string DisplayName,
    string? Description,
    decimal? MonthlyQuotaMinutes,
    decimal? MaxVideoMinutes,
    decimal PriceAmount,
    string CurrencyCode,
    int BillingPeriodDays,
    bool IsPublic,
    bool IsActive,
    int ActiveSubscriberCount,
    IReadOnlyList<string> Features,
    IReadOnlyList<AdminServicePlanCloudPolicy> CloudPolicies);

public sealed record AdminServicePlanCloudPolicy(
    string ProviderCode,
    string AllocationMode,
    long MonthlyTokenLimit,
    IReadOnlyList<string> AllowedModels,
    bool AllowSharedFallback,
    bool IsActive,
    IReadOnlyList<string> PoolNames);
