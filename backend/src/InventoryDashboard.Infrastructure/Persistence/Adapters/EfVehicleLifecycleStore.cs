using InventoryDashboard.Application.Abstractions;
using InventoryDashboard.Domain.Inventory;
using Microsoft.EntityFrameworkCore;

namespace InventoryDashboard.Infrastructure.Persistence.Adapters;

public sealed class EfVehicleLifecycleStore(
    InventoryDbContext dbContext,
    VehicleCatalogResolver catalogResolver) : IVehicleLifecycleStore
{
    public Task<Dealership?> GetDealershipAsync(Guid dealershipId, CancellationToken cancellationToken) =>
        dbContext.Dealerships.SingleOrDefaultAsync(
            dealership => dealership.Id == dealershipId,
            cancellationToken);

    public Task<Vehicle?> GetVehicleAsync(
        Guid dealershipId,
        Guid vehicleId,
        CancellationToken cancellationToken) =>
        dbContext.Vehicles
            .Include(vehicle => vehicle.Dealership)
            .Include(vehicle => vehicle.ActionHistory)
            .Include(vehicle => vehicle.Model)
            .ThenInclude(model => model.Make)
            .SingleOrDefaultAsync(
                vehicle => vehicle.Id == vehicleId && vehicle.DealershipId == dealershipId,
                cancellationToken);

    public Task<bool> VinExistsAsync(
        Guid dealershipId,
        string normalizedVin,
        Guid? excludingVehicleId,
        CancellationToken cancellationToken) =>
        dbContext.Vehicles.AnyAsync(vehicle =>
            vehicle.DealershipId == dealershipId &&
            vehicle.Vin == normalizedVin &&
            (excludingVehicleId == null || vehicle.Id != excludingVehicleId), cancellationToken);

    public Task<Model> ResolveModelAsync(string make, string model, CancellationToken cancellationToken) =>
        catalogResolver.ResolveModelAsync(make, model, cancellationToken);

    public void AddVehicle(Vehicle vehicle) => dbContext.Vehicles.Add(vehicle);

    public Task SaveChangesAsync(CancellationToken cancellationToken) =>
        dbContext.SaveChangesAsync(cancellationToken);
}
