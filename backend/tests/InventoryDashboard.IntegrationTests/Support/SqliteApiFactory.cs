using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using InventoryDashboard.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace InventoryDashboard.IntegrationTests.Support;

public sealed class SqliteApiFactory : WebApplicationFactory<Program>
{
    private readonly string _databasePath;
    private readonly bool _deleteDatabaseOnDispose;
    private readonly string _environmentName;

    public SqliteApiFactory(
        string? databasePath = null,
        string environmentName = "Development",
        bool seedDemoData = false)
    {
        _deleteDatabaseOnDispose = databasePath is null;
        _databasePath = databasePath ?? Path.Combine(Path.GetTempPath(), $"inventory-{Guid.NewGuid():N}.db");
        _environmentName = environmentName;
        SeedDemoData = seedDemoData;
    }

    public static readonly Guid DealershipId = Guid.Parse("dceea010-31e8-40b8-b10b-533119c63bd0");
    public const string TestManagerId = "integration-test-manager";
    public const string TestApiKey = "integration-test-api-key-not-for-production";
    public bool SeedDemoData { get; }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(_environmentName);
        builder.UseSetting(WebHostDefaults.EnvironmentKey, _environmentName);
        builder.ConfigureAppConfiguration((_, configuration) =>
        {
            var settings = new Dictionary<string, string?>
            {
                ["Inventory:SeedDemoData"] = SeedDemoData.ToString(),
                ["Authentication:Development:Identities:0:ManagerId"] = TestManagerId,
                ["Authentication:Development:Identities:0:ApiKey"] = TestApiKey,
                ["Authentication:Development:Identities:0:DealershipIds:0"] = DealershipId.ToString("D")
            };
            configuration.AddInMemoryCollection(settings);
        });
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<DbContextOptions<InventoryDbContext>>();
            services.RemoveAll<InventoryDbContext>();
            services.AddDbContext<InventoryDbContext>(options => options.UseSqlite($"Data Source={_databasePath}"));
        });
    }

    protected override void ConfigureClient(HttpClient client)
    {
        if (_environmentName == "Development")
        {
            client.DefaultRequestHeaders.Add("X-Manager-Id", TestManagerId);
            client.DefaultRequestHeaders.Add("X-API-Key", TestApiKey);
        }
    }

    public HttpClient CreateUnauthenticatedClient()
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Remove("X-Manager-Id");
        client.DefaultRequestHeaders.Remove("X-API-Key");
        return client;
    }

    public static void ClearPoolForDatabase(string databasePath)
    {
        using var connection = new SqliteConnection($"Data Source={databasePath}");
        SqliteConnection.ClearPool(connection);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            ClearPoolForDatabase(_databasePath);
            if (_deleteDatabaseOnDispose && File.Exists(_databasePath))
            {
                File.Delete(_databasePath);
            }
        }
    }
}
