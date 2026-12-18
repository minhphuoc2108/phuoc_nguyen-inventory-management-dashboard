using InventoryDashboard.Application.Features.Inventory;
using InventoryDashboard.Application.Features.Inventory.Contracts;
using InventoryDashboard.Domain.Inventory;

namespace InventoryDashboard.ApplicationTests.Features.Inventory;

public sealed class VehicleValidationTests
{
    private static readonly DateOnly Today = new(2026, 10, 9);

    [Fact]
    public void NormalizeVin_trims_and_uppercases()
    {
        Assert.Equal("1HGCM82633A004352", VehicleWriteValidator.NormalizeVin(" 1hgcm82633a004352 "));
    }

    [Fact]
    public void Valid_vehicle_request_has_no_validation_errors()
    {
        var errors = VehicleWriteValidator.Validate(ValidRequest(), Today);

        Assert.Empty(errors);
    }

    [Theory]
    [InlineData("Sedan")]
    [InlineData("SUV")]
    [InlineData("Truck")]
    [InlineData("Van")]
    [InlineData("Coupe")]
    [InlineData("Wagon")]
    [InlineData("Other")]
    public void Supported_vehicle_types_are_valid_and_canonicalized(string vehicleType)
    {
        var errors = VehicleWriteValidator.Validate(ValidRequest(vehicleType: vehicleType.ToLowerInvariant()), Today);

        Assert.Empty(errors);
        Assert.True(VehicleTypeParser.TryParse(vehicleType, out var parsed));
        Assert.Equal(vehicleType, parsed.ToString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("Motorcycle")]
    [InlineData("Mini Van")]
    public void Unsupported_vehicle_types_are_rejected(string vehicleType)
    {
        var errors = VehicleWriteValidator.Validate(ValidRequest(vehicleType: vehicleType), Today);

        Assert.Contains("vehicleType", errors.Keys);
    }

    [Theory]
    [InlineData("short")]
    [InlineData("1HGCM82633A00I352")]
    [InlineData("1HGCM82633A00O352")]
    [InlineData("1HGCM82633A00Q352")]
    [InlineData("1HGCM82633A00_352")]
    public void Invalid_vin_is_rejected(string vin)
    {
        var errors = VehicleWriteValidator.Validate(ValidRequest(vin: vin), Today);

        Assert.Contains("vin", errors.Keys);
    }

    [Fact]
    public void Required_fields_future_date_invalid_model_year_and_non_positive_price_are_rejected()
    {
        var errors = VehicleWriteValidator.Validate(new VehicleWriteRequest
        {
            Vin = "1HGCM82633A004352",
            Make = " ",
            Model = new string('M', 101),
            ModelYear = 2028,
            ArrivalDate = Today.AddDays(1),
            AskingPriceMinorUnits = 0
        }, Today);

        Assert.Contains("make", errors.Keys);
        Assert.Contains("model", errors.Keys);
        Assert.Contains("modelYear", errors.Keys);
        Assert.Contains("arrivalDate", errors.Keys);
        Assert.Contains("askingPriceMinorUnits", errors.Keys);
    }

    [Fact]
    public void Current_and_next_model_year_and_optional_stock_number_are_valid()
    {
        var errors = VehicleWriteValidator.Validate(
            ValidRequest(modelYear: Today.Year + 1, stockNumber: null),
            Today);

        Assert.Empty(errors);
    }

    private static VehicleWriteRequest ValidRequest(
        string vin = "1HGCM82633A004352",
        string? stockNumber = "HND-001",
        string make = "Honda",
        string model = "Accord",
        string vehicleType = "Sedan",
        int modelYear = 2026,
        DateOnly? arrivalDate = null,
        long askingPriceMinorUnits = 2_599_000) => new()
    {
        Vin = vin,
        StockNumber = stockNumber,
        Make = make,
        Model = model,
        VehicleType = vehicleType,
        ModelYear = modelYear,
        ArrivalDate = arrivalDate ?? Today,
        AskingPriceMinorUnits = askingPriceMinorUnits
    };
}
