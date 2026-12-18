namespace InventoryDashboard.Domain.Inventory;

public static class CatalogName
{
    public static string Normalize(string name) => name.Trim().ToUpperInvariant();
}
