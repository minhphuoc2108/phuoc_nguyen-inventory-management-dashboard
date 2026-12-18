using InventoryDashboard.Domain.Inventory;

namespace InventoryDashboard.UnitTests.Domain;

public sealed class VehicleDomainTests
{
    private static readonly DateOnly Today = new(2026, 10, 9);
    private static readonly DateTime NowUtc = new(2026, 10, 9, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Create_normalizes_vin_and_optional_stock_number()
    {
        var vehicle = Vehicle.Create(
            Guid.NewGuid(),
            " 1hgcm82633a004352 ",
            " STOCK-1 ",
            Model.Create(Make.Create("Honda"), "Accord"),
            VehicleType.Sedan,
            2026,
            Today,
            2_599_000,
            Today,
            NowUtc);

        Assert.Equal("1HGCM82633A004352", vehicle.Vin);
        Assert.Equal("STOCK-1", vehicle.StockNumber);
        Assert.True(vehicle.IsActive);
        Assert.Equal(NowUtc, vehicle.CreatedAtUtc);
    }

    [Theory]
    [InlineData("1HGCM82633A00I352")]
    [InlineData("too-short")]
    public void Create_rejects_invalid_vin(string vin)
    {
        Assert.Throws<ArgumentException>(() => CreateVehicle(vin: vin));
    }

    [Fact]
    public void Create_rejects_invalid_model_year_future_arrival_and_nonpositive_price()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => CreateVehicle(modelYear: 1885));
        Assert.Throws<ArgumentOutOfRangeException>(() => CreateVehicle(arrivalDate: Today.AddDays(1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => CreateVehicle(price: 0));
    }

    [Fact]
    public void Update_changes_vehicle_details_and_deactivation_is_one_way_and_idempotent()
    {
        var vehicle = CreateVehicle();
        var replacementModel = Model.Create(Make.Create("Ford"), "Mustang");

        vehicle.Update(
            "1ftfw1e50nfa00001",
            " NEW-1 ",
            replacementModel,
            VehicleType.Coupe,
            2025,
            Today.AddDays(-1),
            3_100_000,
            Today,
            NowUtc.AddMinutes(1));

        Assert.Equal("1FTFW1E50NFA00001", vehicle.Vin);
        Assert.Equal("NEW-1", vehicle.StockNumber);
        Assert.Equal(replacementModel.Id, vehicle.ModelId);
        Assert.Equal(VehicleType.Coupe, vehicle.VehicleType);
        Assert.Equal(3_100_000, vehicle.AskingPriceMinorUnits);

        vehicle.Deactivate(NowUtc.AddMinutes(2));
        vehicle.Deactivate(NowUtc.AddMinutes(3));

        Assert.False(vehicle.IsActive);
        Assert.Equal(NowUtc.AddMinutes(2), vehicle.UpdatedAtUtc);
    }

    private static Vehicle CreateVehicle(
        string vin = "1HGCM82633A004352",
        int modelYear = 2026,
        DateOnly? arrivalDate = null,
        long price = 2_599_000) =>
        Vehicle.Create(
            Guid.NewGuid(),
            vin,
            null,
            Model.Create(Make.Create("Honda"), "Accord"),
            VehicleType.Sedan,
            modelYear,
            arrivalDate ?? Today,
            price,
            Today,
            NowUtc);
}
