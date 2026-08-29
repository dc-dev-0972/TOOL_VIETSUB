using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using TOOL_VIETSUB.Contracts;
using TOOL_VIETSUB.Updates;

namespace TOOL_VIETSUB.Controllers;

[ApiController]
[AllowAnonymous]
[EnableRateLimiting("updates")]
[Route("api/v1/app-updates")]
public sealed class AppUpdatesController(ReleaseManifestStore releaseStore) : ControllerBase
{
    [HttpGet("latest")]
    [ProducesResponseType(typeof(ApiEnvelope<AppUpdateManifestResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiEnvelope<object>), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Latest(
        [FromQuery] string channel = "stable",
        [FromQuery] string platform = "win-x64",
        CancellationToken cancellationToken = default)
    {
        AppUpdateReleaseManifest? release;
        try
        {
            release = await releaseStore.GetLatestAsync(channel, platform, cancellationToken);
        }
        catch (ArgumentException)
        {
            return BadRequest(ApiEnvelope<object>.Fail(
                "UPDATE_QUERY_INVALID",
                "Kênh hoặc nền tảng cập nhật không hợp lệ.",
                HttpContext.TraceIdentifier));
        }

        if (release is null)
        {
            return NotFound(ApiEnvelope<object>.Fail(
                "UPDATE_NOT_PUBLISHED",
                "Chưa có bản cập nhật được phát hành cho kênh này.",
                HttpContext.TraceIdentifier));
        }

        var installerUrl = Url.ActionLink(
            nameof(Package),
            values: new { channel = release.Channel, platform = release.Platform });
        if (string.IsNullOrWhiteSpace(installerUrl))
        {
            throw new InvalidOperationException("Could not generate the installer URL.");
        }

        var response = new AppUpdateManifestResponse(
            release.SchemaVersion,
            release.AppId,
            release.Channel,
            release.Platform,
            release.Version,
            release.MinimumVersion,
            release.Mandatory,
            release.PublishedAtUtc,
            release.InstallerFileName,
            installerUrl,
            release.InstallerSizeBytes,
            release.InstallerSha256,
            release.SignerThumbprint,
            release.ReleaseNotes,
            release.ManifestSignature);
        return Ok(ApiEnvelope<AppUpdateManifestResponse>.Ok(response, HttpContext.TraceIdentifier));
    }

    [HttpGet("packages/{channel}/{platform}", Name = nameof(Package))]
    public async Task<IActionResult> Package(
        string channel,
        string platform,
        CancellationToken cancellationToken)
    {
        AppUpdateReleaseManifest? release;
        try
        {
            release = await releaseStore.GetLatestAsync(channel, platform, cancellationToken);
        }
        catch (ArgumentException)
        {
            return NotFound();
        }

        if (release is null)
        {
            return NotFound();
        }

        return PhysicalFile(
            releaseStore.ResolveInstallerPath(release),
            "application/vnd.microsoft.portable-executable",
            release.InstallerFileName,
            enableRangeProcessing: true);
    }
}
