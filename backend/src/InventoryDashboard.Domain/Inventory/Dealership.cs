namespace InventoryDashboard.Domain.Inventory;

public sealed class Dealership
{
    public Guid Id { get; set; }
    public required string Name { get; set; }
    public required string TimeZoneId { get; set; }
    public required string CurrencyCode { get; set; }
    public ICollection<Vehicle> Vehicles { get; } = [];
}
