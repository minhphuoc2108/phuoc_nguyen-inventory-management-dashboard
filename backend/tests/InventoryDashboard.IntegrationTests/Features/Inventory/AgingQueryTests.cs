using System.Net.Http.Json;
using InventoryDashboard.Application.Features.Inventory.Contracts;
using InventoryDashboard.Infrastructure.Persistence;
using InventoryDashboard.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace InventoryDashboard.IntegrationTests.Features.Inventory;

public sealed class AgingQueryTests
{
    [Fact]
    public async Task Age_filters_sort_null_last_and_summary_follow_arrival_date_changes()
    {
        using var factory = new SqliteApiFactory();
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        Guid[] ids;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
            var dealershipId = await TestData.AddDealershipAsync(db);
            var vehicles = new[]
            {
                TestData.NewVehicle(dealershipId, "JH4KA8260MC001001", today.AddDays(-90)),
                TestData.NewVehicle(dealershipId, "2T1BURHE5JC002002", today.AddDays(-91)),
                TestData.NewVehicle(dealershipId, "1N4AL3AP7JC003003", null),
                TestData.NewVehicle(dealershipId, "3N1AB7AP0JY245678", today.AddDays(1))
            };
            db.Vehicles.AddRange(vehicles);
            await db.SaveChangesAsync();
            ids = vehicles.Select(vehicle => vehicle.Id).ToArray();
        }

        using var client = factory.CreateClient();
        var minAge = await client.GetFromJsonAsync<VehiclePageDto>("/api/v1/vehicles?minAgeDays=91");
        var maxAge = await client.GetFromJsonAsync<VehiclePageDto>("/api/v1/vehicles?maxAgeDays=90");
        var oldFirst = await client.GetFromJsonAsync<VehiclePageDto>(
            "/api/v1/vehicles?sortBy=stockAgeDays&sortDirection=desc");
        var newFirst = await client.GetFromJsonAsync<VehiclePageDto>(
            "/api/v1/vehicles?sortBy=stockAgeDays&sortDirection=asc");

        Assert.Equal(ids[1], minAge!.Items.Single().Id);
        Assert.Equal(ids[0], maxAge!.Items.Single().Id);
        Assert.Equal(ids[1], oldFirst!.Items[0].Id);
        Assert.Equal(ids[2], oldFirst.Items[2].Id);
        Assert.Equal(ids[3], oldFirst.Items[3].Id);
        Assert.Equal(ids[0], newFirst!.Items[0].Id);
        Assert.Equal(ids[3], newFirst.Items[2].Id);
        Assert.Equal(ids[2], newFirst.Items[3].Id);

        var before = await client.GetFromJsonAsync<InventoryDashboard.Application.Features.Dashboard.Contracts.DashboardSummaryDto>(
            "/api/v1/dashboard/summary");
        Assert.Equal(1, before!.AgingCount);
        Assert.Equal(2, before.UnknownAgeCount);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
            var agingVehicle = await db.Vehicles.Include(item => item.Model).SingleAsync(item => item.Id == ids[1]);
            Assert.NotNull(agingVehicle);
            agingVehicle!.Update(
                agingVehicle.Vin,
                agingVehicle.StockNumber,
                agingVehicle.Model,
                agingVehicle.VehicleType,
                agingVehicle.ModelYear,
                today,
                agingVehicle.AskingPriceMinorUnits,
                today,
                DateTime.UtcNow);
            await db.SaveChangesAsync();
        }

        var after = await client.GetFromJsonAsync<InventoryDashboard.Application.Features.Dashboard.Contracts.DashboardSummaryDto>(
            "/api/v1/dashboard/summary");
        Assert.Equal(0, after!.AgingCount);
        Assert.Equal(2, after.UnknownAgeCount);
    }
}
