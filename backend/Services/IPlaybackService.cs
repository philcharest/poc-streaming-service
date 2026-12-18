using Backend.Contracts;

namespace Backend.Services;

public enum PlaybackLookupStatus
{
    Success,
    NotFound,
    StreamLimitReached,
}

public sealed record PlaybackLookupResult(
    PlaybackLookupStatus Status,
    string StreamId,
    bool CacheHit,
    PlaybackResponse? Playback);

public interface IPlaybackService
{
    Task<PlaybackLookupResult> GetPlaybackAsync(
        string videoId,
        string userId,
        string? streamId,
        CancellationToken cancellationToken);

    Task ReleaseAsync(
        string userId,
        string streamId,
        CancellationToken cancellationToken);
}
