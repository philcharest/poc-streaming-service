using System.Text.Json;
using System.Threading.Channels;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Distributed;
using StackExchange.Redis;

var builder = WebApplication.CreateBuilder(args);
var redisConnection = builder.Configuration.GetConnectionString("Redis") ?? "localhost:6379";
builder.Services.AddSingleton<IConnectionMultiplexer>(_ => ConnectionMultiplexer.Connect(redisConnection));
builder.Services.AddStackExchangeRedisCache(options => options.Configuration = redisConnection);
builder.Services.AddDbContext<ProgressDb>(options =>
    options.UseSqlite(builder.Configuration.GetConnectionString("Database") ?? "Data Source=progress.db"));
builder.Services.AddCors(options => options.AddDefaultPolicy(policy => policy
    .AllowAnyOrigin().AllowAnyMethod().AllowAnyHeader().WithExposedHeaders("X-Cache", "X-Stream-Id")));
builder.Services.AddSingleton(Channel.CreateUnbounded<HeartbeatEvent>());
builder.Services.AddSingleton<BatchStatus>();
builder.Services.AddHostedService<ProgressWorker>();

var app = builder.Build();
using (var scope = app.Services.CreateScope())
    await scope.ServiceProvider.GetRequiredService<ProgressDb>().Database.EnsureCreatedAsync();
app.UseCors();

// Redis time and a single script keep expiration and the two-stream limit atomic across API instances.
const string LeaseScript = """
    local now = redis.call('TIME')
    local ms = now[1] * 1000 + math.floor(now[2] / 1000)
    redis.call('ZREMRANGEBYSCORE', KEYS[1], '-inf', ms)
    local existing = redis.call('ZSCORE', KEYS[1], ARGV[1])
    if not existing and (ARGV[2] == '0' or redis.call('ZCARD', KEYS[1]) >= 2) then return 0 end
    redis.call('ZADD', KEYS[1], ms + 30000, ARGV[1])
    redis.call('PEXPIRE', KEYS[1], 30000)
    return 1
    """;
const string ProgressScript = """
    local previous = redis.call('HGET', KEYS[2], ARGV[1])
    if not previous or ARGV[2] >= previous then
        redis.call('HSET', KEYS[1], ARGV[1], ARGV[3])
        redis.call('HSET', KEYS[2], ARGV[1], ARGV[2])
    end
    return 1
    """;
var videos = new Dictionary<string, Playback>(StringComparer.OrdinalIgnoreCase)
{
    ["bunny"] = new("bunny", "Big Buck Bunny", "https://test-streams.mux.dev/x36xhzz/x36xhzz.m3u8"),
    ["bipbop"] = new("bipbop", "Apple BipBop", "https://devstreaming-cdn.apple.com/videos/streaming/examples/img_bipbop_adv_example_fmp4/master.m3u8"),
    ["tears"] = new("tears", "Tears of Steel", "https://demo.unified-streaming.com/k8s/features/stable/video/tears-of-steel/tears-of-steel.ism/.m3u8")
};

app.MapGet("/api/playback/{videoId}", async (string videoId, HttpContext context,
    IDistributedCache cache, IConnectionMultiplexer redis, CancellationToken cancellationToken) =>
{
    if (!videos.TryGetValue(videoId, out var video)) return Results.NotFound();
    var userId = context.Request.Headers["X-User-Id"].ToString();
    if (!ValidId(userId)) return Results.BadRequest("A valid X-User-Id is required.");
    var streamId = context.Request.Headers["X-Stream-Id"].ToString();
    if (string.IsNullOrEmpty(streamId)) streamId = Guid.NewGuid().ToString("N");
    if (!ValidId(streamId)) return Results.BadRequest("Invalid X-Stream-Id.");
    var acquired = (long)await redis.GetDatabase().ScriptEvaluateAsync(LeaseScript,
        new RedisKey[] { StreamKey(userId) }, new RedisValue[] { streamId, 1 });
    if (acquired == 0) return Results.StatusCode(StatusCodes.Status429TooManyRequests);
    context.Response.Headers["X-Stream-Id"] = streamId;
    var key = $"playback:{video.VideoId}";
    var cached = await cache.GetStringAsync(key, cancellationToken);
    context.Response.Headers["X-Cache"] = cached is null ? "MISS" : "HIT";
    if (cached is not null) return Results.Content(cached, "application/json");
    var json = JsonSerializer.Serialize(video, new JsonSerializerOptions(JsonSerializerDefaults.Web));
    await cache.SetStringAsync(key, json, new DistributedCacheEntryOptions
    {
        AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(60 + Random.Shared.Next(16))
    }, cancellationToken);
    return Results.Content(json, "application/json");
});

