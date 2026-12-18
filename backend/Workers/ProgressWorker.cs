using System.Threading.Channels;
using Backend.Contracts;
using Backend.Data;
using Microsoft.EntityFrameworkCore;

namespace Backend.Workers;

public sealed class ProgressWorker(
    Channel<HeartbeatEvent> channel,
    IServiceScopeFactory scopes,
    BatchStatus status,
    ILogger<ProgressWorker> logger) : BackgroundService
{
    private const int MaximumBatchSize = 50;
    private static readonly TimeSpan BatchWindow = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var batch = await ReadBatchAsync(stoppingToken);
                await PersistWithRetryAsync(batch, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }

    private async Task<List<HeartbeatEvent>> ReadBatchAsync(CancellationToken stoppingToken)
    {
        var batch = new List<HeartbeatEvent>(MaximumBatchSize)
        {
            await channel.Reader.ReadAsync(stoppingToken),
        };

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        deadline.CancelAfter(BatchWindow);

        while (batch.Count < MaximumBatchSize)
        {
            try
            {
                if (!await channel.Reader.WaitToReadAsync(deadline.Token))
                {
                    break;
                }

                while (batch.Count < MaximumBatchSize &&
                       channel.Reader.TryRead(out var heartbeat))
                {
                    batch.Add(heartbeat);
                }
            }
            catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }

        return batch;
    }

    private async Task PersistWithRetryAsync(
        List<HeartbeatEvent> batch,
        CancellationToken stoppingToken)
    {
        while (true)
        {
            try
            {
                await PersistBatchAsync(batch, stoppingToken);
                status.Dequeued(batch.Count);
                status.Flushed();
                return;
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                logger.LogError(
                    exception,
                    "Failed to flush {HeartbeatCount} playback progress events; retrying.",
                    batch.Count);
                await Task.Delay(RetryDelay, stoppingToken);
            }
        }
    }

    private async Task PersistBatchAsync(
        IReadOnlyCollection<HeartbeatEvent> batch,
        CancellationToken stoppingToken)
    {
        using var scope = scopes.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<ProgressDb>();

        // Many heartbeats can target the same user/video inside one batch. SQLite only needs
        // the newest event, so collapse each group before loading and updating its row.
        var latestEvents = batch
            .GroupBy(heartbeat => (heartbeat.UserId, heartbeat.VideoId))
            .Select(group => group.MaxBy(heartbeat => heartbeat.RecordedAt)!);

        foreach (var heartbeat in latestEvents)
        {
            var progress = await database.Progress.FindAsync(
                [heartbeat.UserId, heartbeat.VideoId],
                stoppingToken);

            if (progress is null)
            {
                progress = new PlaybackProgress
                {
                    UserId = heartbeat.UserId,
                    VideoId = heartbeat.VideoId,
                };
                database.Progress.Add(progress);
            }

            // A prior flush can still be newer during retries or cross-worker races.
            if (heartbeat.RecordedAt >= progress.RecordedAt)
            {
                progress.PositionSeconds = heartbeat.PositionSeconds;
                progress.RecordedAt = heartbeat.RecordedAt;
            }
        }

        await database.SaveChangesAsync(stoppingToken);
    }
}
