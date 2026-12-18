namespace InventoryDashboard.Domain.Inventory;

public enum VehicleType
{
    Sedan,
    SUV,
    Truck,
    Van,
    Coupe,
    Wagon,
    Other
}

public static class VehicleTypeParser
{
    public static bool TryParse(string? value, out VehicleType vehicleType)
    {
        if (Enum.TryParse(value?.Trim(), ignoreCase: true, out vehicleType) &&
            Enum.IsDefined(vehicleType))
        {
            return true;
        }

        vehicleType = default;
        return false;
    }
}
