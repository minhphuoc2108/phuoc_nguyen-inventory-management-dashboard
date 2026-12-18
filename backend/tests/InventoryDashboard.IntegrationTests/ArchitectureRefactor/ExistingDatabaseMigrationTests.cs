using System.Net;
using System.Net.Http.Json;
using InventoryDashboard.Application.Features.Inventory.Contracts;
using InventoryDashboard.Application.Features.Actions.Contracts;
using InventoryDashboard.Domain.Inventory;
using InventoryDashboard.Infrastructure.Persistence;
using InventoryDashboard.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace InventoryDashboard.IntegrationTests.ArchitectureRefactor;

public sealed class ExistingDatabaseMigrationTests
{
    [Fact]
    public async Task Copied_populated_database_keeps_records_and_applied_migrations_on_restart()
    {
        var sourcePath = Path.Combine(Path.GetTempPath(), $"inventory-source-{Guid.NewGuid():N}.db");
        var copyPath = Path.Combine(Path.GetTempPath(), $"inventory-copy-{Guid.NewGuid():N}.db");
        try
        {
            Guid vehicleId;
            string[] appliedMigrations;
            using (var source = new SqliteApiFactory(sourcePath))
            {
                using var client = source.CreateClient();
                await SeedDealershipAsync(source);
                using var create = await client.PostAsJsonAsync("/api/v1/vehicles", Request());
                Assert.Equal(HttpStatusCode.Created, create.StatusCode);
                vehicleId = (await create.Content.ReadFromJsonAsync<VehicleDto>())!.Id;
                using var action = await client.PostAsJsonAsync(
                    $"/api/v1/vehicles/{vehicleId:D}/actions",
                    new ActionWriteRequest { ActionText = "Migration verification", Status = "Planned" });
                Assert.Equal(HttpStatusCode.Created, action.StatusCode);

                using var scope = source.Services.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
                appliedMigrations = (await db.Database.GetAppliedMigrationsAsync()).ToArray();
            }

            File.Copy(sourcePath, copyPath, overwrite: true);
            using var copied = new SqliteApiFactory(copyPath);
            using var copiedClient = copied.CreateClient();
            var retained = await copiedClient.GetFromJsonAsync<VehicleDto>($"/api/v1/vehicles/{vehicleId:D}");
            Assert.NotNull(retained);
            Assert.Equal(Request().Vin, retained!.Vin);
            var retainedActions = await copiedClient.GetFromJsonAsync<ActionHistoryEntryDto[]>(
                $"/api/v1/vehicles/{vehicleId:D}/actions");
            Assert.Equal("Migration verification", Assert.Single(retainedActions!).ActionText);

            using var copiedScope = copied.Services.CreateScope();
            var copiedDb = copiedScope.ServiceProvider.GetRequiredService<InventoryDbContext>();
            Assert.Equal(appliedMigrations, await copiedDb.Database.GetAppliedMigrationsAsync());
            Assert.Contains(copiedDb.Vehicles, vehicle => vehicle.Id == vehicleId);
            Assert.Contains(copiedDb.Makes, make => make.NormalizedName == "HONDA");
            Assert.Contains(copiedDb.Models, model => model.NormalizedName == "CIVIC");
        }
        finally
        {
            SqliteApiFactory.ClearPoolForDatabase(sourcePath);
            SqliteApiFactory.ClearPoolForDatabase(copyPath);
            if (File.Exists(sourcePath))
            {
                File.Delete(sourcePath);
            }

            if (File.Exists(copyPath))
            {
                File.Delete(copyPath);
            }
        }
    }

    private static async Task SeedDealershipAsync(SqliteApiFactory factory)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        await TestData.AddDealershipAsync(db);
    }

    private static VehicleWriteRequest Request() => new()
    {
        Vin = "1HGCM82633A004349",
        Make = "Honda",
        Model = "Civic",
        VehicleType = nameof(VehicleType.Sedan),
        ModelYear = 2023,
        ArrivalDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-100),
        AskingPriceMinorUnits = 2_100_000
    };
}
