using InventoryDashboard.Application.Features.Inventory.Contracts;

namespace InventoryDashboard.Application.Features.Inventory.Contracts;

public sealed record VehicleCsvRow(int RowNumber, VehicleWriteRequest Request);

public sealed record VehicleImportError(int RowNumber, string Field, string Code, string Message);

public sealed record VehicleCsvParseResult(
    IReadOnlyList<VehicleCsvRow> Rows,
    IReadOnlyList<VehicleImportError> Errors);

public sealed record VehicleImportResult(int ImportedCount);
