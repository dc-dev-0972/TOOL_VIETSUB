using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Options;
using TOOL_VIETSUB.Auth;
using TOOL_VIETSUB.Cloud;

namespace TOOL_VIETSUB.Pages.Admin;

[Authorize(AuthenticationSchemes = WebAdminAuthenticationDefaults.Scheme, Roles = "ADMIN")]
public sealed class CloudGuideModel(IOptions<CloudAccessOptions> cloudOptions) : PageModel
{
    public int ReservationLifetimeMinutes { get; } = cloudOptions.Value.ReservationLifetimeMinutes;
}
