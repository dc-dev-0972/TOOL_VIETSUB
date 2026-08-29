using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using TOOL_VIETSUB.Auth;

namespace TOOL_VIETSUB.Pages.Admin;

[Authorize(AuthenticationSchemes = WebAdminAuthenticationDefaults.Scheme, Roles = "ADMIN")]
public sealed class PlansModel(AdminPlanService planService) : PageModel
{
    private static readonly IReadOnlyList<PlanFeatureOption> KnownFeatureOptions =
    [
        new(
            "subtitle.transcribe",
            "Nhận dạng giọng nói",
            "Chuyển lời thoại hoặc âm thanh trong video thành phụ đề có mốc thời gian."),
        new(
            "subtitle.translate",
            "Dịch phụ đề",
            "Dịch nội dung phụ đề sang tiếng Việt hoặc ngôn ngữ đích được người dùng chọn."),
        new(
            "voice.generate",
            "Tạo giọng AI",
            "Tổng hợp giọng đọc từ phụ đề và tạo track âm thanh lồng tiếng cho video."),
        new(
            "ocr.detect",
            "Nhận dạng phụ đề cứng (OCR)",
            "Đọc chữ hoặc phụ đề được chèn trực tiếp trên khung hình video."),
        new(
            "video.export",
            "Xuất video hoàn chỉnh",
            "Render video đầu ra cùng phụ đề, giọng đọc và các thiết lập đã xử lý."),
    ];

    public IReadOnlyList<AdminServicePlan> Plans { get; private set; } = [];

    public IReadOnlyList<PlanFeatureOption> AvailableFeatureOptions => KnownFeatureOptions;

    [TempData]
    public string? SuccessMessage { get; set; }

    [TempData]
    public string? ErrorMessage { get; set; }

    public async Task OnGetAsync(CancellationToken cancellationToken) =>
        await LoadAsync(cancellationToken);

