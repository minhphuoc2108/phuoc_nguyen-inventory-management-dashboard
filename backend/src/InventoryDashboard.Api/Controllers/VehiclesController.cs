using InventoryDashboard.Api.Authentication;
using InventoryDashboard.Api.Diagnostics;
using InventoryDashboard.Application.Features.Inventory.Contracts;
using System.Diagnostics;
using InventoryDashboard.Application.Features.Inventory.Queries;
using InventoryDashboard.Application.Inventory;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace InventoryDashboard.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/v1/dealerships/{dealershipId:guid}/vehicles")]
[Route("api/v1/vehicles")]
public sealed class VehiclesController(
    InventoryService inventoryService,
    VehicleImportService importService,
    ILogger<VehiclesController> logger) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> List(
        [FromRoute] Guid? dealershipId,
        [FromQuery] VehicleListQuery query,
        CancellationToken cancellationToken)
    {
        if (!User.TryResolveDealership(dealershipId, out var authorizedDealershipId))
        {
            return Forbid();
        }

        var errors = VehicleListQueryValidator.Validate(query);
        if (errors.Count > 0)
        {
            return BadRequest(new ValidationProblemDetails(new Dictionary<string, string[]>(errors)));
        }

        return Ok(await inventoryService.ListAsync(authorizedDealershipId, query, cancellationToken));
    }

    [HttpGet("~/api/v1/catalog/makes")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<IActionResult> ListMakes(CancellationToken cancellationToken) =>
        Ok(await inventoryService.ListMakesAsync(cancellationToken));

    [HttpGet("~/api/v1/catalog/makes/{makeId:guid}/models")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> ListModels(Guid makeId, CancellationToken cancellationToken)
    {
        var models = await inventoryService.ListModelsAsync(makeId, cancellationToken);
        return models is null ? NotFound() : Ok(models);
    }

    [HttpGet("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Get(
        [FromRoute] Guid? dealershipId,
        Guid id,
        CancellationToken cancellationToken)
    {
        if (!User.TryResolveDealership(dealershipId, out var authorizedDealershipId))
        {
            return Forbid();
        }

        return Ok(await inventoryService.GetAsync(authorizedDealershipId, id, cancellationToken));
    }

    [HttpPost]
    [ProducesResponseType(StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Create(
        [FromRoute] Guid? dealershipId,
        [FromBody] VehicleWriteRequest request,
        CancellationToken cancellationToken)
    {
        if (!User.TryResolveDealership(dealershipId, out var authorizedDealershipId))
        {
            return Forbid();
        }

        var vehicle = await inventoryService.CreateAsync(authorizedDealershipId, request, cancellationToken);
        return CreatedAtAction(nameof(Get), new { dealershipId = authorizedDealershipId, id = vehicle.Id }, vehicle);
    }

    [HttpPut("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Update(
        [FromRoute] Guid? dealershipId,
        Guid id,
        [FromBody] VehicleWriteRequest request,
        CancellationToken cancellationToken)
    {
        if (!User.TryResolveDealership(dealershipId, out var authorizedDealershipId))
        {
            return Forbid();
        }

        return Ok(await inventoryService.UpdateAsync(authorizedDealershipId, id, request, cancellationToken));
    }

    [HttpDelete("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Deactivate(
        [FromRoute] Guid? dealershipId,
        Guid id,
        CancellationToken cancellationToken)
    {
        if (!User.TryResolveDealership(dealershipId, out var authorizedDealershipId))
        {
            return Forbid();
        }

        await inventoryService.DeactivateAsync(authorizedDealershipId, id, cancellationToken);
        return NoContent();
    }

    [HttpPost("import")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(VehicleImportService.MaximumFileBytes + 64 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = VehicleImportService.MaximumFileBytes + 64 * 1024)]
    [ProducesResponseType<VehicleImportResult>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status413PayloadTooLarge)]
    public async Task<IActionResult> Import(
        [FromRoute] Guid? dealershipId,
        [FromForm] IFormFile? file,
        CancellationToken cancellationToken)
    {
        if (!User.TryResolveDealership(dealershipId, out var authorizedDealershipId))
        {
            return Forbid();
        }

        if (file is null || file.Length == 0)
        {
            return ImportProblem(
                StatusCodes.Status400BadRequest,
                "empty_file",
                "A non-empty CSV file is required.",
                [new VehicleImportError(0, "file", "empty_file", "Choose a non-empty CSV file.")]);
        }

        if (file.Length > VehicleImportService.MaximumFileBytes)
        {
            return ImportProblem(
                StatusCodes.Status413PayloadTooLarge,
                "upload_too_large",
                $"CSV files may not exceed {VehicleImportService.MaximumFileBytes} bytes.",
                [new VehicleImportError(0, "file", "upload_too_large", "The uploaded file exceeds the 5 MiB limit.")]);
        }

        await using var stream = file.OpenReadStream();
        var result = await importService.ImportAsync(authorizedDealershipId, stream, cancellationToken);
        logger.LogInformation(
            "Inventory import completed for dealership {DealershipId} with {ImportedCount} vehicles; correlationId={CorrelationId}",
            authorizedDealershipId,
            result.ImportedCount,
            CorrelationIdMiddleware.GetOrCreate(HttpContext));
        return Ok(result);
    }

    [HttpGet("~/api/v1/dealerships/{dealershipId:guid}/inventory/aging")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public Task<IActionResult> Aging(Guid dealershipId, CancellationToken cancellationToken)
    {
        if (!User.CanAccessDealership(dealershipId))
        {
            return Task.FromResult<IActionResult>(Forbid());
        }

        return List(
            dealershipId,
            new VehicleListQuery
            {
                MinAgeDays = 91,
                Status = "active",
                SortBy = "stockAgeDays",
                SortDirection = "desc"
            },
            cancellationToken);
    }

    private ObjectResult ImportProblem(
        int statusCode,
        string code,
        string title,
        IReadOnlyList<VehicleImportError> errors)
    {
        var problem = new ProblemDetails
        {
            Status = statusCode,
            Title = title,
            Instance = HttpContext.Request.Path
        };
        problem.Extensions["code"] = code;  
        problem.Extensions["importErrors"] = errors;
        problem.Extensions["correlationId"] = HttpContext.Response.Headers["X-Correlation-ID"].ToString();
        problem.Extensions["traceId"] = Activity.Current?.TraceId.ToString()
            ?? HttpContext.Response.Headers["X-Trace-ID"].ToString();
        return new ObjectResult(problem)
        {
            StatusCode = statusCode,
            ContentTypes = { "application/problem+json" }
        };
    }

}
