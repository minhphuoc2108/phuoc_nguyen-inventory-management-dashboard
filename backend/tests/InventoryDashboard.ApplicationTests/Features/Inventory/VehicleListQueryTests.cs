using InventoryDashboard.Application.Features.Inventory.Queries;

namespace InventoryDashboard.ApplicationTests.Features.Inventory;

public sealed class VehicleListQueryTests
{
    [Fact]
    public void Cursor_round_trips_sort_position_and_rejects_malformed_values()
    {
        var expected = new VehicleCursor(
            "arrivalDate",
            "desc",
            Guid.NewGuid(),
            new DateOnly(2026, 10, 1),
            2_500_000,
            false);

        Assert.True(VehicleCursor.TryDecode(expected.Encode(), out var actual));
        Assert.Equal(expected, actual);
        Assert.False(VehicleCursor.TryDecode("not-a-cursor", out _));
        Assert.False(VehicleCursor.TryDecode(new string('a', 2049), out _));
    }
}
