namespace Backend.Infrastructure;

public static class RedisScripts
{
    /// <summary>
    /// Removes expired leases, enforces two active streams per user, and renews the requested
    /// stream in one Redis operation. The allowCreate argument is 1 for playback startup and 0
    /// for heartbeat renewal, preventing a heartbeat from creating an unstarted stream.
    /// </summary>
    public const string Lease = """
        local now = redis.call('TIME')
        local ms = now[1] * 1000 + math.floor(now[2] / 1000)
        redis.call('ZREMRANGEBYSCORE', KEYS[1], '-inf', ms)
        local existing = redis.call('ZSCORE', KEYS[1], ARGV[1])
        if not existing and (ARGV[2] == '0' or redis.call('ZCARD', KEYS[1]) >= 2) then return 0 end
        redis.call('ZADD', KEYS[1], ms + 30000, ARGV[1])
        redis.call('PEXPIRE', KEYS[1], 30000)
        return 1
        """;

    /// <summary>
    /// Replaces the fast progress value only when the incoming server timestamp is newer.
    /// This prevents delayed heartbeats from moving playback position backwards.
    /// </summary>
    public const string Progress = """
        local previous = redis.call('HGET', KEYS[2], ARGV[1])
        if not previous or ARGV[2] >= previous then
            redis.call('HSET', KEYS[1], ARGV[1], ARGV[3])
            redis.call('HSET', KEYS[2], ARGV[1], ARGV[2])
        end
        return 1
        """;
}
