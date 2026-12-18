namespace InventoryDashboard.Application.Features.Inventory.Contracts;

public sealed record VehiclePageDto(
    IReadOnlyList<VehicleDto> Items,
    int Page,
    int PageSize,
    int TotalCount,
    string? NextCursor);
