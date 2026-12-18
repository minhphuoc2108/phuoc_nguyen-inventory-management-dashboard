using InventoryDashboard.Domain.Inventory;

namespace InventoryDashboard.UnitTests.Domain;

public sealed class VehicleAgingTests
{
    private static readonly DateOnly Today = new(2026, 10, 9);

    [Theory]
    [InlineData(90, false)]
    [InlineData(91, true)]
    public void Aging_threshold_is_strictly_greater_than_ninety_days(int age, bool expected)
    {
        Assert.Equal(expected, InventoryAgeCalculator.IsAging(Today.AddDays(-age), true, Today));
    }

    [Fact]
    public void Missing_or_future_arrival_date_has_unknown_age()
    {
        Assert.Null(InventoryAgeCalculator.GetAgeInDays(null, Today));
        Assert.Null(InventoryAgeCalculator.GetAgeInDays(Today.AddDays(1), Today));
    }

    [Fact]
    public void Inactive_vehicle_is_not_aging_even_when_arrival_is_old()
    {
        Assert.False(InventoryAgeCalculator.IsAging(Today.AddDays(-120), false, Today));
    }
}
