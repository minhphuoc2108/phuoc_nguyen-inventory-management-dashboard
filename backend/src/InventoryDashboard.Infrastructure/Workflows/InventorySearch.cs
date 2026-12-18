using InventoryDashboard.Application.Abstractions;
using InventoryDashboard.Application.Features.Actions.Contracts;
using InventoryDashboard.Application.Features.Inventory.Contracts;
using InventoryDashboard.Application.Features.Inventory.Queries;
using InventoryDashboard.Domain.Inventory;
using System.Globalization;
using InventoryDashboard.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using System.Linq.Expressions;

namespace InventoryDashboard.Infrastructure.Workflows;

public sealed class InventorySearch(InventoryDbContext dbContext, TimeProvider timeProvider)
{
    public async Task<VehiclePageDto> SearchAsync(
        Guid dealershipId,
        VehicleListQuery query,
        CancellationToken cancellationToken)
    {
        var dealership = await dbContext.Dealerships.AsNoTracking()
            .SingleAsync(item => item.Id == dealershipId, cancellationToken);
        var timeZone = TimeZoneInfo.FindSystemTimeZoneById(dealership.TimeZoneId);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(timeProvider.GetUtcNow(), timeZone).DateTime);
        IQueryable<Vehicle> vehicles = dbContext.Vehicles.AsNoTracking()
            .Where(vehicle => vehicle.DealershipId == dealershipId);

        if (query.Status == "active")
        {
            vehicles = vehicles.Where(vehicle => vehicle.IsActive);
        }
        else if (query.Status == "inactive")
        {
            vehicles = vehicles.Where(vehicle => !vehicle.IsActive);
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim().ToLowerInvariant();
            vehicles = vehicles.Where(vehicle =>
                vehicle.Vin.ToLower().Contains(term) ||
                (vehicle.StockNumber != null && vehicle.StockNumber.ToLower().Contains(term)) ||
                vehicle.Model.Make.Name.ToLower().Contains(term) ||
                vehicle.Model.Name.ToLower().Contains(term));
        }

        if (!string.IsNullOrWhiteSpace(query.Make))
        {
            var make = CatalogName.Normalize(query.Make);
            vehicles = vehicles.Where(vehicle => vehicle.Model.Make.NormalizedName == make);
        }

        if (!string.IsNullOrWhiteSpace(query.Model))
        {
            var model = CatalogName.Normalize(query.Model);
            vehicles = vehicles.Where(vehicle => vehicle.Model.NormalizedName == model);
        }

        if (query.FromDate is not null)
        {
            var fromDate = DateOnly.ParseExact(query.FromDate, "yyyy-MM-dd", CultureInfo.InvariantCulture);
            vehicles = vehicles.Where(vehicle => vehicle.ArrivalDate != null && vehicle.ArrivalDate >= fromDate);
        }

        if (query.ToDate is not null)
        {
            var toDate = DateOnly.ParseExact(query.ToDate, "yyyy-MM-dd", CultureInfo.InvariantCulture);
            vehicles = vehicles.Where(vehicle => vehicle.ArrivalDate != null && vehicle.ArrivalDate <= toDate);
        }

        if (query.MinAgeDays.HasValue)
        {
            if (query.MinAgeDays.Value > today.DayNumber)
            {
                vehicles = vehicles.Where(_ => false);
            }
            else
            {
                var latestArrival = today.AddDays(-query.MinAgeDays.Value);
                vehicles = vehicles.Where(vehicle => vehicle.ArrivalDate != null && vehicle.ArrivalDate <= latestArrival);
            }
        }

        if (query.MaxAgeDays.HasValue)
        {
            vehicles = vehicles.Where(vehicle =>
                vehicle.ArrivalDate != null &&
                vehicle.ArrivalDate <= today);
            if (query.MaxAgeDays.Value < today.DayNumber)
            {
                var earliestArrival = today.AddDays(-query.MaxAgeDays.Value);
                vehicles = vehicles.Where(vehicle => vehicle.ArrivalDate >= earliestArrival);
            }
        }

