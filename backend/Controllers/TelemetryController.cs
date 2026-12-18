using Backend.Contracts;
using Backend.Services;
using Backend.Validation;
using Microsoft.AspNetCore.Mvc;

namespace Backend.Controllers;

[ApiController]
[Route("api/telemetry")]
public sealed class TelemetryController(ITelemetryService telemetryService) : ControllerBase
{
    /// <summary>Accepts a playback position, updates Redis, and queues durable persistence.</summary>
    [HttpPost("heartbeat")]
    [ProducesResponseType<HeartbeatAcceptedResponse>(StatusCodes.Status202Accepted)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<HeartbeatAcceptedResponse>> PostHeartbeat(
        HeartbeatRequest request,
        [FromHeader(Name = "X-User-Id")] string? headerUserId,
        [FromHeader(Name = "X-Stream-Id")] string? streamId,
        CancellationToken cancellationToken)
    {
        if (!ApiIdentifiers.IsValid(request.UserId)
            || !ApiIdentifiers.IsValid(request.VideoId)
            || !double.IsFinite(request.PositionSeconds)
            || request.PositionSeconds < 0)
        {
            return BadRequest("Invalid heartbeat.");
        }

        if (!string.IsNullOrEmpty(headerUserId) && headerUserId != request.UserId)
        {
            return BadRequest("User IDs do not match.");
        }

        if (!string.IsNullOrEmpty(streamId) && !ApiIdentifiers.IsValid(streamId))
        {
            return BadRequest("Invalid X-Stream-Id.");
        }

        var result = await telemetryService.RecordHeartbeatAsync(
            request,
            streamId,
            cancellationToken);

        if (result.Status == HeartbeatStatus.StreamLimitReached)
        {
            return StatusCode(StatusCodes.Status429TooManyRequests);
        }

        return Accepted(new HeartbeatAcceptedResponse(true, result.Pending));
    }

    /// <summary>Returns a user's fast Redis state alongside its eventual SQLite state.</summary>
    [HttpGet("progress/{userId}")]
    [ProducesResponseType<ProgressResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<ProgressResponse>> GetProgress(
        string userId,
        CancellationToken cancellationToken)
    {
        if (!ApiIdentifiers.IsValid(userId))
        {
            return BadRequest();
        }

        return Ok(await telemetryService.GetProgressAsync(userId, cancellationToken));
    }
}
