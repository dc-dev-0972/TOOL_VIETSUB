using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using TOOL_VIETSUB.Auth;
using TOOL_VIETSUB.Cloud.Translation;

namespace TOOL_VIETSUB.Pages.Admin;

[Authorize(AuthenticationSchemes = WebAdminAuthenticationDefaults.Scheme, Roles = "ADMIN")]
public sealed class CloudTranslationsModel(AdminCloudTranslationService service) : PageModel
{
    [BindProperty(SupportsGet = true)]
    public string? Status { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? Provider { get; set; }

    [BindProperty(SupportsGet = true)]
    public int PageNumber { get; set; } = 1;

    public AdminCloudTranslationReport Report { get; private set; } = null!;

    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        Report = await service.GetReportAsync(
            Status,
            Provider,
            PageNumber,
            30,
            cancellationToken);
        PageNumber = Report.Page;
    }
}