        var totalCount = await vehicles.CountAsync(cancellationToken);
        VehicleCursor? cursor = null;
        if (query.Cursor is not null)
        {
            if (!VehicleCursor.TryDecode(query.Cursor, out cursor) ||
                cursor!.SortBy != query.SortBy ||
                cursor.SortDirection != query.SortDirection)
            {
                throw ApplicationFailure.Validation(new Dictionary<string, string[]>
                {
                    ["cursor"] = ["The cursor is malformed or does not match the selected sort order."]
                });
            }

            vehicles = ApplyCursor(vehicles, cursor, query.SortBy, query.SortDirection, today);
        }

        var ordered = ApplyOrdering(vehicles, query.SortBy, query.SortDirection, today);
        var queriedRows = await ordered
            .Skip(cursor is null ? (int)Math.Min((long)(query.Page - 1) * query.PageSize, int.MaxValue) : 0)
            .Take(query.PageSize + 1)
            .Select(vehicle => new
            {
                vehicle.Id,
                vehicle.Vin,
                vehicle.StockNumber,
                Make = vehicle.Model.Make.Name,
                SortMake = vehicle.Model.Make.NormalizedName,
                Model = vehicle.Model.Name,
                vehicle.VehicleType,
                vehicle.ModelYear,
                vehicle.ArrivalDate,
                vehicle.AskingPriceMinorUnits,
                vehicle.IsActive,
                CurrentAction = vehicle.ActionHistory
                    .OrderByDescending(action => action.RecordedAtUtc)
                    .ThenByDescending(action => action.Id)
                    .Select(action => new ActionHistoryEntryDto(
                        action.Id,
                        action.ActionText,
                        action.Status.ToString(),
                        action.Note,
                        action.TargetDate,
                        action.CreatedBy,
                        action.RecordedAtUtc))
                    .FirstOrDefault()
            })
            .ToListAsync(cancellationToken);
        var hasNextPage = queriedRows.Count > query.PageSize;
        var rows = queriedRows.Take(query.PageSize).ToArray();

        var items = rows.Select(row =>
        {
            var age = InventoryAgeCalculator.GetAgeInDays(row.ArrivalDate, today);
            return new VehicleDto(
                row.Id,
                row.Vin,
                row.StockNumber,
                row.Make,
                row.Model,
                row.VehicleType.ToString(),
                row.ModelYear,
                row.ArrivalDate,
                age,
                row.AskingPriceMinorUnits,
                dealership.CurrencyCode,
                row.IsActive,
                row.IsActive && age is > 90,
                row.CurrentAction);
        }).ToList();

