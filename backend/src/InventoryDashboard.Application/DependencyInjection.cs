using InventoryDashboard.Application.Actions;
using InventoryDashboard.Application.Dashboard;
using InventoryDashboard.Application.Inventory;
using Microsoft.Extensions.DependencyInjection;

namespace InventoryDashboard.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddScoped<InventoryService>();
        services.AddScoped<ActionService>();
        services.AddScoped<DashboardService>();
        services.AddScoped<VehicleImportService>();
        return services;
    }
}
