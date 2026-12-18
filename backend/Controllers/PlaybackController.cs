using Backend.Contracts;
using Backend.Services;
using Backend.Validation;
using Microsoft.AspNetCore.Mvc;

namespace Backend.Controllers;

[ApiController]
[Route("api/playback")]
public sealed class PlaybackController(IPlaybackService playbackService) : ControllerBase
{
    /// <summary>Starts or reuses a playback session and returns its HLS metadata.</summary>
    [HttpGet("{videoId}")]
    [ProducesResponseType<PlaybackResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<PlaybackResponse>> GetPlayback(
        string videoId,
        [FromHeader(Name = "X-User-Id")] string? userId,
        [FromHeader(Name = "X-Stream-Id")] string? streamId,
        CancellationToken cancellationToken)
    {
        if (!ApiIdentifiers.IsValid(userId))
        {
            return BadRequest("A valid X-User-Id is required.");
        }

        if (!string.IsNullOrEmpty(streamId) && !ApiIdentifiers.IsValid(streamId))
        {
            return BadRequest("Invalid X-Stream-Id.");
        }

        var result = await playbackService.GetPlaybackAsync(
            videoId,
            userId,
            streamId,
            cancellationToken);

        return result.Status switch
        {
            PlaybackLookupStatus.NotFound => NotFound(),
            PlaybackLookupStatus.StreamLimitReached =>
                StatusCode(StatusCodes.Status429TooManyRequests),
            _ => Playback(result),
        };
    }

    /// <summary>Releases the active Redis lease owned by a browser tab.</summary>
    [HttpDelete("session")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> DeleteSession(
        [FromHeader(Name = "X-User-Id")] string? userId,
        [FromHeader(Name = "X-Stream-Id")] string? streamId,
        CancellationToken cancellationToken)
    {
        if (!ApiIdentifiers.IsValid(userId) || !ApiIdentifiers.IsValid(streamId))
        {
            return BadRequest();
        }

        await playbackService.ReleaseAsync(userId, streamId, cancellationToken);
        return NoContent();
    }

    private ActionResult<PlaybackResponse> Playback(PlaybackLookupResult result)
    {
        Response.Headers["X-Stream-Id"] = result.StreamId;
        Response.Headers["X-Cache"] = result.CacheHit ? "HIT" : "MISS";
        return Ok(result.Playback);
    }
}