        var lastRow = rows.LastOrDefault();
        var nextCursor = hasNextPage && lastRow is not null
            ? new VehicleCursor(
                query.SortBy,
                query.SortDirection,
                lastRow.Id,
                lastRow.ArrivalDate,
                lastRow.AskingPriceMinorUnits,
                lastRow.ArrivalDate is null || lastRow.ArrivalDate > today,
                query.SortBy switch
                {
                    "make" => lastRow.SortMake,
                    "vin" => lastRow.Vin,
                    _ => null
                },
                query.SortBy switch
                {
                    "vehicleType" => (int)lastRow.VehicleType,
                    "modelYear" => lastRow.ModelYear,
                    _ => null
                },
                query.SortBy == "status" ? lastRow.IsActive : null).Encode()
            : null;
        return new VehiclePageDto(items, query.Page, query.PageSize, totalCount, nextCursor);
    }

    private static IQueryable<Vehicle> ApplyCursor(
        IQueryable<Vehicle> source,
        VehicleCursor cursor,
        string sortBy,
        string direction,
        DateOnly today)
    {
        switch (sortBy)
        {
            case "make":
                return direction == "desc"
                    ? source.Where(vehicle =>
                        vehicle.Model.Make.NormalizedName.CompareTo(cursor.TextValue) < 0 ||
                        (vehicle.Model.Make.NormalizedName == cursor.TextValue &&
                         vehicle.Id.CompareTo(cursor.Id) > 0))
                    : source.Where(vehicle =>
                        vehicle.Model.Make.NormalizedName.CompareTo(cursor.TextValue) > 0 ||
                        (vehicle.Model.Make.NormalizedName == cursor.TextValue &&
                         vehicle.Id.CompareTo(cursor.Id) > 0));
            case "vin":
                return direction == "desc"
                    ? source.Where(vehicle =>
                        vehicle.Vin.CompareTo(cursor.TextValue) < 0 ||
                        (vehicle.Vin == cursor.TextValue && vehicle.Id.CompareTo(cursor.Id) > 0))
                    : source.Where(vehicle =>
                        vehicle.Vin.CompareTo(cursor.TextValue) > 0 ||
                        (vehicle.Vin == cursor.TextValue && vehicle.Id.CompareTo(cursor.Id) > 0));
            case "vehicleType":
                var vehicleType = (VehicleType)cursor.IntValue!.Value;
                return direction == "desc"
                    ? source.Where(vehicle =>
                        vehicle.VehicleType.ToString().CompareTo(vehicleType.ToString()) < 0 ||
                        (vehicle.VehicleType == vehicleType && vehicle.Id.CompareTo(cursor.Id) > 0))
                    : source.Where(vehicle =>
                        vehicle.VehicleType.ToString().CompareTo(vehicleType.ToString()) > 0 ||
                        (vehicle.VehicleType == vehicleType && vehicle.Id.CompareTo(cursor.Id) > 0));
            case "modelYear":
                var modelYear = cursor.IntValue!.Value;
                return direction == "desc"
                    ? source.Where(vehicle =>
                        vehicle.ModelYear < modelYear ||
                        (vehicle.ModelYear == modelYear && vehicle.Id.CompareTo(cursor.Id) > 0))
                    : source.Where(vehicle =>
                        vehicle.ModelYear > modelYear ||
                        (vehicle.ModelYear == modelYear && vehicle.Id.CompareTo(cursor.Id) > 0));
            case "status":
                var cursorIsActive = cursor.BoolValue!.Value;
                return direction == "desc"
                    ? source.Where(vehicle =>
                        (cursorIsActive && !vehicle.IsActive) ||
                        (vehicle.IsActive == cursorIsActive && vehicle.Id.CompareTo(cursor.Id) > 0))
                    : source.Where(vehicle =>
                        (!cursorIsActive && vehicle.IsActive) ||
                        (vehicle.IsActive == cursorIsActive && vehicle.Id.CompareTo(cursor.Id) > 0));
        }

        if (sortBy == "askingPrice")
        {
            return direction == "desc"
                ? source.Where(vehicle =>
                    vehicle.AskingPriceMinorUnits < cursor.AskingPriceMinorUnits ||
                    (vehicle.AskingPriceMinorUnits == cursor.AskingPriceMinorUnits &&
                     vehicle.Id.CompareTo(cursor.Id) > 0))
                : source.Where(vehicle =>
                    vehicle.AskingPriceMinorUnits > cursor.AskingPriceMinorUnits ||
                    (vehicle.AskingPriceMinorUnits == cursor.AskingPriceMinorUnits &&
                     vehicle.Id.CompareTo(cursor.Id) > 0));
        }

        var isUnknownAge = (Expression<Func<Vehicle, bool>>)(vehicle =>
            vehicle.ArrivalDate == null || vehicle.ArrivalDate > today);
        var cursorDate = cursor.ArrivalDate;
        var sameDate = cursorDate.HasValue
            ? (Expression<Func<Vehicle, bool>>)(vehicle => vehicle.ArrivalDate == cursorDate)
            : vehicle => vehicle.ArrivalDate == null;
        var primaryAscending = sortBy == "stockAgeDays"
            ? direction == "desc"
            : direction == "asc";
        var afterPrimary = cursorDate.HasValue
            ? primaryAscending
                ? (Expression<Func<Vehicle, bool>>)(vehicle => vehicle.ArrivalDate > cursorDate)
                : vehicle => vehicle.ArrivalDate < cursorDate
            : _ => false;
        var sameGroup = cursor.HasUnknownAge
            ? isUnknownAge
            : (Expression<Func<Vehicle, bool>>)(vehicle =>
                vehicle.ArrivalDate != null && vehicle.ArrivalDate <= today);
        var afterWithinGroup = afterPrimary.OrElse(
            sameDate.AndAlso(vehicle => vehicle.Id.CompareTo(cursor.Id) > 0));
        var afterSameGroup = sameGroup.AndAlso(afterWithinGroup);
        var afterUnknownGroup = !cursor.HasUnknownAge
            ? isUnknownAge
            : (Expression<Func<Vehicle, bool>>)(_ => false);

        return source.Where(afterUnknownGroup.OrElse(afterSameGroup));
    }

    private static IOrderedQueryable<Vehicle> ApplyOrdering(
        IQueryable<Vehicle> source,
        string sortBy,
        string direction,
        DateOnly today)
    {
        var descending = direction == "desc";
        Expression<Func<Vehicle, bool>> unknownArrivalDate =
            vehicle => vehicle.ArrivalDate == null || vehicle.ArrivalDate > today;
        return sortBy switch
        {
            "make" => descending
                ? source.OrderByDescending(vehicle => vehicle.Model.Make.NormalizedName).ThenBy(vehicle => vehicle.Id)
                : source.OrderBy(vehicle => vehicle.Model.Make.NormalizedName).ThenBy(vehicle => vehicle.Id),
            "vehicleType" => descending
                ? source.OrderByDescending(vehicle => vehicle.VehicleType.ToString()).ThenBy(vehicle => vehicle.Id)
                : source.OrderBy(vehicle => vehicle.VehicleType.ToString()).ThenBy(vehicle => vehicle.Id),
            "vin" => descending
                ? source.OrderByDescending(vehicle => vehicle.Vin).ThenBy(vehicle => vehicle.Id)
                : source.OrderBy(vehicle => vehicle.Vin).ThenBy(vehicle => vehicle.Id),
            "modelYear" => descending
                ? source.OrderByDescending(vehicle => vehicle.ModelYear).ThenBy(vehicle => vehicle.Id)
                : source.OrderBy(vehicle => vehicle.ModelYear).ThenBy(vehicle => vehicle.Id),
            "status" => descending
                ? source.OrderByDescending(vehicle => vehicle.IsActive).ThenBy(vehicle => vehicle.Id)
                : source.OrderBy(vehicle => vehicle.IsActive).ThenBy(vehicle => vehicle.Id),
            "stockAgeDays" => descending
                ? source.OrderBy(unknownArrivalDate).ThenBy(vehicle => vehicle.ArrivalDate).ThenBy(vehicle => vehicle.Id)
                : source.OrderBy(unknownArrivalDate).ThenByDescending(vehicle => vehicle.ArrivalDate).ThenBy(vehicle => vehicle.Id),
            "arrivalDate" => descending
                ? source.OrderBy(unknownArrivalDate).ThenByDescending(vehicle => vehicle.ArrivalDate).ThenBy(vehicle => vehicle.Id)
                : source.OrderBy(unknownArrivalDate).ThenBy(vehicle => vehicle.ArrivalDate).ThenBy(vehicle => vehicle.Id),
            "askingPrice" => descending
                ? source.OrderByDescending(vehicle => vehicle.AskingPriceMinorUnits).ThenBy(vehicle => vehicle.Id)
                : source.OrderBy(vehicle => vehicle.AskingPriceMinorUnits).ThenBy(vehicle => vehicle.Id),
            _ => throw new ArgumentOutOfRangeException(nameof(sortBy))
        };
    }
}

internal static class VehicleQueryExpressionExtensions
{
    public static Expression<Func<T, bool>> AndAlso<T>(
        this Expression<Func<T, bool>> left,
        Expression<Func<T, bool>> right) =>
        Combine(left, right, Expression.AndAlso);

    public static Expression<Func<T, bool>> OrElse<T>(
        this Expression<Func<T, bool>> left,
        Expression<Func<T, bool>> right) =>
        Combine(left, right, Expression.OrElse);

    private static Expression<Func<T, bool>> Combine<T>(
        Expression<Func<T, bool>> left,
        Expression<Func<T, bool>> right,
        Func<Expression, Expression, BinaryExpression> operation)
    {
        var parameter = Expression.Parameter(typeof(T));
        var leftBody = new ReplaceParameterVisitor(left.Parameters[0], parameter).Visit(left.Body)!;
        var rightBody = new ReplaceParameterVisitor(right.Parameters[0], parameter).Visit(right.Body)!;
        return Expression.Lambda<Func<T, bool>>(operation(leftBody, rightBody), parameter);
    }

    private sealed class ReplaceParameterVisitor(ParameterExpression source, ParameterExpression target)
        : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node) =>
            node == source ? target : base.VisitParameter(node);
    }
}
