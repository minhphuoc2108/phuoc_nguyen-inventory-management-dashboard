using InventoryDashboard.Application.Features.Inventory.Contracts;
using InventoryDashboard.Domain.Inventory;

namespace InventoryDashboard.Application.Features.Inventory;

public static class VehicleWriteValidator
{
    public static Dictionary<string, string[]> Validate(VehicleWriteRequest request, DateOnly localToday)
    {
        var errors = new Dictionary<string, string[]>();
        var vin = request.Vin?.Trim() ?? string.Empty;

        AddErrorIf(vin.Length != 17 ||
                   vin.Any(character => !char.IsAsciiLetterOrDigit(character) ||
                       "IOQ".Contains(char.ToUpperInvariant(character))),
            "vin", "VIN must be exactly 17 letters or digits and cannot contain I, O, or Q.", errors);
        AddErrorIf(string.IsNullOrWhiteSpace(request.Make) || request.Make.Trim().Length > 80,
            "make", "Make is required and must be at most 80 characters.", errors);
        AddErrorIf(string.IsNullOrWhiteSpace(request.Model) || request.Model.Trim().Length > 100,
            "model", "Model is required and must be at most 100 characters.", errors);
        AddErrorIf(!VehicleTypeParser.TryParse(request.VehicleType, out _),
            "vehicleType", "Vehicle type must be Sedan, SUV, Truck, Van, Coupe, Wagon, or Other.", errors);
        AddErrorIf(request.StockNumber?.Trim().Length > 40,
            "stockNumber", "Stock number must be at most 40 characters.", errors);
        AddErrorIf(request.ModelYear < 1886 || request.ModelYear > localToday.Year + 1,
            "modelYear", $"Model year must be between 1886 and {localToday.Year + 1}.", errors);
        AddErrorIf(request.ArrivalDate is null || request.ArrivalDate > localToday,
            "arrivalDate", "Arrival date is required and cannot be in the future.", errors);
        AddErrorIf(request.AskingPriceMinorUnits <= 0,
            "askingPriceMinorUnits", "Asking price must be greater than zero.", errors);
        return errors;
    }

    public static string NormalizeVin(string vin) => vin.Trim().ToUpperInvariant();

    private static void AddErrorIf(bool condition, string field, string message, IDictionary<string, string[]> errors)
    {
        if (condition)
        {
            errors[field] = [message];
        }
    }
}
