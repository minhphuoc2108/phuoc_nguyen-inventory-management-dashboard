namespace InventoryDashboard.Domain.Inventory;

public sealed class Make
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public required string Name { get; set; }
    public required string NormalizedName { get; set; }
    public ICollection<Model> Models { get; } = [];

    public static Make Create(string name, Guid? id = null)
    {
        var trimmed = name.Trim();
        if (trimmed.Length is < 1 or > 80)
        {
            throw new ArgumentOutOfRangeException(nameof(name), "Make must be between 1 and 80 characters after trimming.");
        }

        return new Make
        {
            Id = id ?? Guid.NewGuid(),
            Name = trimmed,
            NormalizedName = CatalogName.Normalize(trimmed)
        };
    }
}
