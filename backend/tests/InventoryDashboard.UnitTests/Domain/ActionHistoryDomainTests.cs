using InventoryDashboard.Domain.Actions;
using InventoryDashboard.Domain.Inventory;

namespace InventoryDashboard.UnitTests.Domain;

public sealed class ActionHistoryDomainTests
{
    private static readonly DateOnly Today = new(2026, 10, 9);
    private static readonly DateTime NowUtc = new(2026, 10, 9, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void First_action_requires_active_aging_stock()
    {
        var vehicle = CreateVehicle(Today.AddDays(-90));

        Assert.Throws<InvalidOperationException>(() =>
            vehicle.RecordAction("Price review", ActionStatus.Planned, null, null, "manager", null, NowUtc, Today));

        var agingVehicle = CreateVehicle(Today.AddDays(-91));
        var action = agingVehicle.RecordAction(
            "Price reduction planned",
            ActionStatus.Planned,
            null,
            null,
            "manager",
            null,
            NowUtc,
            Today);

        Assert.Same(action, Assert.Single(agingVehicle.ActionHistory));
    }

    [Fact]
    public void New_status_is_appended_without_mutating_prior_history()
    {
        var vehicle = CreateVehicle(Today.AddDays(-120));
        var first = vehicle.RecordAction(
            "Price reduction planned",
            ActionStatus.Planned,
            null,
            null,
            "manager",
            null,
            NowUtc,
            Today);

        vehicle.RecordAction(
            "Review campaign",
            ActionStatus.InProgress,
            "Second action",
            null,
            "manager",
            null,
            NowUtc.AddDays(1),
            Today);

        Assert.Equal(2, vehicle.ActionHistory.Count);
        Assert.Equal("Price reduction planned", first.ActionText);
        Assert.Equal(ActionStatus.Planned, first.Status);
        Assert.NotSame(first, vehicle.ActionHistory.Last());
    }

    private static Vehicle CreateVehicle(DateOnly arrivalDate) =>
        Vehicle.Create(
            Guid.NewGuid(),
            "1HGCM82633A004352",
            null,
            Model.Create(Make.Create("Honda"), "Accord"),
            VehicleType.Sedan,
            2026,
            arrivalDate,
            2_599_000,
            Today,
            NowUtc);
}
