namespace Backend.Infrastructure;

public static class RedisKeys
{
    public static string Streams(string userId) => $"streams:{userId}";

    public static string Progress(string userId) => $"progress:{userId}";

    public static string ProgressTimes(string userId) => $"progress-times:{userId}";

    public static string Playback(string videoId) => $"playback:{videoId}";
}
