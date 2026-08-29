using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using TOOL_VIETSUB.Auth;
using TOOL_VIETSUB.Finance;

namespace TOOL_VIETSUB.Pages.Admin;

[Authorize(AuthenticationSchemes = WebAdminAuthenticationDefaults.Scheme, Roles = "ADMIN")]
public sealed class RevenueModel(AdminFinanceService financeService) : PageModel
{
    [BindProperty(SupportsGet = true)]
    public DateOnly? From { get; set; }

    [BindProperty(SupportsGet = true)]
    public DateOnly? To { get; set; }

    [BindProperty(SupportsGet = true)]
    public Guid? PlanId { get; set; }

    public AdminFinanceReport Report { get; private set; } = null!;

    [TempData]
    public string? SuccessMessage { get; set; }

    [TempData]
    public string? ErrorMessage { get; set; }

    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        SetDefaultDates();
        try
        {
            Report = await financeService.GetReportAsync(From!.Value, To!.Value, PlanId, cancellationToken);
        }
        catch (InvalidOperationException exception)
        {
            ErrorMessage = exception.Message;
            SetDefaultDates(force: true);
            Report = await financeService.GetReportAsync(From!.Value, To!.Value, null, cancellationToken);
            PlanId = null;
        }
    }

    public async Task<IActionResult> OnPostCreateRateAsync(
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
        DateTime effectiveFromLocal,
        CancellationToken cancellationToken)
    {
        if (!TryGetActorId(out var actorAdminId))
        {
            return Challenge(WebAdminAuthenticationDefaults.Scheme);
        }
        try
        {
            await financeService.CreateCostRateAsync(
                actorAdminId,
                rateTypeCode,
                displayName,
                providerCode,
                modelId,
                operationCode,
                unitCode,
                inputCostPerMillion,
                outputCostPerMillion,
                cachedInputCostPerMillion,
                requestUnitCost,
                flatUnitCost,
                currencyCode,
                exchangeRateToVnd,
                FinancialReportingClock.LocalDateTimeToUtc(effectiveFromLocal),
                HttpContext.Connection.RemoteIpAddress?.ToString(),
                cancellationToken);
            SuccessMessage = "Đã tạo bảng giá mới. Usage phát sinh từ thời điểm hiệu lực sẽ giữ snapshot chi phí này.";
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
            ErrorMessage = "Không thể lưu bảng giá do dữ liệu vừa thay đổi hoặc khoảng hiệu lực bị trùng.";
        }
        return RedirectWithFilters();
    }

    public async Task<IActionResult> OnPostDeactivateRateAsync(
        Guid costRateId,
        CancellationToken cancellationToken)
    {
        if (!TryGetActorId(out var actorAdminId))
        {
            return Challenge(WebAdminAuthenticationDefaults.Scheme);
        }
        try
        {
            await financeService.DeactivateCostRateAsync(
                actorAdminId,
                costRateId,
                HttpContext.Connection.RemoteIpAddress?.ToString(),
                cancellationToken);
            SuccessMessage = "Đã dừng bảng giá. Snapshot chi phí cũ được giữ nguyên.";
        }
        catch (UnauthorizedAccessException)
        {
            return Challenge(WebAdminAuthenticationDefaults.Scheme);
        }
        catch (InvalidOperationException exception)
        {
            ErrorMessage = exception.Message;
        }
        return RedirectWithFilters();
    }

    public async Task<IActionResult> OnPostCreateAdjustmentAsync(
        string? adjustmentTypeCode,
        string? orderNumber,
        string? description,
        decimal amount,
        string? currencyCode,
        decimal exchangeRateToVnd,
        DateTime occurredAtLocal,
        CancellationToken cancellationToken)
    {
        if (!TryGetActorId(out var actorAdminId))
        {
            return Challenge(WebAdminAuthenticationDefaults.Scheme);
        }
        try
        {
            await financeService.CreateAdjustmentAsync(
                actorAdminId,
                adjustmentTypeCode,
                orderNumber,
                description,
                amount,
                currencyCode,
                exchangeRateToVnd,
                FinancialReportingClock.LocalDateTimeToUtc(occurredAtLocal),
                HttpContext.Connection.RemoteIpAddress?.ToString(),
                cancellationToken);
            SuccessMessage = "Đã ghi khoản điều chỉnh vào báo cáo tài chính.";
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
            ErrorMessage = "Không thể ghi khoản điều chỉnh do dữ liệu liên quan vừa thay đổi.";
        }
        return RedirectWithFilters();
    }

    public async Task<IActionResult> OnPostVoidAdjustmentAsync(
        Guid adjustmentId,
        CancellationToken cancellationToken)
    {
        if (!TryGetActorId(out var actorAdminId))
        {
            return Challenge(WebAdminAuthenticationDefaults.Scheme);
        }
        try
        {
            await financeService.VoidAdjustmentAsync(
                actorAdminId,
                adjustmentId,
                HttpContext.Connection.RemoteIpAddress?.ToString(),
                cancellationToken);
            SuccessMessage = "Đã vô hiệu khoản điều chỉnh. Bản ghi vẫn được giữ để audit.";
        }
        catch (UnauthorizedAccessException)
        {
            return Challenge(WebAdminAuthenticationDefaults.Scheme);
        }
        catch (InvalidOperationException exception)
        {
            ErrorMessage = exception.Message;
        }
        return RedirectWithFilters();
    }

    public async Task<IActionResult> OnPostBackfillAsync(CancellationToken cancellationToken)
    {
        if (!TryGetActorId(out var actorAdminId))
        {
            return Challenge(WebAdminAuthenticationDefaults.Scheme);
        }
        SetDefaultDates();
        try
        {
            var result = await financeService.BackfillAsync(
                actorAdminId,
                From!.Value,
                To!.Value,
                HttpContext.Connection.RemoteIpAddress?.ToString(),
                cancellationToken);
            SuccessMessage = $"Đã định giá {result.PricedCloudRows:N0} Cloud usage và {result.PricedUsageRows:N0} usage theo phút."
                + (result.MoreRowsMayRemain ? " Vẫn có thể còn dữ liệu; hãy chạy lại để xử lý tiếp." : string.Empty)
                + (result.RemainingUnpricedCloudRows + result.RemainingUnpricedUsageRows > 0
                    ? " Một số bản ghi vẫn thiếu bảng giá phù hợp."
                    : string.Empty);
        }
        catch (UnauthorizedAccessException)
        {
            return Challenge(WebAdminAuthenticationDefaults.Scheme);
        }
        catch (InvalidOperationException exception)
        {
            ErrorMessage = exception.Message;
        }
        return RedirectWithFilters();
    }

    public string LocalInputValue(DateTime utc) =>
        FinancialReportingClock.ToLocalDateTime(utc).ToString("yyyy-MM-ddTHH:mm");

    private IActionResult RedirectWithFilters()
    {
        SetDefaultDates();
        return RedirectToPage(new { From, To, PlanId });
    }

    private void SetDefaultDates(bool force = false)
    {
        if (!force && From.HasValue && To.HasValue)
        {
            return;
        }
        var today = FinancialReportingClock.ToLocalDate(DateTime.UtcNow);
        From = new DateOnly(today.Year, today.Month, 1);
        To = today;
    }

    private bool TryGetActorId(out Guid actorId) =>
        Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out actorId);
}
