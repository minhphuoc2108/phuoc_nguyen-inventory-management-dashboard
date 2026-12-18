using InventoryDashboard.Application.Abstractions;
using InventoryDashboard.Application.Features.Dashboard.Contracts;
using InventoryDashboard.Application.Features.Inventory.Contracts;
using InventoryDashboard.Domain.Actions;
using InventoryDashboard.Domain.Inventory;
using InventoryDashboard.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using System.Data;

namespace InventoryDashboard.Infrastructure.Workflows;

public sealed class DashboardSummaryReader(InventoryDbContext dbContext, TimeProvider timeProvider)
{
    public async Task<ActionPriorityListDto> GetActionPrioritiesAsync(
        Guid dealershipId,
        int limit,
        CancellationToken cancellationToken)
    {
        var dealership = await dbContext.Dealerships.AsNoTracking()
            .SingleAsync(item => item.Id == dealershipId, cancellationToken);
        var timeZone = TimeZoneInfo.FindSystemTimeZoneById(dealership.TimeZoneId);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(timeProvider.GetUtcNow(), timeZone).DateTime);
        var agingThreshold = today.AddDays(-90);

        await using var transaction = await dbContext.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var eligibleVehicles = dbContext.Vehicles.AsNoTracking()
            .Where(vehicle =>
                vehicle.DealershipId == dealershipId &&
                vehicle.IsActive &&
                vehicle.ArrivalDate != null &&
                vehicle.ArrivalDate < agingThreshold &&
                !vehicle.ActionHistory.Any());
        var totalEligibleCount = await eligibleVehicles.CountAsync(cancellationToken);
        var rows = await eligibleVehicles
            .OrderBy(vehicle => vehicle.ArrivalDate)
            .ThenBy(vehicle => vehicle.Id)
            .Take(limit)
            .Select(vehicle => new
            {
                vehicle.Id,
                vehicle.Vin,
                vehicle.StockNumber,
                Make = vehicle.Model.Make.Name,
                Model = vehicle.Model.Name,
                vehicle.VehicleType,
                vehicle.ModelYear,
                vehicle.ArrivalDate,
                vehicle.AskingPriceMinorUnits
            })
            .ToListAsync(cancellationToken);

        var items = rows.Select(vehicle =>
        {
            var ageInDays = InventoryAgeCalculator.GetAgeInDays(vehicle.ArrivalDate, today);
            return new VehicleDto(
                vehicle.Id,
                vehicle.Vin,
                vehicle.StockNumber,
                vehicle.Make,
                vehicle.Model,
                vehicle.VehicleType.ToString(),
                vehicle.ModelYear,
                vehicle.ArrivalDate,
                ageInDays,
                vehicle.AskingPriceMinorUnits,
                dealership.CurrencyCode,
                true,
                true,
                null);
        }).ToArray();

        await transaction.CommitAsync(cancellationToken);
        return new ActionPriorityListDto(totalEligibleCount, items);
    }

    public async Task<DashboardSummaryDto> GetSummaryAsync(Guid dealershipId, CancellationToken cancellationToken)
    {
        var dealership = await dbContext.Dealerships.AsNoTracking()
            .SingleAsync(item => item.Id == dealershipId, cancellationToken);
        var timeZone = TimeZoneInfo.FindSystemTimeZoneById(dealership.TimeZoneId);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(timeProvider.GetUtcNow(), timeZone).DateTime);
        await using var transaction = await dbContext.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);
        var activeVehicles = dbContext.Vehicles.AsNoTracking()
            .Where(vehicle => vehicle.DealershipId == dealershipId && vehicle.IsActive);
        var activeTotal = await activeVehicles.CountAsync(cancellationToken);
        var unknownAge = await activeVehicles.CountAsync(
            vehicle => vehicle.ArrivalDate == null || vehicle.ArrivalDate > today,
            cancellationToken);
        var agingThreshold = today.AddDays(-90);
        var agingCount = await activeVehicles.CountAsync(
            vehicle => vehicle.ArrivalDate != null && vehicle.ArrivalDate < agingThreshold,
            cancellationToken);
        var agingWithoutActionCount = await activeVehicles.CountAsync(
            vehicle => vehicle.ArrivalDate != null &&
                       vehicle.ArrivalDate < agingThreshold &&
                       !vehicle.ActionHistory.Any(),
            cancellationToken);
        var askingPriceTotalMinorUnits = await activeVehicles
            .Select(vehicle => (long?)vehicle.AskingPriceMinorUnits)
            .SumAsync(cancellationToken) ?? 0;
        var ageBandAggregates = await activeVehicles
            .GroupBy(vehicle =>
                vehicle.ArrivalDate == null || vehicle.ArrivalDate > today ? "unknown" :
                vehicle.ArrivalDate >= today.AddDays(-30) ? "0-30" :
                vehicle.ArrivalDate >= today.AddDays(-60) ? "31-60" :
                vehicle.ArrivalDate >= today.AddDays(-89) ? "61-89" :
                "90+")
            .Select(group => new AgeBandAggregate(
                group.Key,
                group.Count(),
                group.Sum(vehicle => vehicle.AskingPriceMinorUnits)))
            .ToDictionaryAsync(group => group.Key, cancellationToken);
        var ageDistribution = new[]
        {
            CreateAgeBucket(ageBandAggregates, "0-30", "0–30 days"),
            CreateAgeBucket(ageBandAggregates, "31-60", "31–60 days"),
            CreateAgeBucket(ageBandAggregates, "61-89", "61–89 days"),
            CreateAgeBucket(ageBandAggregates, "90+", "90+ days")
        };

        var statusCounts = await dbContext.ActionHistory
            .AsNoTracking()
            .Where(action =>
                action.Vehicle != null &&
                action.Vehicle.DealershipId == dealershipId &&
                action.Vehicle.IsActive &&
                !dbContext.ActionHistory.Any(later =>
                    later.VehicleId == action.VehicleId &&
                    (later.RecordedAtUtc > action.RecordedAtUtc ||
                     later.RecordedAtUtc == action.RecordedAtUtc && later.Id > action.Id)))
            .GroupBy(action => action.Status)
            .Select(group => new { Status = group.Key.ToString(), Count = group.Count() })
            .ToDictionaryAsync(item => item.Status, item => item.Count, cancellationToken);

        foreach (var status in Enum.GetNames<ActionStatus>())
        {
            statusCounts.TryAdd(status, 0);
        }

        var result = new DashboardSummaryDto(
            activeTotal,
            agingCount,
            agingWithoutActionCount,
            unknownAge,
            askingPriceTotalMinorUnits,
            dealership.CurrencyCode,
            ageDistribution,
            statusCounts);
        await transaction.CommitAsync(cancellationToken);
        return result;
    }

    private static VehicleAgeBucketDto CreateAgeBucket(
        IReadOnlyDictionary<string, AgeBandAggregate> aggregates,
        string key,
        string label) =>
        aggregates.TryGetValue(key, out var aggregate)
            ? new VehicleAgeBucketDto(key, label, aggregate.Count, aggregate.AskingPriceTotalMinorUnits)
            : new VehicleAgeBucketDto(key, label, 0, 0);

    private sealed record AgeBandAggregate(string Key, int Count, long AskingPriceTotalMinorUnits);
}
