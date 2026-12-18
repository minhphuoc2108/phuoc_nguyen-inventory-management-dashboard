using System.Net;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using InventoryDashboard.Infrastructure.Persistence;
using InventoryDashboard.IntegrationTests.Support;

namespace InventoryDashboard.IntegrationTests.Features;

public sealed class HealthTests
{
    [Fact]
    public async Task Liveness_and_database_readiness_are_reported_separately()
    {
        using var factory = new SqliteApiFactory();
        using var client = factory.CreateClient();

        using var liveness = await client.GetAsync("/health/live");
        using var readiness = await client.GetAsync("/health/ready");
        using var metrics = await client.GetAsync("/metrics");

        Assert.Equal(HttpStatusCode.OK, liveness.StatusCode);
        Assert.Equal(HttpStatusCode.OK, readiness.StatusCode);
        Assert.Equal(HttpStatusCode.OK, metrics.StatusCode);
        var metricsBody = await metrics.Content.ReadAsStringAsync();
        Assert.Contains("http_server_requests_total", metricsBody);
        Assert.Contains("inventory_sqlite_busy_failures_total 0", metricsBody);
    }

    [Fact]
    public async Task Liveness_remains_available_when_database_readiness_fails()
    {
        using var factory = new SqliteApiFactory();
        using var client = factory.CreateClient();
        string databasePath;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
            databasePath = new SqliteConnectionStringBuilder(db.Database.GetConnectionString()).DataSource;
        }

        SqliteApiFactory.ClearPoolForDatabase(databasePath);
        await File.WriteAllBytesAsync(databasePath, [0x4E, 0x4F, 0x54, 0x53, 0x51, 0x4C, 0x49, 0x54, 0x45]);

        using var liveness = await client.GetAsync("/health/live");
        using var readiness = await client.GetAsync("/health/ready");

        Assert.Equal(HttpStatusCode.OK, liveness.StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, readiness.StatusCode);
    }
}
