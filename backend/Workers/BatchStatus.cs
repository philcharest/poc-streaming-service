namespace Backend.Workers;

public sealed class BatchStatus
{
    private long pending;
    private long lastFlushTicks;

    public long Pending => Interlocked.Read(ref pending);

    public DateTimeOffset? LastFlushUtc =>
        Interlocked.Read(ref lastFlushTicks) is var ticks && ticks != 0
            ? new DateTimeOffset(ticks, TimeSpan.Zero)
            : null;

    public void Enqueued() => Interlocked.Increment(ref pending);

    public void Dequeued(int count) => Interlocked.Add(ref pending, -count);

    public void Flushed() =>
        Interlocked.Exchange(ref lastFlushTicks, DateTimeOffset.UtcNow.Ticks);
}
