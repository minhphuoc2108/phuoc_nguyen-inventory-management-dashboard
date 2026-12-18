using InventoryDashboard.Application.Abstractions;
using InventoryDashboard.Application.Features.Dashboard.Contracts;

namespace InventoryDashboard.Application.Dashboard;

public sealed class DashboardService(IDashboardOperations operations)
{
    public Task<DashboardSummaryDto> GetSummaryAsync(Guid dealershipId, CancellationToken cancellationToken) =>
        operations.GetSummaryAsync(dealershipId, cancellationToken);

    public Task<ActionPriorityListDto> GetActionPrioritiesAsync(
        Guid dealershipId,
        int limit,
        CancellationToken cancellationToken)
    {
        if (limit is < 3 or > 5)
        {
            throw ApplicationFailure.Validation(new Dictionary<string, string[]>
            {
                ["limit"] = ["The action-priority limit must be between 3 and 5."]
            });
        }

        return operations.GetActionPrioritiesAsync(dealershipId, limit, cancellationToken);
    }
}
