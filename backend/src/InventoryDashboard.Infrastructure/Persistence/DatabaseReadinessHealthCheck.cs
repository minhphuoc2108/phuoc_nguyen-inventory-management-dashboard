using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.EntityFrameworkCore;

namespace InventoryDashboard.Infrastructure.Persistence;

public sealed class DatabaseReadinessHealthCheck(InventoryDbContext dbContext) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        if (!await dbContext.Database.CanConnectAsync(cancellationToken))
        {
            return HealthCheckResult.Unhealthy("Database is unavailable.");
        }

        await dbContext.Dealerships
            .AsNoTracking()
            .Select(dealership => dealership.Id)
            .Take(1)
            .ToListAsync(cancellationToken);
        return HealthCheckResult.Healthy("Database is available.");
    }
}
