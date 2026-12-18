using InventoryDashboard.Domain.Inventory;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace InventoryDashboard.Infrastructure.Persistence;

public sealed class InventoryTransaction(InventoryDbContext dbContext)
{
    public async Task<IReadOnlyCollection<string>> SaveVehiclesAtomicallyAsync(
        Guid dealershipId,
        IReadOnlyList<Vehicle> vehicles,
        CancellationToken cancellationToken)
    {
        var incomingVins = vehicles.Select(vehicle => vehicle.Vin).ToArray();
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        dbContext.Vehicles.AddRange(vehicles);

        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return [];
        }
        catch (DbUpdateException exception) when (
            exception.InnerException is SqliteException { SqliteExtendedErrorCode: 2067 })
        {
            await transaction.RollbackAsync(cancellationToken);
            dbContext.ChangeTracker.Clear();
            var conflictingVins = await dbContext.Vehicles.AsNoTracking()
                .Where(vehicle => vehicle.DealershipId == dealershipId && incomingVins.Contains(vehicle.Vin))
                .Select(vehicle => vehicle.Vin)
                .ToListAsync(cancellationToken);
            if (conflictingVins.Count == 0)
            {
                throw;
            }

            return conflictingVins;
        }
    }
}
