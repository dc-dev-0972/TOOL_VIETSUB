using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using TOOL_VIETSUB.Auth;
using TOOL_VIETSUB.Cloud.Translation;
using TOOL_VIETSUB.Contracts;

namespace TOOL_VIETSUB.Controllers;

[ApiController]
[Authorize]
[Route("api/v1/cloud/translations")]
public sealed class CloudTranslationsController(CloudTranslationJobService jobs) : ControllerBase
{
    [HttpPost]
    [EnableRateLimiting("cloud-translation-create")]
    public async Task<ActionResult<ApiEnvelope<CloudTranslationJobResponse>>> Create(
        [FromBody] CloudTranslationCreateRequest request,
        CancellationToken cancellationToken)
    {
        SetNoStore();
        if (!User.TryGetUserId(out var userId))
        {
            return Unauthorized(ApiEnvelope<CloudTranslationJobResponse>.Fail(
                "AUTH_TOKEN_INVALID", "Phiên đăng nhập không hợp lệ.", HttpContext.TraceIdentifier));
        }

        var result = await jobs.CreateAsync(userId, request, cancellationToken);
        if (!result.Succeeded)
        {
            return BadRequest(ApiEnvelope<CloudTranslationJobResponse>.Fail(
                result.ErrorCode!, result.ErrorMessage!, HttpContext.TraceIdentifier));
        }

        return result.Value!.Duplicate
            ? Ok(ApiEnvelope<CloudTranslationJobResponse>.Ok(result.Value, HttpContext.TraceIdentifier))
            : AcceptedAtAction(
                nameof(Get),
                new { translationJobId = result.Value.TranslationJobId },
                ApiEnvelope<CloudTranslationJobResponse>.Ok(result.Value, HttpContext.TraceIdentifier));
    }

    [HttpGet("{translationJobId:guid}")]
    public async Task<ActionResult<ApiEnvelope<CloudTranslationJobResponse>>> Get(
        Guid translationJobId,
        CancellationToken cancellationToken)
    {
        SetNoStore();
        if (!User.TryGetUserId(out var userId))
        {
            return Unauthorized(ApiEnvelope<CloudTranslationJobResponse>.Fail(
                "AUTH_TOKEN_INVALID", "Phiên đăng nhập không hợp lệ.", HttpContext.TraceIdentifier));
        }

        var result = await jobs.GetAsync(userId, translationJobId, cancellationToken);
        return result.Succeeded
            ? Ok(ApiEnvelope<CloudTranslationJobResponse>.Ok(result.Value!, HttpContext.TraceIdentifier))
            : NotFound(ApiEnvelope<CloudTranslationJobResponse>.Fail(
                result.ErrorCode!, result.ErrorMessage!, HttpContext.TraceIdentifier));
    }

    [HttpGet("by-request/{requestId:guid}")]
    public async Task<ActionResult<ApiEnvelope<CloudTranslationJobResponse>>> GetByRequest(
        Guid requestId,
        CancellationToken cancellationToken)
    {
        SetNoStore();
        if (!User.TryGetUserId(out var userId))
        {
            return Unauthorized(ApiEnvelope<CloudTranslationJobResponse>.Fail(
                "AUTH_TOKEN_INVALID", "Phiên đăng nhập không hợp lệ.", HttpContext.TraceIdentifier));
        }

        var result = await jobs.GetByRequestAsync(userId, requestId, cancellationToken);
        return result.Succeeded
            ? Ok(ApiEnvelope<CloudTranslationJobResponse>.Ok(result.Value!, HttpContext.TraceIdentifier))
            : NotFound(ApiEnvelope<CloudTranslationJobResponse>.Fail(
                result.ErrorCode!, result.ErrorMessage!, HttpContext.TraceIdentifier));
    }

    [HttpPost("{translationJobId:guid}/cancel")]
    public async Task<ActionResult<ApiEnvelope<CloudTranslationJobResponse>>> Cancel(
        Guid translationJobId,
        CancellationToken cancellationToken)
    {
        SetNoStore();
        if (!User.TryGetUserId(out var userId))
        {
            return Unauthorized(ApiEnvelope<CloudTranslationJobResponse>.Fail(
                "AUTH_TOKEN_INVALID", "Phiên đăng nhập không hợp lệ.", HttpContext.TraceIdentifier));
        }

        var result = await jobs.CancelAsync(userId, translationJobId, cancellationToken);
        return result.Succeeded
            ? Ok(ApiEnvelope<CloudTranslationJobResponse>.Ok(result.Value!, HttpContext.TraceIdentifier))
            : BadRequest(ApiEnvelope<CloudTranslationJobResponse>.Fail(
                result.ErrorCode!, result.ErrorMessage!, HttpContext.TraceIdentifier));
    }

    private void SetNoStore()
    {
        Response.Headers.CacheControl = "no-store, no-cache, max-age=0";
        Response.Headers.Pragma = "no-cache";
    }
}
