using InventoryDashboard.Domain.Inventory;
using InventoryDashboard.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace InventoryDashboard.IntegrationTests.Persistence;

public sealed class VehicleCatalogMigrationTests
{
    [Fact]
    public async Task Migration_deduplicates_catalog_and_preserves_vehicle_fields_and_actions()
    {
        var databasePath = Path.Combine(Path.GetTempPath(), $"inventory-catalog-{Guid.NewGuid():N}.db");
        try
        {
            var options = new DbContextOptionsBuilder<InventoryDbContext>()
                .UseSqlite($"Data Source={databasePath}")
                .Options;
            var dealershipId = Guid.Parse("dceea010-31e8-40b8-b10b-533119c63bd0");
            var vehicleIds = new[]
            {
                Guid.Parse("10000000-0000-4000-8000-000000000001"),
                Guid.Parse("10000000-0000-4000-8000-000000000002")
            };

            await using (var db = new InventoryDbContext(options))
            {
                var migrator = db.GetInfrastructure().GetRequiredService<IMigrator>();
                await migrator.MigrateAsync("20261009154059_AddVehicleType");
                await db.Database.ExecuteSqlInterpolatedAsync(
                    $"INSERT INTO Dealerships (Id, Name, TimeZoneId, CurrencyCode) VALUES ({dealershipId}, {"Legacy dealer"}, {"UTC"}, {"USD"})");
                await db.Database.ExecuteSqlInterpolatedAsync(
                    $"INSERT INTO Vehicles (Id, DealershipId, Vin, StockNumber, Make, Model, VehicleType, ModelYear, ArrivalDate, AskingPriceMinorUnits, IsActive, CreatedAtUtc, UpdatedAtUtc) VALUES ({vehicleIds[0]}, {dealershipId}, {"1HGCM82633A000001"}, {"OLD-001"},                     {"  honda  "}, {" civic "}, {"Sedan"}, {2021}, {"2024-01-02"}, {2_000_100L}, {true}, {"2024-01-01T00:00:00Z"}, {"2024-01-03T00:00:00Z"})");
                await db.Database.ExecuteSqlInterpolatedAsync(
                    $"INSERT INTO Vehicles (Id, DealershipId, Vin, StockNumber, Make, Model, VehicleType, ModelYear, ArrivalDate, AskingPriceMinorUnits, IsActive, CreatedAtUtc, UpdatedAtUtc) VALUES ({vehicleIds[1]}, {dealershipId}, {"1HGCM82633A000002"}, {"OLD-002"}, {"Honda"}, {"Civic"}, {"Truck"}, {2022}, {null}, {2_000_200L}, {false}, {"2024-02-01T00:00:00Z"}, {"2024-02-03T00:00:00Z"})");
                await db.Database.ExecuteSqlInterpolatedAsync(
                    $"INSERT INTO ActionHistory (VehicleId, ActionText, Status, Note, TargetDate, RecordedAtUtc) VALUES ({vehicleIds[0]}, {"Legacy action"}, {"Planned"}, {"retain"}, {null}, {"2024-01-04T00:00:00Z"})");

                await migrator.MigrateAsync();
            }

            await using (var db = new InventoryDbContext(options))
            {
                var vehicles = await db.Vehicles.AsNoTracking()
                    .Include(vehicle => vehicle.Model)
                    .ThenInclude(model => model.Make)
                    .Include(vehicle => vehicle.ActionHistory)
                    .OrderBy(vehicle => vehicle.Id)
                    .ToListAsync();
                Assert.Equal(vehicleIds, vehicles.Select(vehicle => vehicle.Id));
                Assert.Equal("Honda", vehicles[0].Model.Make.Name);
                Assert.Equal("Civic", vehicles[0].Model.Name);
                Assert.Equal("Honda", vehicles[1].Model.Make.Name);
                Assert.Equal("Civic", vehicles[1].Model.Name);
                Assert.Equal("OLD-001", vehicles[0].StockNumber);
                Assert.Equal("1HGCM82633A000001", vehicles[0].Vin);
                Assert.Equal(dealershipId, vehicles[0].DealershipId);
                Assert.Equal(2021, vehicles[0].ModelYear);
                Assert.Equal("2024-01-02", vehicles[0].ArrivalDate?.ToString("yyyy-MM-dd"));
                Assert.Equal(2_000_100L, vehicles[0].AskingPriceMinorUnits);
                Assert.Equal(DateTime.Parse("2024-01-01T00:00:00Z").ToUniversalTime(), vehicles[0].CreatedAtUtc.ToUniversalTime());
                Assert.Equal(DateTime.Parse("2024-01-03T00:00:00Z").ToUniversalTime(), vehicles[0].UpdatedAtUtc.ToUniversalTime());
                Assert.False(vehicles[1].IsActive);
                Assert.Null(vehicles[1].ArrivalDate);
                Assert.Equal("Truck", vehicles[1].VehicleType.ToString());
                Assert.Equal("Legacy action", Assert.Single(vehicles[0].ActionHistory).ActionText);
                Assert.Single(await db.Makes.ToListAsync());
                Assert.Single(await db.Models.ToListAsync());
            }
        }
        finally
        {
            Support.SqliteApiFactory.ClearPoolForDatabase(databasePath);
            if (File.Exists(databasePath))
            {
                File.Delete(databasePath);
            }
        }
    }

    [Fact]
    public async Task Catalog_unique_keys_and_vehicle_model_foreign_key_are_enforced()
    {
        using var factory = new Support.SqliteApiFactory();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        await Support.TestData.AddDealershipAsync(db);

        db.Makes.Add(Make.Create("  honda "));
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        db.ChangeTracker.Clear();

        var make = await db.Makes.SingleAsync(item => item.NormalizedName == "HONDA");
        db.Models.Add(Model.Create(make, "civic"));
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        db.ChangeTracker.Clear();

        await Assert.ThrowsAsync<Microsoft.Data.Sqlite.SqliteException>(() =>
            db.Database.ExecuteSqlRawAsync(
                "INSERT INTO Vehicles (Id, DealershipId, Vin, ModelId, VehicleType, ModelYear, AskingPriceMinorUnits, IsActive, CreatedAtUtc, UpdatedAtUtc) " +
                "VALUES ('20000000-0000-4000-8000-000000000001', 'dceea010-31e8-40b8-b10b-533119c63bd0', '1HGCM82633A000099', 'ffffffff-ffff-4fff-8fff-ffffffffffff', 'Sedan', 2024, 1, 1, '2024-01-01', '2024-01-01')"));
    }
}
