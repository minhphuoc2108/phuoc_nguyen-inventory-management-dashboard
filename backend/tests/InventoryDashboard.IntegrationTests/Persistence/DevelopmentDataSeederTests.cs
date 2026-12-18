using System.Net.Http.Json;
using InventoryDashboard.Application.Features.Inventory.Contracts;
using InventoryDashboard.Infrastructure.Persistence;
using InventoryDashboard.IntegrationTests.Support;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace InventoryDashboard.IntegrationTests.Persistence;

public sealed class DevelopmentDataSeederTests
{
    [Fact]
    public async Task Development_seeds_exactly_one_hundred_deterministic_vehicles_once()
    {
        var databasePath = Path.Combine(Path.GetTempPath(), $"inventory-seed-{Guid.NewGuid():N}.db");
        try
        {
            Guid vehicleId;
            using (var firstFactory = new SqliteApiFactory(
                       databasePath,
                       Environments.Development,
                       seedDemoData: true))
            {
                using var firstClient = firstFactory.CreateClient();
                var firstPage = await firstClient.GetFromJsonAsync<VehiclePageDto>(
                    "/api/v1/vehicles?status=all&pageSize=100");
                Assert.NotNull(firstPage);
                Assert.Equal(100, firstPage!.TotalCount);
                Assert.Equal(100, firstPage.Items.Count);
                Assert.Equal(7, firstPage.Items.Select(vehicle => vehicle.VehicleType).Distinct().Count());
                vehicleId = firstPage.Items[0].Id;

                using var scope = firstFactory.Services.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
                var edited = await db.Vehicles.Include(vehicle => vehicle.Model)
                    .SingleAsync(vehicle => vehicle.Id == vehicleId);
                edited.Model.Name = "Preserved";
                edited.Model.NormalizedName = "PRESERVED";
                await db.SaveChangesAsync();
            }

            using (var secondFactory = new SqliteApiFactory(
                       databasePath,
                       Environments.Development,
                       seedDemoData: true))
            {
                using var secondClient = secondFactory.CreateClient();
                var secondPage = await secondClient.GetFromJsonAsync<VehiclePageDto>(
                    "/api/v1/vehicles?status=all&pageSize=100");
                Assert.NotNull(secondPage);
                Assert.Equal(100, secondPage!.TotalCount);
                var edited = await secondClient.GetFromJsonAsync<VehicleDto>($"/api/v1/vehicles/{vehicleId}");
                Assert.Equal("Preserved", edited!.Model);
            }

            using (var productionFactory = new SqliteApiFactory(environmentName: Environments.Production))
            {
                using var productionClient = productionFactory.CreateClient();
                using var response = await productionClient.GetAsync(
                    "/api/v1/dealerships/dceea010-31e8-40b8-b10b-533119c63bd0/vehicles");
                Assert.Equal(System.Net.HttpStatusCode.Unauthorized, response.StatusCode);
            }
        }
        finally
        {
            SqliteApiFactory.ClearPoolForDatabase(databasePath);
            if (File.Exists(databasePath))
            {
                File.Delete(databasePath);
            }
        }
    }
}
