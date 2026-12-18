using System.Threading.Channels;
using Microsoft.EntityFrameworkCore;

public record Playback(string VideoId, string Title, string ManifestUrl);
public record HeartbeatRequest(string UserId, string VideoId, double PositionSeconds);
public record HeartbeatEvent(string UserId, string VideoId, double PositionSeconds, DateTimeOffset RecordedAt);

public class PlaybackProgress
{
    public string UserId { get; set; } = "";
    public string VideoId { get; set; } = "";
    public double PositionSeconds { get; set; }
    public DateTimeOffset RecordedAt { get; set; }
}

public class ProgressDb(DbContextOptions<ProgressDb> options) : DbContext(options)
{
    public DbSet<PlaybackProgress> Progress => Set<PlaybackProgress>();
    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<PlaybackProgress>().HasKey(p => new { p.UserId, p.VideoId });
}

public class BatchStatus
{
    private long pending;
    private long lastFlushTicks;
    public long Pending => Interlocked.Read(ref pending);
    public DateTimeOffset? LastFlushUtc => Interlocked.Read(ref lastFlushTicks) is var ticks && ticks != 0
        ? new DateTimeOffset(ticks, TimeSpan.Zero) : null;
    public void Enqueued() => Interlocked.Increment(ref pending);
    public void Dequeued(int count) => Interlocked.Add(ref pending, -count);
    public void Flushed() => Interlocked.Exchange(ref lastFlushTicks, DateTimeOffset.UtcNow.Ticks);
}

public class ProgressWorker(Channel<HeartbeatEvent> channel, IServiceScopeFactory scopes,
    BatchStatus status, ILogger<ProgressWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var batch = new List<HeartbeatEvent>(50);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                batch.Add(await channel.Reader.ReadAsync(stoppingToken));
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                deadline.CancelAfter(TimeSpan.FromSeconds(5));
                while (batch.Count < 50)
                {
                    try
                    {
                        if (!await channel.Reader.WaitToReadAsync(deadline.Token)) break;
                        while (batch.Count < 50 && channel.Reader.TryRead(out var heartbeat)) batch.Add(heartbeat);
                    }
                    catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested) { break; }
                }

                while (true)
                {
                    try
                    {
                        using var scope = scopes.CreateScope();
                        var db = scope.ServiceProvider.GetRequiredService<ProgressDb>();
                        foreach (var item in batch.GroupBy(e => (e.UserId, e.VideoId)).Select(g => g.MaxBy(e => e.RecordedAt)!))
                        {
                            var progress = await db.Progress.FindAsync(new object[] { item.UserId, item.VideoId }, stoppingToken);
                            if (progress is null)
                            {
                                progress = new PlaybackProgress { UserId = item.UserId, VideoId = item.VideoId };
                                db.Progress.Add(progress);
                            }
                            if (item.RecordedAt >= progress.RecordedAt)
                            {
                                progress.PositionSeconds = item.PositionSeconds;
                                progress.RecordedAt = item.RecordedAt;
                            }
                        }
                        await db.SaveChangesAsync(stoppingToken);
                        status.Dequeued(batch.Count);
                        status.Flushed();
                        batch.Clear();
                        break;
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        logger.LogError(ex, "Failed to flush playback progress; retrying.");
                        await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
                    }
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
        }
    }
}
