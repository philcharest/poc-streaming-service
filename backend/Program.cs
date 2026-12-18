using System.Threading.Channels;
using Backend.Contracts;
using Backend.Data;
using Backend.Services;
using Backend.Workers;
using Microsoft.EntityFrameworkCore;
using StackExchange.Redis;

var builder = WebApplication.CreateBuilder(args);

var redisConnection = builder.Configuration.GetConnectionString("Redis") ?? "localhost:6379";

builder.Services.AddControllers();

builder.Services.AddSingleton<IConnectionMultiplexer>(_ => ConnectionMultiplexer.Connect(redisConnection));
builder.Services.AddStackExchangeRedisCache(options => options.Configuration = redisConnection);
builder.Services.AddDbContext<ProgressDb>(options =>
    options.UseSqlite(builder.Configuration.GetConnectionString("Database") ?? "Data Source=progress.db"));

builder.Services.AddScoped<IPlaybackService, PlaybackService>();
builder.Services.AddScoped<ITelemetryService, TelemetryService>();
builder.Services.AddScoped<IHealthService, HealthService>();

builder.Services.AddCors(options => options.AddDefaultPolicy(policy => policy
    .AllowAnyOrigin()
    .AllowAnyMethod()
    .AllowAnyHeader()
    .WithExposedHeaders("X-Cache", "X-Stream-Id")));

builder.Services.AddSingleton(Channel.CreateUnbounded<HeartbeatEvent>());
builder.Services.AddSingleton<BatchStatus>();
builder.Services.AddHostedService<ProgressWorker>();

var app = builder.Build();

await CreateDatabaseSchemaAsync(app.Services);

app.UseCors();
app.MapControllers();

app.Run();

static async Task CreateDatabaseSchemaAsync(IServiceProvider services)
{
    using var scope = services.CreateScope();
    var database = scope.ServiceProvider.GetRequiredService<ProgressDb>();
    await database.Database.EnsureCreatedAsync();
}
