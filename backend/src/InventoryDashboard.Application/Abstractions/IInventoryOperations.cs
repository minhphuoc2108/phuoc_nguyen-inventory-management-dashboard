using InventoryDashboard.Application.Features.Actions.Contracts;
using InventoryDashboard.Application.Features.Dashboard.Contracts;
using InventoryDashboard.Application.Features.Inventory.Contracts;
using InventoryDashboard.Application.Features.Inventory.Queries;
using InventoryDashboard.Domain.Inventory;

namespace InventoryDashboard.Application.Abstractions;

public interface IInventoryOperations
{
    Task<VehiclePageDto> ListAsync(Guid dealershipId, VehicleListQuery query, CancellationToken cancellationToken);
    Task<IReadOnlyList<MakeOptionDto>> ListMakesAsync(CancellationToken cancellationToken);
    Task<IReadOnlyList<ModelOptionDto>?> ListModelsAsync(Guid makeId, CancellationToken cancellationToken);
}

public interface IVehicleLifecycleStore
{
    Task<Dealership?> GetDealershipAsync(Guid dealershipId, CancellationToken cancellationToken);
    Task<Vehicle?> GetVehicleAsync(Guid dealershipId, Guid vehicleId, CancellationToken cancellationToken);
    Task<bool> VinExistsAsync(
        Guid dealershipId,
        string normalizedVin,
        Guid? excludingVehicleId,
        CancellationToken cancellationToken);
    Task<Model> ResolveModelAsync(string make, string model, CancellationToken cancellationToken);
    void AddVehicle(Vehicle vehicle);
    Task SaveChangesAsync(CancellationToken cancellationToken);
}

public interface IActionHistoryOperations
{
    Task<IReadOnlyList<ActionHistoryEntryDto>> GetHistoryAsync(
        Guid dealershipId,
        Guid vehicleId,
        CancellationToken cancellationToken);

    Task<ActionHistoryEntryDto?> FindByIdempotencyKeyAsync(
        Guid dealershipId,
        Guid vehicleId,
        string idempotencyKey,
        CancellationToken cancellationToken);

    Task<ActionHistoryEntryDto> SaveActionAsync(
        Guid dealershipId,
        Guid vehicleId,
        Domain.Actions.ActionHistoryEntry entry,
        CancellationToken cancellationToken);
}

public interface IDashboardOperations
{
    Task<DashboardSummaryDto> GetSummaryAsync(Guid dealershipId, CancellationToken cancellationToken);
    Task<ActionPriorityListDto> GetActionPrioritiesAsync(
        Guid dealershipId,
        int limit,
        CancellationToken cancellationToken);
}

public interface IVehicleCsvParser
{
    Task<VehicleCsvParseResult> ParseAsync(
        Stream input,
        string currencyCode,
        CancellationToken cancellationToken);
}

public interface IInventoryImportStore
{
    Task<Dealership?> GetDealershipAsync(
        Guid dealershipId,
        CancellationToken cancellationToken);

    Task<IReadOnlyCollection<string>> FindExistingVinsAsync(
        Guid dealershipId,
        IReadOnlyCollection<string> vins,
        CancellationToken cancellationToken);

    Task<Model> ResolveModelAsync(
        string make,
        string model,
        CancellationToken cancellationToken);

    Task<IReadOnlyCollection<string>> SaveAtomicallyAsync(
        Guid dealershipId,
        IReadOnlyList<Vehicle> vehicles,
        CancellationToken cancellationToken);
}
