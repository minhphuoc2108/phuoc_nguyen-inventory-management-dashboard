using InventoryDashboard.Infrastructure.Persistence;
using InventoryDashboard.Infrastructure.Persistence.Adapters;
using InventoryDashboard.Infrastructure.Csv;
using InventoryDashboard.Infrastructure.Workflows;
using InventoryDashboard.Application.Abstractions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace InventoryDashboard.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        var databasePath = configuration["Inventory:DatabasePath"] ?? "inventory-dashboard.db";
        if (!Path.IsPathRooted(databasePath))
        {
            databasePath = Path.Combine(environment.ContentRootPath, databasePath);
        }

        services.AddDbContext<InventoryDbContext>(options =>
            options.UseSqlite(
                $"Data Source={databasePath}",
                sqlite => sqlite.MigrationsAssembly(typeof(InventoryDbContext).Assembly.FullName)));
        services.AddScoped<VehicleCatalogResolver>();
        services.AddScoped<VehicleCsvImportParser>();
        services.AddScoped<DevelopmentDataSeeder>();
        services.AddScoped<InventoryTransaction>();
        services.AddScoped<EfInventoryImportStore>();
        services.AddScoped<EfVehicleLifecycleStore>();
        services.AddScoped<IVehicleLifecycleStore>(provider => provider.GetRequiredService<EfVehicleLifecycleStore>());
        services.AddScoped<IVehicleCsvParser>(provider => provider.GetRequiredService<VehicleCsvImportParser>());
        services.AddScoped<IInventoryImportStore>(provider => provider.GetRequiredService<EfInventoryImportStore>());
        services.AddScoped<InventorySearch>();
        services.AddScoped<MakeCatalog>();
        services.AddScoped<ModelCatalog>();
        services.AddScoped<EfActionHistoryStore>();
        services.AddScoped<DashboardSummaryReader>();
        services.AddScoped<EfInventoryOperations>();
        services.AddScoped<IInventoryOperations>(provider => provider.GetRequiredService<EfInventoryOperations>());
        services.AddScoped<IActionHistoryOperations>(provider => provider.GetRequiredService<EfActionHistoryStore>());
        services.AddScoped<IDashboardOperations>(provider => provider.GetRequiredService<EfInventoryOperations>());
        services.AddHealthChecks().AddCheck<DatabaseReadinessHealthCheck>("database");
        return services;
    }

    public static async Task InitializeInfrastructureAsync(this IServiceProvider services)
    {
        await using var scope = services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        await dbContext.Database.MigrateAsync();
        await scope.ServiceProvider.GetRequiredService<DevelopmentDataSeeder>().SeedAsync();
    }
}
