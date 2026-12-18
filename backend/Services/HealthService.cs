using Backend.Data;
using StackExchange.Redis;

namespace Backend.Services;

public sealed class HealthService(
    IConnectionMultiplexer redis,
    ProgressDb database,
    ILogger<HealthService> logger) : IHealthService
{
    public async Task<bool> IsHealthyAsync(CancellationToken cancellationToken)
    {
        try
        {
            await redis.GetDatabase().PingAsync();
            var canConnect = await database.Database.CanConnectAsync(cancellationToken);

            if (!canConnect)
            {
                logger.LogWarning("SQLite is unavailable during the health check.");
            }

            return canConnect;
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogError(exception, "Redis or SQLite failed during the health check.");
            return false;
        }
    }
}
