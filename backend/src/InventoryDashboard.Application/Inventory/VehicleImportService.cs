using InventoryDashboard.Application.Abstractions;
using InventoryDashboard.Application.Features.Inventory.Contracts;
using InventoryDashboard.Application.Features.Inventory;
using InventoryDashboard.Domain.Inventory;

namespace InventoryDashboard.Application.Inventory;

public sealed class VehicleImportService(
    IVehicleCsvParser parser,
    IInventoryImportStore store,
    TimeProvider timeProvider)
{
    public const int MaximumFileBytes = 5 * 1024 * 1024;
    public const int MaximumDataRows = 1_000;

    public Task<VehicleImportResult> ImportAsync(
        Guid dealershipId,
        Stream input,
        CancellationToken cancellationToken) =>
        ImportCoreAsync(dealershipId, input, cancellationToken);

    private async Task<VehicleImportResult> ImportCoreAsync(
        Guid dealershipId,
        Stream input,
        CancellationToken cancellationToken)
    {
        if (input.CanSeek && input.Length > MaximumFileBytes)
        {
            throw ApplicationFailure.Import(
                ApplicationFailureKind.PayloadTooLarge,
                "upload_too_large",
                $"CSV files may not exceed {MaximumFileBytes} bytes.",
                [new VehicleImportError(0, "file", "upload_too_large", "The uploaded file exceeds the 5 MiB limit.")]);
        }

        var dealership = await store.GetDealershipAsync(dealershipId, cancellationToken)
            ?? throw ApplicationFailure.NotFound("dealership_not_found", "The dealership was not found.");
        var parsed = await parser.ParseAsync(input, dealership.CurrencyCode, cancellationToken);
        if (parsed.Errors.Count > 0)
        {
            var tooManyRows = parsed.Errors.Any(error => error.Code == "too_many_rows");
            throw ApplicationFailure.Import(
                tooManyRows ? ApplicationFailureKind.PayloadTooLarge : ApplicationFailureKind.Validation,
                tooManyRows ? "import_limit_exceeded" : "invalid_csv",
                "The CSV import was rejected. Correct the reported rows and try again.",
                parsed.Errors);
        }

        var timeZone = TimeZoneInfo.FindSystemTimeZoneById(dealership.TimeZoneId);
        var localToday = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(timeProvider.GetUtcNow(), timeZone).DateTime);
        var errors = new List<VehicleImportError>();
        foreach (var row in parsed.Rows)
        {
            var rowErrors = VehicleWriteValidator.Validate(row.Request, localToday);
            errors.AddRange(rowErrors.SelectMany(error => error.Value.Select(message =>
                new VehicleImportError(row.RowNumber, ToCsvField(error.Key), "invalid_value", message))));
        }

        var duplicateRows = parsed.Rows
            .GroupBy(row => VehicleWriteValidator.NormalizeVin(row.Request.Vin), StringComparer.Ordinal)
            .Where(group => group.Count() > 1);
        foreach (var duplicate in duplicateRows)
        {
            foreach (var row in duplicate)
            {
                errors.Add(new VehicleImportError(
                    row.RowNumber,
                    "VIN",
                    "duplicate_vin",
                    "This VIN appears more than once in the uploaded file."));
            }
        }

        if (errors.Count > 0)
        {
            throw ApplicationFailure.Import(
                ApplicationFailureKind.Validation,
                "invalid_csv_rows",
                "The CSV import was rejected. Correct the reported rows and try again.",
                errors);
        }

        var normalizedVins = parsed.Rows
            .Select(row => VehicleWriteValidator.NormalizeVin(row.Request.Vin))
            .ToArray();
        var existingVins = await store.FindExistingVinsAsync(dealershipId, normalizedVins, cancellationToken);
        var existingSet = existingVins.ToHashSet(StringComparer.Ordinal);
        var conflicts = parsed.Rows
            .Where(row => existingSet.Contains(VehicleWriteValidator.NormalizeVin(row.Request.Vin)))
            .Select(row => new VehicleImportError(
                row.RowNumber,
                "VIN",
                "duplicate_vin",
                "This VIN already exists in dealership inventory, including inactive vehicles."))
            .ToArray();
        if (conflicts.Length > 0)
        {
            throw ApplicationFailure.Import(
                ApplicationFailureKind.Conflict,
                "duplicate_vin",
                "One or more VINs already exist in dealership inventory.",
                conflicts);
        }

        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        var vehicles = new List<Vehicle>(parsed.Rows.Count);
        foreach (var row in parsed.Rows)
        {
            _ = VehicleTypeParser.TryParse(row.Request.VehicleType, out var vehicleType);
            var model = await store.ResolveModelAsync(row.Request.Make, row.Request.Model, cancellationToken);
            vehicles.Add(Vehicle.Create(
                dealershipId,
                row.Request.Vin,
                row.Request.StockNumber,
                model,
                vehicleType,
                row.Request.ModelYear,
                row.Request.ArrivalDate,
                row.Request.AskingPriceMinorUnits,
                localToday,
                nowUtc));
        }

        var racedVins = await store.SaveAtomicallyAsync(dealershipId, vehicles, cancellationToken);
        if (racedVins.Count > 0)
        {
            var racedSet = racedVins.ToHashSet(StringComparer.Ordinal);
            var racedRows = parsed.Rows
                .Where(row => racedSet.Contains(VehicleWriteValidator.NormalizeVin(row.Request.Vin)))
                .Select(row => new VehicleImportError(
                    row.RowNumber,
                    "VIN",
                    "duplicate_vin",
                    "This VIN was added by another request during import."))
                .ToArray();
            if (racedRows.Length == 0)
            {
                throw new InvalidOperationException("The import store reported VIN conflicts that do not match the imported rows.");
            }

            throw ApplicationFailure.Import(
                ApplicationFailureKind.Conflict,
                "duplicate_vin",
                "A VIN conflict prevented the entire CSV import.",
                racedRows);
        }

        return new VehicleImportResult(vehicles.Count);
    }

    private static string ToCsvField(string field) => field switch
    {
        "vin" => "VIN",
        "stockNumber" => "StockNumber",
        "make" => "Make",
        "model" => "Model",
        "vehicleType" => "VehicleType",
        "modelYear" => "ModelYear",
        "arrivalDate" => "ArrivalDate",
        "askingPriceMinorUnits" => "AskingPrice",
        _ => field
    };
}
