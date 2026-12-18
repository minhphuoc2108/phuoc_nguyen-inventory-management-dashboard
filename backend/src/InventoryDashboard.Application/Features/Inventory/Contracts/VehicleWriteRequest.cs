using System.ComponentModel.DataAnnotations;

namespace InventoryDashboard.Application.Features.Inventory.Contracts;

public sealed class VehicleWriteRequest
{
    [Required]
    [RegularExpression("^[A-HJ-NPR-Za-hj-npr-z0-9]{17}$")]
    public string Vin { get; init; } = string.Empty;

    [StringLength(40)]
    public string? StockNumber { get; init; }

    [Required]
    [StringLength(80, MinimumLength = 1)]
    public string Make { get; init; } = string.Empty;

    [Required]
    [StringLength(100, MinimumLength = 1)]
    public string Model { get; init; } = string.Empty;

    [Required]
    public string VehicleType { get; init; } = string.Empty;

    [Range(1886, 9999)]
    public int ModelYear { get; init; }

    [Required]
    public DateOnly? ArrivalDate { get; init; }

    [Range(1, long.MaxValue)]
    public long AskingPriceMinorUnits { get; init; }
}
