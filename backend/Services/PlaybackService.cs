using System.Text.Json;
using Backend.Contracts;
using Backend.Infrastructure;
using Microsoft.Extensions.Caching.Distributed;
using StackExchange.Redis;

namespace Backend.Services;

public sealed class PlaybackService(
    IDistributedCache cache,
    IConnectionMultiplexer redis) : IPlaybackService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private static readonly IReadOnlyDictionary<string, PlaybackResponse> Videos =
        new Dictionary<string, PlaybackResponse>(StringComparer.OrdinalIgnoreCase)
        {
            ["bunny"] = new(
                "bunny",
                "Big Buck Bunny",
                "https://test-streams.mux.dev/x36xhzz/x36xhzz.m3u8"),
            ["bipbop"] = new(
                "bipbop",
                "Apple BipBop",
                "https://devstreaming-cdn.apple.com/videos/streaming/examples/img_bipbop_adv_example_fmp4/master.m3u8"),
            ["tears"] = new(
                "tears",
                "Tears of Steel",
                "https://demo.unified-streaming.com/k8s/features/stable/video/tears-of-steel/tears-of-steel.ism/.m3u8"),
        };

    public async Task<PlaybackLookupResult> GetPlaybackAsync(
        string videoId,
        string userId,
        string? streamId,
        CancellationToken cancellationToken)
    {
        if (!Videos.TryGetValue(videoId, out var video))
        {
            return new PlaybackLookupResult(PlaybackLookupStatus.NotFound, streamId ?? "", false, null);
        }

        var activeStreamId = string.IsNullOrEmpty(streamId)
            ? Guid.NewGuid().ToString("N")
            : streamId;

        // One atomic Redis script owns pruning, counting, and renewal so concurrent API
        // instances cannot exceed the two-stream limit for the same user.
        var acquired = (long)await redis.GetDatabase().ScriptEvaluateAsync(
            RedisScripts.Lease,
            [RedisKeys.Streams(userId)],
            [activeStreamId, 1]);

        if (acquired == 0)
        {
            return new PlaybackLookupResult(
                PlaybackLookupStatus.StreamLimitReached,
                activeStreamId,
                false,
                null);
        }

        var cached = await cache.GetStringAsync(RedisKeys.Playback(video.VideoId), cancellationToken);
        if (cached is not null)
        {
            var cachedPlayback = JsonSerializer.Deserialize<PlaybackResponse>(cached, JsonOptions)
                ?? throw new InvalidOperationException("The cached playback record is invalid.");

            return new PlaybackLookupResult(
                PlaybackLookupStatus.Success,
                activeStreamId,
                true,
                cachedPlayback);
        }

        var serialized = JsonSerializer.Serialize(video, JsonOptions);
        await cache.SetStringAsync(
            RedisKeys.Playback(video.VideoId),
            serialized,
            new DistributedCacheEntryOptions
            {
                // A small random TTL prevents many popular keys from expiring together.
                AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(60 + Random.Shared.Next(16)),
            },
            cancellationToken);

        return new PlaybackLookupResult(
            PlaybackLookupStatus.Success,
            activeStreamId,
            false,
            video);
    }

    public Task ReleaseAsync(
        string userId,
        string streamId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return redis.GetDatabase().SortedSetRemoveAsync(RedisKeys.Streams(userId), streamId);
    }
}
