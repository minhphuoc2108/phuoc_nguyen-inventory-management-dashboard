using InventoryDashboard.Application.Features.Inventory.Contracts;

namespace InventoryDashboard.Application.Features.Dashboard.Contracts;

public sealed record ActionPriorityListDto(
    int TotalEligibleCount,
    IReadOnlyList<VehicleDto> Items);
