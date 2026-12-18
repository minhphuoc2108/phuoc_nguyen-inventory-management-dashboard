using InventoryDashboard.Application.Abstractions;
using InventoryDashboard.Application.Features.Actions.Contracts;
using InventoryDashboard.Domain.Actions;
using Microsoft.EntityFrameworkCore;

namespace InventoryDashboard.Infrastructure.Persistence.Adapters;

public sealed class EfActionHistoryStore(InventoryDbContext dbContext) : IActionHistoryOperations
{
    public async Task<IReadOnlyList<ActionHistoryEntryDto>> GetHistoryAsync(
        Guid dealershipId,
        Guid vehicleId,
        CancellationToken cancellationToken)
    {
        var vehicleExists = await dbContext.Vehicles.AnyAsync(
            vehicle => vehicle.Id == vehicleId && vehicle.DealershipId == dealershipId,
            cancellationToken);
        if (!vehicleExists)
        {
            throw ApplicationFailure.NotFound("vehicle_not_found", "The vehicle was not found.");
        }

        return await dbContext.ActionHistory
            .AsNoTracking()
            .Where(entry => entry.VehicleId == vehicleId)
            .OrderBy(entry => entry.RecordedAtUtc)
            .ThenBy(entry => entry.Id)
            .Select(ToDtoProjection())
            .ToListAsync(cancellationToken);
    }

    public Task<ActionHistoryEntryDto?> FindByIdempotencyKeyAsync(
        Guid dealershipId,
        Guid vehicleId,
        string idempotencyKey,
        CancellationToken cancellationToken) =>
        dbContext.ActionHistory
            .AsNoTracking()
            .Where(entry =>
                entry.VehicleId == vehicleId &&
                entry.IdempotencyKey == idempotencyKey &&
                entry.Vehicle != null &&
                entry.Vehicle.DealershipId == dealershipId)
            .Select(ToDtoProjection())
            .SingleOrDefaultAsync(cancellationToken);

    public async Task<ActionHistoryEntryDto> SaveActionAsync(
        Guid dealershipId,
        Guid vehicleId,
        ActionHistoryEntry entry,
        CancellationToken cancellationToken)
    {
        dbContext.ActionHistory.Add(entry);
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException) when (entry.IdempotencyKey is not null)
        {
            dbContext.ChangeTracker.Clear();
            var existing = await FindByIdempotencyKeyAsync(
                dealershipId,
                vehicleId,
                entry.IdempotencyKey,
                cancellationToken);
            if (existing is null)
            {
                throw;
            }

            return existing;
        }

        return new ActionHistoryEntryDto(
            entry.Id,
            entry.ActionText,
            entry.Status.ToString(),
            entry.Note,
            entry.TargetDate,
            entry.CreatedBy,
            entry.RecordedAtUtc);
    }

    private static System.Linq.Expressions.Expression<Func<ActionHistoryEntry, ActionHistoryEntryDto>> ToDtoProjection() =>
        entry => new ActionHistoryEntryDto(
            entry.Id,
            entry.ActionText,
            entry.Status.ToString(),
            entry.Note,
            entry.TargetDate,
            entry.CreatedBy,
            entry.RecordedAtUtc);
}
