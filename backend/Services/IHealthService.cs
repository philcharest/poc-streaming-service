namespace Backend.Services;

public interface IHealthService
{
    Task<bool> IsHealthyAsync(CancellationToken cancellationToken);
}
