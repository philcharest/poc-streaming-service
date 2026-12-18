using Backend.Contracts;

namespace Backend.Services;

public enum HeartbeatStatus
{
    Accepted,
    StreamLimitReached,
}

public sealed record HeartbeatResult(HeartbeatStatus Status, long Pending);

public interface ITelemetryService
{
    Task<HeartbeatResult> RecordHeartbeatAsync(
        HeartbeatRequest request,
        string? streamId,
        CancellationToken cancellationToken);

    Task<ProgressResponse> GetProgressAsync(
        string userId,
        CancellationToken cancellationToken);
}
