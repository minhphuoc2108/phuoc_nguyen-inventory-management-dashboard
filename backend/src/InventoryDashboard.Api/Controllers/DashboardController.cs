using System.ComponentModel.DataAnnotations;
using InventoryDashboard.Api.Authentication;
using InventoryDashboard.Application.Dashboard;
using InventoryDashboard.Application.Features.Dashboard.Contracts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace InventoryDashboard.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/v1/dealerships/{dealershipId:guid}/inventory")]
[Route("api/v1/dashboard")]
public sealed class DashboardController(DashboardService dashboardService) : ControllerBase
{
    [HttpGet("summary")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> Summary(Guid? dealershipId, CancellationToken cancellationToken)
    {
        if (!User.TryResolveDealership(dealershipId, out var authorizedDealershipId))
        {
            return Forbid();
        }

        return Ok(await dashboardService.GetSummaryAsync(authorizedDealershipId, cancellationToken));
    }

    [HttpGet("action-priorities")]
    [ProducesResponseType<ActionPriorityListDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> ActionPriorities(
        [FromRoute] Guid? dealershipId,
        [FromQuery, Range(3, 5)] int limit = 5,
        CancellationToken cancellationToken = default)
    {
        if (!User.TryResolveDealership(dealershipId, out var authorizedDealershipId))
        {
            return Forbid();
        }

        return Ok(await dashboardService.GetActionPrioritiesAsync(
            authorizedDealershipId,
            limit,
            cancellationToken));
    }
}
