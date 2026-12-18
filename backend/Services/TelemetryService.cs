using System.Text.Json;
using System.Threading.Channels;
using Backend.Contracts;
using Backend.Data;
using Backend.Infrastructure;
using Backend.Workers;
using Microsoft.EntityFrameworkCore;
using StackExchange.Redis;

namespace Backend.Services;

public sealed class TelemetryService(
    IConnectionMultiplexer redis,
    Channel<HeartbeatEvent> channel,
    ProgressDb database,
    BatchStatus status) : ITelemetryService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<HeartbeatResult> RecordHeartbeatAsync(
        HeartbeatRequest request,
        string? streamId,
        CancellationToken cancellationToken)
    {
        var databaseClient = redis.GetDatabase();

        if (!string.IsNullOrEmpty(streamId))
        {
            // Heartbeats renew an existing lease but cannot create a new one. This keeps a
            // paused or expired tab from silently re-entering the active-stream set.
            var renewed = (long)await databaseClient.ScriptEvaluateAsync(
                RedisScripts.Lease,
                [RedisKeys.Streams(request.UserId)],
                [streamId, 0]);

            if (renewed == 0)
            {
                return new HeartbeatResult(HeartbeatStatus.StreamLimitReached, status.Pending);
            }
        }

        var heartbeat = new HeartbeatEvent(
            request.UserId,
            request.VideoId,
            request.PositionSeconds,
            DateTimeOffset.UtcNow);

        // The fast Redis view is updated before queuing durable persistence. This is the point
        // where the progress endpoint starts seeing the new value, even if SQLite lags behind.
        await databaseClient.ScriptEvaluateAsync(
            RedisScripts.Progress,
            [RedisKeys.Progress(request.UserId), RedisKeys.ProgressTimes(request.UserId)],
            [
                request.VideoId,
                heartbeat.RecordedAt.UtcTicks.ToString("D19"),
                JsonSerializer.Serialize(heartbeat, JsonOptions),
            ]);

        status.Enqueued();
        try
        {
            await channel.Writer.WriteAsync(heartbeat, cancellationToken);
        }
        catch
        {
            status.Dequeued(1);
            throw;
        }

        return new HeartbeatResult(HeartbeatStatus.Accepted, status.Pending);
    }

    public async Task<ProgressResponse> GetProgressAsync(
        string userId,
        CancellationToken cancellationToken)
    {
        var entries = await redis.GetDatabase()
            .HashGetAllAsync(RedisKeys.Progress(userId));
        var fastProgress = entries
            .Select(entry =>
                JsonSerializer.Deserialize<HeartbeatEvent>((string)entry.Value!, JsonOptions)
                ?? throw new InvalidOperationException("A cached heartbeat record is invalid."))
            .ToArray();

        var persistedProgress = await database.Progress
            .AsNoTracking()
            .Where(progress => progress.UserId == userId)
            .Select(progress => new PlaybackProgressResponse(
                progress.UserId,
                progress.VideoId,
                progress.PositionSeconds,
                progress.RecordedAt))
            .ToListAsync(cancellationToken);

        return new ProgressResponse(
            fastProgress,
            persistedProgress,
            new QueueStatusResponse(status.Pending, status.LastFlushUtc));
    }
}
