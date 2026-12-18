using System.Globalization;

namespace InventoryDashboard.Application.Features.Inventory.Queries;

public static class VehicleListQueryValidator
{
    private static readonly IReadOnlyDictionary<string, string[]> InvalidQuery = new Dictionary<string, string[]>
    {
        ["query"] = ["One or more query parameters are outside the supported range or value set."]
    };

    public static IReadOnlyDictionary<string, string[]> Validate(VehicleListQuery query)
    {
        VehicleCursor? cursor = null;
        var validCursor = query.Cursor is null;
        if (query.Cursor is not null &&
            VehicleCursor.TryDecode(query.Cursor, out cursor) &&
            cursor is not null)
        {
            validCursor = cursor.SortBy == query.SortBy &&
                cursor.SortDirection == query.SortDirection &&
                cursor.HasRequiredSortValue;
        }
        var validDates = IsIsoDate(query.FromDate) &&
            IsIsoDate(query.ToDate) &&
            (query.FromDate is null ||
             query.ToDate is null ||
             !DateOnly.TryParseExact(
                 query.FromDate,
                 "yyyy-MM-dd",
                 CultureInfo.InvariantCulture,
                 DateTimeStyles.None,
                 out var fromDate) ||
             !DateOnly.TryParseExact(
                 query.ToDate,
                 "yyyy-MM-dd",
                 CultureInfo.InvariantCulture,
                 DateTimeStyles.None,
                 out var toDate) ||
             fromDate <= toDate);

        if (query.Page < 1 ||
            (long)(query.Page - 1) * query.PageSize > int.MaxValue ||
            query.PageSize is < 1 or > 100 ||
            query.MinAgeDays is < 0 ||
            query.MaxAgeDays is < 0 ||
            query.Search?.Length > 100 ||
            query.Make?.Length > 80 ||
            query.Model?.Length > 100 ||
            query.Model is not null && query.Make is null ||
            !validDates ||
            query.MinAgeDays.HasValue && query.MaxAgeDays.HasValue && query.MinAgeDays > query.MaxAgeDays ||
            query.Status is not ("active" or "inactive" or "all") ||
            query.SortBy is not ("stockAgeDays" or "arrivalDate" or "askingPrice" or "make" or
                "vehicleType" or "vin" or "modelYear" or "status") ||
            query.SortDirection is not ("asc" or "desc") ||
            !validCursor)
        {
            return InvalidQuery;
        }

        return new Dictionary<string, string[]>();
    }

    private static bool IsIsoDate(string? value) =>
        value is null ||
        DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);
}
