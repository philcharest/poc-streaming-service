namespace Backend.Contracts;

/// <summary>Describes a video preset and the HLS manifest used to play it.</summary>
public sealed record PlaybackResponse(string VideoId, string Title, string ManifestUrl);

/// <summary>Contains the playback position reported by the browser.</summary>
public sealed record HeartbeatRequest(string UserId, string VideoId, double PositionSeconds);

/// <summary>Represents a heartbeat after the API has assigned its server timestamp.</summary>
public sealed record HeartbeatEvent(
    string UserId,
    string VideoId,
    double PositionSeconds,
    DateTimeOffset RecordedAt);

/// <summary>Reports that a heartbeat was accepted into the asynchronous persistence queue.</summary>
public sealed record HeartbeatAcceptedResponse(bool Queued, long Pending);

/// <summary>Represents one persisted playback position without exposing the EF Core entity.</summary>
public sealed record PlaybackProgressResponse(
    string UserId,
    string VideoId,
    double PositionSeconds,
    DateTimeOffset RecordedAt);

/// <summary>Describes the in-memory batch queue and its last successful database flush.</summary>
public sealed record QueueStatusResponse(long Pending, DateTimeOffset? LastFlushUtc);

/// <summary>Returns the fast Redis state, durable database state, and queue status for a user.</summary>
public sealed record ProgressResponse(
    IReadOnlyList<HeartbeatEvent> Redis,
    IReadOnlyList<PlaybackProgressResponse> Database,
    QueueStatusResponse Queue);

/// <summary>Reports the health of the API's Redis and SQLite dependencies.</summary>
public sealed record HealthResponse(string Status);
