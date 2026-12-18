using InventoryDashboard.Application.Abstractions;
using InventoryDashboard.Application.Features.Inventory.Contracts;
using InventoryDashboard.Application.Features.Inventory.Queries;
using InventoryDashboard.Application.Features.Inventory;
using InventoryDashboard.Application.Features.Actions.Contracts;
using InventoryDashboard.Domain.Inventory;

namespace InventoryDashboard.Application.Inventory;

public sealed class InventoryService(
    IInventoryOperations operations,
    IVehicleLifecycleStore lifecycleStore,
    TimeProvider timeProvider)
{
    public Task<VehiclePageDto> ListAsync(
        Guid dealershipId,
        VehicleListQuery query,
        CancellationToken cancellationToken) =>
        operations.ListAsync(dealershipId, query, cancellationToken);

    public async Task<VehicleDto> GetAsync(Guid dealershipId, Guid vehicleId, CancellationToken cancellationToken)
    {
        var vehicle = await GetVehicleAsync(dealershipId, vehicleId, cancellationToken);
        var dealership = await GetDealershipAsync(dealershipId, cancellationToken);
        return ToDto(vehicle, dealership);
    }

    public async Task<VehicleDto> CreateAsync(
        Guid dealershipId,
        VehicleWriteRequest request,
        CancellationToken cancellationToken)
    {
        var dealership = await GetDealershipAsync(dealershipId, cancellationToken);
        var localToday = GetLocalToday(dealership);
        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        var errors = VehicleWriteValidator.Validate(request, localToday);
        if (errors.Count > 0)
        {
            throw ApplicationFailure.Validation(errors);
        }

        var normalizedVin = VehicleWriteValidator.NormalizeVin(request.Vin);
        if (await lifecycleStore.VinExistsAsync(dealershipId, normalizedVin, null, cancellationToken))
        {
            throw ApplicationFailure.Conflict("duplicate_vin", "A vehicle with this VIN already exists.");
        }

        var model = await lifecycleStore.ResolveModelAsync(request.Make, request.Model, cancellationToken);
        _ = VehicleTypeParser.TryParse(request.VehicleType, out var vehicleType);
        var vehicle = Vehicle.Create(
            dealershipId,
            normalizedVin,
            request.StockNumber,
            model,
            vehicleType,
            request.ModelYear,
            request.ArrivalDate,
            request.AskingPriceMinorUnits,
            localToday,
            nowUtc);
        lifecycleStore.AddVehicle(vehicle);
        await lifecycleStore.SaveChangesAsync(cancellationToken);
        return ToDto(vehicle, dealership);
    }

    public async Task<VehicleDto> UpdateAsync(
        Guid dealershipId,
        Guid vehicleId,
        VehicleWriteRequest request,
        CancellationToken cancellationToken)
    {
        var vehicle = await GetVehicleAsync(dealershipId, vehicleId, cancellationToken);
        var dealership = await GetDealershipAsync(dealershipId, cancellationToken);
        var localToday = GetLocalToday(dealership);
        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        var errors = VehicleWriteValidator.Validate(request, localToday);
        if (errors.Count > 0)
        {
            throw ApplicationFailure.Validation(errors);
        }

        var normalizedVin = VehicleWriteValidator.NormalizeVin(request.Vin);
        if (await lifecycleStore.VinExistsAsync(dealershipId, normalizedVin, vehicle.Id, cancellationToken))
        {
            throw ApplicationFailure.Conflict("duplicate_vin", "A vehicle with this VIN already exists.");
        }

        var model = await lifecycleStore.ResolveModelAsync(request.Make, request.Model, cancellationToken);
        _ = VehicleTypeParser.TryParse(request.VehicleType, out var vehicleType);
        vehicle.Update(
            normalizedVin,
            request.StockNumber,
            model,
            vehicleType,
            request.ModelYear,
            request.ArrivalDate,
            request.AskingPriceMinorUnits,
            localToday,
            nowUtc);
        await lifecycleStore.SaveChangesAsync(cancellationToken);
        return ToDto(vehicle, dealership);
    }

    public async Task DeactivateAsync(Guid dealershipId, Guid vehicleId, CancellationToken cancellationToken)
    {
        var vehicle = await GetVehicleAsync(dealershipId, vehicleId, cancellationToken);
        var wasActive = vehicle.IsActive;
        vehicle.Deactivate(timeProvider.GetUtcNow().UtcDateTime);
        if (wasActive)
        {
            await lifecycleStore.SaveChangesAsync(cancellationToken);
        }
    }

    public Task<IReadOnlyList<MakeOptionDto>> ListMakesAsync(CancellationToken cancellationToken) =>
        operations.ListMakesAsync(cancellationToken);

    public Task<IReadOnlyList<ModelOptionDto>?> ListModelsAsync(Guid makeId, CancellationToken cancellationToken) =>
        operations.ListModelsAsync(makeId, cancellationToken);

    private async Task<Vehicle> GetVehicleAsync(
        Guid dealershipId,
        Guid vehicleId,
        CancellationToken cancellationToken) =>
        await lifecycleStore.GetVehicleAsync(dealershipId, vehicleId, cancellationToken)
        ?? throw ApplicationFailure.NotFound("vehicle_not_found", "The vehicle was not found.");

    private async Task<Dealership> GetDealershipAsync(Guid dealershipId, CancellationToken cancellationToken) =>
        await lifecycleStore.GetDealershipAsync(dealershipId, cancellationToken)
        ?? throw ApplicationFailure.NotFound("dealership_not_found", "The dealership was not found.");

    private DateOnly GetLocalToday(Dealership dealership)
    {
        var timeZone = TimeZoneInfo.FindSystemTimeZoneById(dealership.TimeZoneId);
        return DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(timeProvider.GetUtcNow(), timeZone).DateTime);
    }

    private VehicleDto ToDto(Vehicle vehicle, Dealership dealership)
    {
        var age = InventoryAgeCalculator.GetAgeInDays(vehicle.ArrivalDate, GetLocalToday(dealership));
        var currentAction = vehicle.ActionHistory
            .OrderByDescending(action => action.RecordedAtUtc)
            .ThenByDescending(action => action.Id)
            .FirstOrDefault();
        var currentDto = currentAction is null
            ? null
            : new ActionHistoryEntryDto(
                currentAction.Id,
                currentAction.ActionText,
                currentAction.Status.ToString(),
                currentAction.Note,
                currentAction.TargetDate,
                currentAction.CreatedBy,
                currentAction.RecordedAtUtc);

        return new VehicleDto(
            vehicle.Id,
            vehicle.Vin,
            vehicle.StockNumber,
            vehicle.Model.Make.Name,
            vehicle.Model.Name,
            vehicle.VehicleType.ToString(),
            vehicle.ModelYear,
            vehicle.ArrivalDate,
            age,
            vehicle.AskingPriceMinorUnits,
            dealership.CurrencyCode,
            vehicle.IsActive,
            vehicle.IsActive && age is > 90,
            currentDto);
    }
}
