using System.ComponentModel.DataAnnotations;
using InventoryDashboard.Api.Authentication;
using InventoryDashboard.Api.Diagnostics;
using InventoryDashboard.Application.Features.Actions.Contracts;
using InventoryDashboard.Application.Actions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace InventoryDashboard.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/v1/dealerships/{dealershipId:guid}/vehicles/{vehicleId:guid}/actions")]
[Route("api/v1/vehicles/{vehicleId:guid}/actions")]
public sealed class ActionsController(
    ActionService actionService,
    ILogger<ActionsController> logger) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetHistory(
        Guid? dealershipId,
        Guid vehicleId,
        CancellationToken cancellationToken)
    {
        if (!User.TryResolveDealership(dealershipId, out var authorizedDealershipId))
        {
            return Forbid();
        }

        return Ok(await actionService.GetHistoryAsync(authorizedDealershipId, vehicleId, cancellationToken));
    }

    [HttpPost]
    [ProducesResponseType(StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Append(
        Guid? dealershipId,
        Guid vehicleId,
        [FromHeader(Name = "Idempotency-Key"), StringLength(128)] string? idempotencyKey,
        [FromBody] ActionWriteRequest request,
        CancellationToken cancellationToken)
    {
        if (!User.TryResolveDealership(dealershipId, out var authorizedDealershipId))
        {
            return Forbid();
        }

        var entry = await actionService.AppendAsync(
            authorizedDealershipId,
            vehicleId,
            User.Identity?.Name ?? throw new InvalidOperationException("Authenticated manager identity is missing."),
            idempotencyKey,
            request,
            cancellationToken);
        logger.LogInformation(
            "Vehicle action {ActionId} recorded for dealership {DealershipId}, vehicle {VehicleId}, status {ActionStatus}; correlationId={CorrelationId}",
            entry.Id,
            authorizedDealershipId,
            vehicleId,
            entry.Status,
            CorrelationIdMiddleware.GetOrCreate(HttpContext));
        return StatusCode(StatusCodes.Status201Created, entry);
    }
}
