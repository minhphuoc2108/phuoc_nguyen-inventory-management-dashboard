using InventoryDashboard.Application.Abstractions;
using InventoryDashboard.Application.Features.Actions.Contracts;
using InventoryDashboard.Application.Features.Actions;
using InventoryDashboard.Domain.Inventory;
using InventoryDashboard.Domain.Actions;

namespace InventoryDashboard.Application.Actions;

public sealed class ActionService(
    IActionHistoryOperations operations,
    IVehicleLifecycleStore lifecycleStore,
    TimeProvider timeProvider)
{
    public Task<IReadOnlyList<ActionHistoryEntryDto>> GetHistoryAsync(
        Guid dealershipId,
        Guid vehicleId,
        CancellationToken cancellationToken) =>
        operations.GetHistoryAsync(dealershipId, vehicleId, cancellationToken);

    public async Task<ActionHistoryEntryDto> AppendAsync(
        Guid dealershipId,
        Guid vehicleId,
        string createdBy,
        string? idempotencyKey,
        ActionWriteRequest request,
        CancellationToken cancellationToken)
    {
        var errors = ActionWriteValidator.Validate(request);
        if (errors.Count > 0)
        {
            throw ApplicationFailure.Validation(errors);
        }

        idempotencyKey = string.IsNullOrWhiteSpace(idempotencyKey) ? null : idempotencyKey.Trim();
        if (idempotencyKey?.Length > 128)
        {
            throw ApplicationFailure.Validation(new Dictionary<string, string[]>
            {
                ["Idempotency-Key"] = ["Idempotency-Key must be at most 128 characters."]
            });
        }

        if (idempotencyKey is not null)
        {
            var existing = await operations.FindByIdempotencyKeyAsync(
                dealershipId,
                vehicleId,
                idempotencyKey,
                cancellationToken);
            if (existing is not null)
            {
                return existing;
            }
        }

        var vehicle = await lifecycleStore.GetVehicleAsync(dealershipId, vehicleId, cancellationToken)
            ?? throw ApplicationFailure.NotFound("vehicle_not_found", "The vehicle was not found.");
        var dealership = await lifecycleStore.GetDealershipAsync(dealershipId, cancellationToken)
            ?? throw ApplicationFailure.NotFound("dealership_not_found", "The dealership was not found.");
        var timeZone = TimeZoneInfo.FindSystemTimeZoneById(dealership.TimeZoneId);
        var now = timeProvider.GetUtcNow();
        var localToday = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, timeZone).DateTime);
        if (!InventoryAgeCalculator.IsAging(vehicle.ArrivalDate, vehicle.IsActive, localToday))
        {
            throw ApplicationFailure.Conflict(
                "action_not_eligible",
                "Actions can only be recorded for active stock older than 90 days.");
        }

        var entry = vehicle.RecordAction(
            request.ActionText,
            ActionWriteValidator.ParseStatus(request.Status),
            request.Note,
            request.TargetDate,
            createdBy,
            idempotencyKey,
            now.UtcDateTime,
            localToday);

        return await operations.SaveActionAsync(dealershipId, vehicleId, entry, cancellationToken);
    }
}
