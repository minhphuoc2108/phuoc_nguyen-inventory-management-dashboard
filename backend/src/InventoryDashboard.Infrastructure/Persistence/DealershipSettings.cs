namespace InventoryDashboard.Infrastructure.Persistence;

public sealed class DealershipSettings
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string TimeZoneId { get; set; } = string.Empty;
    public string CurrencyCode { get; set; } = string.Empty;
}
