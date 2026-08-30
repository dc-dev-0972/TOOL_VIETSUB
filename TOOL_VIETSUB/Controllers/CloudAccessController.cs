using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TOOL_VIETSUB.Auth;
using TOOL_VIETSUB.Cloud;
using TOOL_VIETSUB.Contracts;

namespace TOOL_VIETSUB.Controllers;

[ApiController]
[Authorize]
[Route("api/v1/cloud")]
public sealed class CloudAccessController(CloudAccessService cloudAccess) : ControllerBase
{
    [HttpPost("authorize")]
    public ActionResult<ApiEnvelope<object>> Authorize()
    {
        Response.Headers.CacheControl = "no-store, no-cache, max-age=0";
        Response.Headers.Pragma = "no-cache";
        return StatusCode(
            StatusCodes.Status410Gone,
            ApiEnvelope<object>.Fail(
                "CLOUD_DIRECT_ACCESS_REMOVED",
                "Phiên bản này yêu cầu dịch Cloud thông qua Server Proxy.",
                HttpContext.TraceIdentifier));
    }

    [HttpPost("reservations/{reservationId:guid}/commit")]
    public async Task<ActionResult<ApiEnvelope<CloudReservationResponse>>> Commit(
        Guid reservationId,
        [FromBody] CommitCloudUsageRequest request,
        CancellationToken cancellationToken)
    {
        if (!User.TryGetUserId(out var userId))
        {
            return Unauthorized(ApiEnvelope<CloudReservationResponse>.Fail(
                "AUTH_TOKEN_INVALID", "Phiên đăng nhập không hợp lệ.", HttpContext.TraceIdentifier));
        }

        var result = await cloudAccess.CommitAsync(userId, reservationId, request, cancellationToken);
        return result.Succeeded
            ? Ok(ApiEnvelope<CloudReservationResponse>.Ok(result.Value!, HttpContext.TraceIdentifier))
            : BadRequest(ApiEnvelope<CloudReservationResponse>.Fail(
                result.ErrorCode!, result.ErrorMessage!, HttpContext.TraceIdentifier));
    }

    [HttpPost("reservations/{reservationId:guid}/release")]
    public async Task<ActionResult<ApiEnvelope<CloudReservationResponse>>> Release(
        Guid reservationId,
        CancellationToken cancellationToken)
    {
        if (!User.TryGetUserId(out var userId))
        {
            return Unauthorized(ApiEnvelope<CloudReservationResponse>.Fail(
                "AUTH_TOKEN_INVALID", "Phiên đăng nhập không hợp lệ.", HttpContext.TraceIdentifier));
        }

        var result = await cloudAccess.ReleaseAsync(userId, reservationId, cancellationToken);
        return result.Succeeded
            ? Ok(ApiEnvelope<CloudReservationResponse>.Ok(result.Value!, HttpContext.TraceIdentifier))
            : BadRequest(ApiEnvelope<CloudReservationResponse>.Fail(
                result.ErrorCode!, result.ErrorMessage!, HttpContext.TraceIdentifier));
    }

    [HttpGet("reservations/{reservationId:guid}")]
    public async Task<ActionResult<ApiEnvelope<CloudReservationResponse>>> GetStatus(
        Guid reservationId,
        CancellationToken cancellationToken)
    {
        if (!User.TryGetUserId(out var userId))
        {
            return Unauthorized(ApiEnvelope<CloudReservationResponse>.Fail(
                "AUTH_TOKEN_INVALID", "Phiên đăng nhập không hợp lệ.", HttpContext.TraceIdentifier));
        }

        var result = await cloudAccess.GetStatusAsync(userId, reservationId, cancellationToken);
        return result.Succeeded
            ? Ok(ApiEnvelope<CloudReservationResponse>.Ok(result.Value!, HttpContext.TraceIdentifier))
            : NotFound(ApiEnvelope<CloudReservationResponse>.Fail(
                result.ErrorCode!, result.ErrorMessage!, HttpContext.TraceIdentifier));
    }

    [HttpGet("balance")]
    public async Task<ActionResult<ApiEnvelope<CloudQuotaBalanceResponse>>> GetBalance(
        [FromQuery] string unitCode = CloudUsageUnits.LlmToken,
        CancellationToken cancellationToken = default)
    {
        if (!User.TryGetUserId(out var userId))
        {
            return Unauthorized(ApiEnvelope<CloudQuotaBalanceResponse>.Fail(
                "AUTH_TOKEN_INVALID", "Phiên đăng nhập không hợp lệ.", HttpContext.TraceIdentifier));
        }

        var balance = await cloudAccess.GetBalanceAsync(userId, unitCode, cancellationToken);
        return Ok(ApiEnvelope<CloudQuotaBalanceResponse>.Ok(balance, HttpContext.TraceIdentifier));
    }
}
