using InventoryDashboard.Application.Abstractions;
using InventoryDashboard.Domain.Inventory;
using InventoryDashboard.Infrastructure.Persistence.Adapters;
using Microsoft.EntityFrameworkCore;

namespace InventoryDashboard.Infrastructure.Persistence.Adapters;

public sealed class EfInventoryImportStore(
    InventoryDbContext dbContext,
    VehicleCatalogResolver catalogResolver,
    InventoryTransaction transaction) : IInventoryImportStore
{
    public Task<Dealership?> GetDealershipAsync(Guid dealershipId, CancellationToken cancellationToken) =>
        dbContext.Dealerships.AsNoTracking()
            .SingleOrDefaultAsync(dealership => dealership.Id == dealershipId, cancellationToken);

    public async Task<IReadOnlyCollection<string>> FindExistingVinsAsync(
        Guid dealershipId,
        IReadOnlyCollection<string> vins,
        CancellationToken cancellationToken) =>
        await dbContext.Vehicles.AsNoTracking()
            .Where(vehicle => vehicle.DealershipId == dealershipId && vins.Contains(vehicle.Vin))
            .Select(vehicle => vehicle.Vin)
            .ToListAsync(cancellationToken);

    public Task<Model> ResolveModelAsync(string make, string model, CancellationToken cancellationToken) =>
        catalogResolver.ResolveModelAsync(make, model, cancellationToken);

    public Task<IReadOnlyCollection<string>> SaveAtomicallyAsync(
        Guid dealershipId,
        IReadOnlyList<Vehicle> vehicles,
        CancellationToken cancellationToken) =>
        transaction.SaveVehiclesAtomicallyAsync(dealershipId, vehicles, cancellationToken);
}
