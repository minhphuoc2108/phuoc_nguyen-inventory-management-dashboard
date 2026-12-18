namespace InventoryDashboard.Domain.Inventory;

public sealed class Model
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid MakeId { get; set; }
    public required Make Make { get; set; }
    public required string Name { get; set; }
    public required string NormalizedName { get; set; }
    public ICollection<Vehicle> Vehicles { get; } = [];

    public static Model Create(Make make, string name, Guid? id = null)
    {
        var trimmed = name.Trim();
        if (trimmed.Length is < 1 or > 100)
        {
            throw new ArgumentOutOfRangeException(nameof(name), "Model must be between 1 and 100 characters after trimming.");
        }

        return new Model
        {
            Id = id ?? Guid.NewGuid(),
            Make = make,
            MakeId = make.Id,
            Name = trimmed,
            NormalizedName = CatalogName.Normalize(trimmed)
        };
    }
}