    public async Task<IActionResult> OnPostCreatePlanAsync(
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
        string[]? features,
        CancellationToken cancellationToken)
    {
        if (!TryGetActorId(out var actorAdminId))
        {
            return Challenge(WebAdminAuthenticationDefaults.Scheme);
        }
        try
        {
            await planService.CreatePlanAsync(
                actorAdminId,
                planCode,
                displayName,
                description,
                templatePlanId,
                monthlyQuotaMinutes,
                maxVideoMinutes,
                priceAmount,
                currencyCode,
                billingPeriodDays,
                isPublic,
                isActive,
                string.Join(',', features ?? []),
                HttpContext.Connection.RemoteIpAddress?.ToString(),
                cancellationToken);
            SuccessMessage = "Đã tạo gói dịch vụ mới. Mã gói được khóa để bảo vệ dữ liệu liên quan.";
        }
        catch (UnauthorizedAccessException)
        {
            return Challenge(WebAdminAuthenticationDefaults.Scheme);
        }
        catch (InvalidOperationException exception)
        {
            ErrorMessage = exception.Message;
        }
        catch (DbUpdateException)
        {
            ErrorMessage = "Không thể tạo gói do dữ liệu vừa thay đổi hoặc mã gói đã được sử dụng. Hãy tải lại trang và thử lại.";
        }
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostSavePlanAsync(
        Guid planId,
        string? displayName,
        string? description,
        decimal? monthlyQuotaMinutes,
        decimal? maxVideoMinutes,
        decimal priceAmount,
        string? currencyCode,
        int billingPeriodDays,
        bool isPublic,
        string[]? features,
        CancellationToken cancellationToken)
    {
        if (!TryGetActorId(out var actorAdminId))
        {
            return Challenge(WebAdminAuthenticationDefaults.Scheme);
        }
        try
        {
            await planService.SavePlanAsync(
                actorAdminId,
                planId,
                displayName,
                description,
                monthlyQuotaMinutes,
                maxVideoMinutes,
                priceAmount,
                currencyCode,
                billingPeriodDays,
                isPublic,
                string.Join(',', features ?? []),
                HttpContext.Connection.RemoteIpAddress?.ToString(),
                cancellationToken);
            SuccessMessage = "Đã cập nhật tên, mô tả, quyền lợi và thông tin thương mại của gói.";
        }
        catch (UnauthorizedAccessException)
        {
            return Challenge(WebAdminAuthenticationDefaults.Scheme);
        }
        catch (InvalidOperationException exception)
        {
            ErrorMessage = exception.Message;
        }
        catch (DbUpdateConcurrencyException)
        {
            ErrorMessage = "Gói vừa được một quản trị viên khác cập nhật. Hãy tải lại trang trước khi lưu lại.";
        }
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostSetPlanActiveAsync(
        Guid planId,
        bool isActive,
        CancellationToken cancellationToken)
    {
        if (!TryGetActorId(out var actorAdminId))
        {
            return Challenge(WebAdminAuthenticationDefaults.Scheme);
        }
        try
        {
            await planService.SetPlanActiveAsync(
                actorAdminId,
                planId,
                isActive,
                HttpContext.Connection.RemoteIpAddress?.ToString(),
                cancellationToken);
            SuccessMessage = isActive
                ? "Đã bật lại gói dịch vụ."
                : "Đã tắt gói dịch vụ. Gói không còn được cấp mới hoặc hiển thị để mua.";
        }
        catch (UnauthorizedAccessException)
        {
            return Challenge(WebAdminAuthenticationDefaults.Scheme);
        }
        catch (InvalidOperationException exception)
        {
            ErrorMessage = exception.Message;
        }
        catch (DbUpdateConcurrencyException)
        {
            ErrorMessage = "Trạng thái gói vừa thay đổi. Hãy tải lại trang trước khi thao tác lại.";
        }
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostSavePolicyAsync(
        Guid planId,
        string? providerCode,
        string? allocationMode,
        long monthlyTokenLimit,
        string? allowedModels,
        bool allowSharedFallback,
        bool isActive,
        CancellationToken cancellationToken)
    {
        if (!TryGetActorId(out var actorAdminId))
        {
            return Challenge(WebAdminAuthenticationDefaults.Scheme);
        }
        try
        {
            await planService.SavePolicyAsync(
                actorAdminId,
                planId,
                providerCode,
                allocationMode,
                monthlyTokenLimit,
                allowedModels,
                allowSharedFallback,
                isActive,
                HttpContext.Connection.RemoteIpAddress?.ToString(),
                cancellationToken);
            SuccessMessage = $"Đã cập nhật chính sách {providerCode ?? "Cloud"} cho gói.";
        }
        catch (UnauthorizedAccessException)
        {
            return Challenge(WebAdminAuthenticationDefaults.Scheme);
        }
        catch (InvalidOperationException exception)
        {
            ErrorMessage = exception.Message;
        }
        catch (DbUpdateConcurrencyException)
        {
            ErrorMessage = "Policy Cloud vừa được thay đổi. Hãy tải lại trang trước khi lưu lại.";
        }
        return RedirectToPage();
    }

    public IReadOnlyList<PlanFeatureOption> GetFeatureOptions(AdminServicePlan plan)
    {
        var options = new List<PlanFeatureOption>(KnownFeatureOptions);
        options.AddRange(plan.Features
            .Where(feature => !KnownFeatureOptions.Any(option =>
                option.Code.Equals(feature, StringComparison.OrdinalIgnoreCase)))
            .Select(feature => new PlanFeatureOption(
                feature,
                "Tính năng tùy chỉnh",
                "Mã quyền đã tồn tại trong dữ liệu. Bỏ chọn nếu gói không còn sử dụng quyền này.",
                false)));
        return options;
    }

    private async Task LoadAsync(CancellationToken cancellationToken) =>
        Plans = await planService.GetPlansAsync(cancellationToken);

    private bool TryGetActorId(out Guid actorId) =>
        Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out actorId);
}

public sealed record PlanFeatureOption(
    string Code,
    string DisplayName,
    string Description,
    bool IsKnown = true);
