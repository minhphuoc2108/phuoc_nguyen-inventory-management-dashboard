using System.ComponentModel.DataAnnotations;

namespace InventoryDashboard.Application.Features.Inventory.Queries;

public sealed class VehicleListQuery
{
    [StringLength(100)]
    public string? Search { get; init; }

    [StringLength(80)]
    public string? Make { get; init; }

    [StringLength(100)]
    public string? Model { get; init; }

    [RegularExpression(@"^\d{4}-\d{2}-\d{2}$")]
    public string? FromDate { get; init; }

    [RegularExpression(@"^\d{4}-\d{2}-\d{2}$")]
    public string? ToDate { get; init; }

    [Range(0, int.MaxValue)]
    public int? MinAgeDays { get; init; }

    [Range(0, int.MaxValue)]
    public int? MaxAgeDays { get; init; }

    [RegularExpression("^(active|inactive|all)$")]
    public string Status { get; init; } = "active";

    [RegularExpression("^(stockAgeDays|arrivalDate|askingPrice|make|vehicleType|vin|modelYear|status)$")]
    public string SortBy { get; init; } = "arrivalDate";

    [RegularExpression("^(asc|desc)$")]
    public string SortDirection { get; init; } = "desc";

    [Range(1, int.MaxValue)]
    public int Page { get; init; } = 1;

    [Range(1, 100)]
    public int PageSize { get; init; } = 50;

    [StringLength(2048)]
    public string? Cursor { get; init; }
}
