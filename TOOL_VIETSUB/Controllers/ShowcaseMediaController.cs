using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;
using TOOL_VIETSUB.Auth;
using TOOL_VIETSUB.Showcase;

namespace TOOL_VIETSUB.Controllers;

[ApiController]
public sealed class ShowcaseMediaController(ShowcaseService showcaseService) : ControllerBase
{
    [HttpGet("media/showcase/{videoId:guid}/video")]
    [AllowAnonymous]
    public async Task<IActionResult> PublicVideo(Guid videoId, CancellationToken cancellationToken) =>
        CreateFileResult(
            await showcaseService.GetPublicMediaAsync(videoId, poster: false, cancellationToken),
            publicCache: true);

    [HttpGet("media/showcase/{videoId:guid}/poster")]
    [AllowAnonymous]
    public async Task<IActionResult> PublicPoster(Guid videoId, CancellationToken cancellationToken) =>
        CreateFileResult(
            await showcaseService.GetPublicMediaAsync(videoId, poster: true, cancellationToken),
            publicCache: true);

    [HttpGet("Admin/ShowcaseMedia/{videoId:guid}/video")]
    [Authorize(AuthenticationSchemes = WebAdminAuthenticationDefaults.Scheme, Roles = "ADMIN")]
    public async Task<IActionResult> AdminVideo(Guid videoId, CancellationToken cancellationToken) =>
        CreateFileResult(
            await showcaseService.GetAdminMediaAsync(videoId, poster: false, cancellationToken),
            publicCache: false);

    [HttpGet("Admin/ShowcaseMedia/{videoId:guid}/poster")]
    [Authorize(AuthenticationSchemes = WebAdminAuthenticationDefaults.Scheme, Roles = "ADMIN")]
    public async Task<IActionResult> AdminPoster(Guid videoId, CancellationToken cancellationToken) =>
        CreateFileResult(
            await showcaseService.GetAdminMediaAsync(videoId, poster: true, cancellationToken),
            publicCache: false);

    private IActionResult CreateFileResult(ShowcaseMediaDescriptor? media, bool publicCache)
    {
        if (media is null) return NotFound();
        Response.Headers.CacheControl = publicCache
            ? "public,max-age=86400,immutable"
            : "private,no-store";
        return new PhysicalFileResult(media.PhysicalPath, media.ContentType)
        {
            EnableRangeProcessing = true,
            EntityTag = new EntityTagHeaderValue($"\"{media.Sha256}\""),
            LastModified = new DateTimeOffset(DateTime.SpecifyKind(media.UpdatedAtUtc, DateTimeKind.Utc)),
        };
    }
}
