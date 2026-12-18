using InventoryDashboard.Application.Features.Inventory.Queries;

namespace InventoryDashboard.ApplicationTests.Inventory;

public sealed class VehicleListQueryValidatorTests
{
    [Fact]
    public void Valid_query_with_filters_and_matching_cursor_is_accepted()
    {
        var cursor = new VehicleCursor(
            "arrivalDate",
            "desc",
            Guid.NewGuid(),
            new DateOnly(2026, 10, 1),
            2_500_000,
            false).Encode();
        var query = new VehicleListQuery
        {
            FromDate = "2026-09-01",
            ToDate = "2026-10-01",
            MinAgeDays = 30,
            MaxAgeDays = 90,
            Cursor = cursor,
            SortBy = "arrivalDate",
            SortDirection = "desc"
        };

        Assert.Empty(VehicleListQueryValidator.Validate(query));
    }

    [Theory]
    [InlineData("2026-1-2", null, 1, 50, null)]
    [InlineData("2026-10-02", "2026-10-01", 1, 50, null)]
    [InlineData(null, null, 91, 90, null)]
    [InlineData(null, null, 1, 50, "not-a-cursor")]
    [InlineData(null, null, 1, 50, "mismatched-cursor")]
    public void Invalid_query_values_return_the_query_validation_error(
        string? fromDate,
        string? toDate,
        int minAgeDays,
        int maxAgeDays,
        string? cursorValue)
    {
        var cursor = cursorValue == "mismatched-cursor"
            ? new VehicleCursor(
                "askingPrice",
                "asc",
                Guid.NewGuid(),
                null,
                2_500_000,
                false).Encode()
            : cursorValue;
        var query = new VehicleListQuery
        {
            FromDate = fromDate,
            ToDate = toDate,
            MinAgeDays = minAgeDays,
            MaxAgeDays = maxAgeDays,
            Cursor = cursor
        };

        var errors = VehicleListQueryValidator.Validate(query);

        Assert.Contains("query", errors.Keys);
    }

    [Theory]
    [InlineData(0, 50)]
    [InlineData(1, 101)]
    [InlineData(0, 101)]
    public void Invalid_page_bounds_are_rejected(int page, int pageSize)
    {
        var errors = VehicleListQueryValidator.Validate(new VehicleListQuery
        {
            Page = page,
            PageSize = pageSize
        });

        Assert.Contains("query", errors.Keys);
    }
}
