using InventoryDashboard.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace InventoryDashboard.IntegrationTests.Persistence;

public sealed class VehicleTypeMigrationTests
{
    [Fact]
    public async Task Existing_vehicles_receive_a_supported_type_when_migration_is_applied()
    {
        var databasePath = Path.Combine(Path.GetTempPath(), $"inventory-migration-{Guid.NewGuid():N}.db");
        try
        {
            var options = new DbContextOptionsBuilder<InventoryDbContext>()
                .UseSqlite($"Data Source={databasePath}")
                .Options;
            await using var db = new InventoryDbContext(options);
            await db.Database.MigrateAsync("20261009101245_InitialInventory");

            await db.Database.ExecuteSqlRawAsync("""
                INSERT INTO Dealerships (Id, Name, TimeZoneId, CurrencyCode)
                VALUES ('11111111-1111-1111-1111-111111111111', 'Existing Dealer', 'UTC', 'USD');

                INSERT INTO Vehicles (
                    Id, DealershipId, Vin, StockNumber, Make, Model, ModelYear, ArrivalDate,
                    AskingPriceMinorUnits, IsActive, CreatedAtUtc, UpdatedAtUtc)
                VALUES (
                    '22222222-2222-2222-2222-222222222222',
                    '11111111-1111-1111-1111-111111111111',
                    '1HGCM82633A004352', NULL, 'Honda', 'Accord', 2024, '2026-01-01',
                    2599000, 1, '2026-01-01T00:00:00Z', '2026-01-01T00:00:00Z');
                """);

            await db.Database.MigrateAsync();

            var existingVehicle = await db.Vehicles.SingleAsync();
            Assert.Equal("Other", existingVehicle.VehicleType.ToString());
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
}
