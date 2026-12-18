using InventoryDashboard.Application.Abstractions;
using InventoryDashboard.Application.Features.Dashboard.Contracts;
using InventoryDashboard.Application.Features.Inventory.Contracts;
using InventoryDashboard.Application.Features.Inventory.Queries;
using InventoryDashboard.Infrastructure.Workflows;

namespace InventoryDashboard.Infrastructure.Persistence.Adapters;

public sealed class EfInventoryOperations(
    InventorySearch vehicleList,
    MakeCatalog makes,
    ModelCatalog models,
    DashboardSummaryReader dashboard) :
    IInventoryOperations,
    IDashboardOperations
{
    public Task<VehiclePageDto> ListAsync(
        Guid dealershipId,
        VehicleListQuery query,
        CancellationToken cancellationToken) =>
        vehicleList.SearchAsync(dealershipId, query, cancellationToken);

    public Task<IReadOnlyList<MakeOptionDto>> ListMakesAsync(CancellationToken cancellationToken) =>
        makes.ListAsync(cancellationToken);

    public Task<IReadOnlyList<ModelOptionDto>?> ListModelsAsync(
        Guid makeId,
        CancellationToken cancellationToken) =>
        models.ListAsync(makeId, cancellationToken);

    public Task<DashboardSummaryDto> GetSummaryAsync(Guid dealershipId, CancellationToken cancellationToken) =>
        dashboard.GetSummaryAsync(dealershipId, cancellationToken);

    public Task<ActionPriorityListDto> GetActionPrioritiesAsync(
        Guid dealershipId,
        int limit,
        CancellationToken cancellationToken) =>
        dashboard.GetActionPrioritiesAsync(dealershipId, limit, cancellationToken);
}