app.MapDelete("/api/playback/session", async (HttpContext context, IConnectionMultiplexer redis) =>
{
    var userId = context.Request.Headers["X-User-Id"].ToString();
    var streamId = context.Request.Headers["X-Stream-Id"].ToString();
    if (!ValidId(userId) || !ValidId(streamId)) return Results.BadRequest();
    await redis.GetDatabase().SortedSetRemoveAsync(StreamKey(userId), streamId);
    return Results.NoContent();
});

app.MapPost("/api/telemetry/heartbeat", async (HeartbeatRequest request, HttpContext context,
    IConnectionMultiplexer redis, Channel<HeartbeatEvent> channel, BatchStatus status, CancellationToken cancellationToken) =>
{
    if (!ValidId(request.UserId) || !ValidId(request.VideoId) || !double.IsFinite(request.PositionSeconds) || request.PositionSeconds < 0)
        return Results.BadRequest("Invalid heartbeat.");
    var headerUser = context.Request.Headers["X-User-Id"].ToString();
    if (!string.IsNullOrEmpty(headerUser) && headerUser != request.UserId) return Results.BadRequest("User IDs do not match.");
    var db = redis.GetDatabase();
    var streamId = context.Request.Headers["X-Stream-Id"].ToString();
    if (!string.IsNullOrEmpty(streamId))
    {
        if (!ValidId(streamId)) return Results.BadRequest("Invalid X-Stream-Id.");
        var renewed = (long)await db.ScriptEvaluateAsync(LeaseScript,
            new RedisKey[] { StreamKey(request.UserId) }, new RedisValue[] { streamId, 0 });
        if (renewed == 0) return Results.StatusCode(StatusCodes.Status429TooManyRequests);
    }
    var heartbeat = new HeartbeatEvent(request.UserId, request.VideoId, request.PositionSeconds, DateTimeOffset.UtcNow);
    await db.ScriptEvaluateAsync(ProgressScript,
        new RedisKey[] { $"progress:{request.UserId}", $"progress-times:{request.UserId}" },
        new RedisValue[] { request.VideoId, heartbeat.RecordedAt.UtcTicks.ToString("D19"), JsonSerializer.Serialize(heartbeat) });
    status.Enqueued();
    try { await channel.Writer.WriteAsync(heartbeat, cancellationToken); }
    catch { status.Dequeued(1); throw; }
    return Results.Accepted(value: new { queued = true, pending = status.Pending });
});

app.MapGet("/api/telemetry/progress/{userId}", async (string userId, IConnectionMultiplexer redis,
    ProgressDb db, BatchStatus status, CancellationToken cancellationToken) =>
{
    if (!ValidId(userId)) return Results.BadRequest();
    var entries = await redis.GetDatabase().HashGetAllAsync($"progress:{userId}");
    var fast = entries.Select(entry => JsonSerializer.Deserialize<HeartbeatEvent>((string)entry.Value!)!).ToArray();
    var persisted = await db.Progress.AsNoTracking().Where(p => p.UserId == userId).ToListAsync(cancellationToken);
    return Results.Ok(new { redis = fast, database = persisted, queue = new { pending = status.Pending, lastFlushUtc = status.LastFlushUtc } });
});

app.MapGet("/health", async (IConnectionMultiplexer redis, ProgressDb db, CancellationToken cancellationToken) =>
{
    try
    {
        await redis.GetDatabase().PingAsync();
        return await db.Database.CanConnectAsync(cancellationToken) ? Results.Ok(new { status = "healthy" }) : Results.StatusCode(503);
    }
    catch { return Results.StatusCode(503); }
});

app.Run();

static bool ValidId(string? value) => !string.IsNullOrWhiteSpace(value) && value.Length <= 128 &&
    value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.');
static string StreamKey(string userId) => $"streams:{userId}";
