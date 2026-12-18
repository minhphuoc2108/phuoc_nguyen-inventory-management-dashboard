using System.Globalization;
using System.Text;
using CsvHelper;
using CsvHelper.Configuration;
using InventoryDashboard.Application.Features.Inventory.Contracts;
using InventoryDashboard.Application.Abstractions;

namespace InventoryDashboard.Infrastructure.Csv;

public sealed class VehicleCsvImportParser : IVehicleCsvParser
{
    public const int MaximumFileBytes = 5 * 1024 * 1024;
    public const int MaximumDataRows = 1_000;

    private static readonly string[] RequiredHeaders =
    [
        "VIN",
        "StockNumber",
        "Make",
        "Model",
        "VehicleType",
        "ModelYear",
        "ArrivalDate",
        "AskingPrice"
    ];

    public async Task<VehicleCsvParseResult> ParseAsync(
        Stream input,
        string currencyCode,
        CancellationToken cancellationToken)
    {
        var rows = new List<VehicleCsvRow>();
        var errors = new List<VehicleImportError>();
        var configuration = new CsvConfiguration(CultureInfo.InvariantCulture)
        {
            HasHeaderRecord = true,
            DetectColumnCountChanges = true,
            BadDataFound = _ => throw new InvalidDataException("Malformed CSV quoting or field data.")
        };

        try
        {
            using var textReader = new StreamReader(
                input,
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true),
                detectEncodingFromByteOrderMarks: false,
                leaveOpen: true);
            using var csv = new CsvReader(textReader, configuration);

            if (!await csv.ReadAsync())
            {
                errors.Add(new VehicleImportError(1, "file", "empty_file", "The CSV file must contain a header and vehicle rows."));
                return new VehicleCsvParseResult(rows, errors);
            }

            csv.ReadHeader();
            if (csv.HeaderRecord is null || !RequiredHeaders.SequenceEqual(csv.HeaderRecord, StringComparer.Ordinal))
            {
                errors.Add(new VehicleImportError(
                    1,
                    "header",
                    "unsupported_headers",
                    $"Headers must be exactly: {string.Join(",", RequiredHeaders)}."));
                return new VehicleCsvParseResult(rows, errors);
            }

            var previousRecordEnd = csv.Parser.RawRow;
            var dataRowCount = 0;
            while (await csv.ReadAsync())
            {
                var rowNumber = previousRecordEnd + 1;
                previousRecordEnd = csv.Parser.RawRow;
                dataRowCount++;
                if (dataRowCount > MaximumDataRows)
                {
                    errors.Add(new VehicleImportError(
                        rowNumber,
                        "file",
                        "too_many_rows",
                        $"CSV files may contain at most {MaximumDataRows} data rows."));
                    break;
                }

                if (csv.Parser.Count != RequiredHeaders.Length)
                {
                    errors.Add(new VehicleImportError(
                        rowNumber,
                        "row",
                        "invalid_column_count",
                        $"The row must contain exactly {RequiredHeaders.Length} fields."));
                    continue;
                }

                var vehicleType = csv.GetField(4) ?? string.Empty;
                var modelYearText = csv.GetField(5) ?? string.Empty;
                var arrivalDateText = csv.GetField(6) ?? string.Empty;
                var askingPriceText = csv.GetField(7) ?? string.Empty;
                var modelYear = int.TryParse(
                    modelYearText,
                    NumberStyles.None,
                    CultureInfo.InvariantCulture,
                    out var parsedModelYear)
                    ? parsedModelYear
                    : 0;
                var arrivalDate = DateOnly.TryParseExact(
                    arrivalDateText,
                    "yyyy-MM-dd",
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out var parsedArrivalDate)
                    ? parsedArrivalDate
                    : (DateOnly?)null;

                var askingPriceMinorUnits = ParseAskingPrice(
                    askingPriceText,
                    currencyCode,
                    rowNumber,
                    errors);

                if (!string.IsNullOrWhiteSpace(modelYearText) && modelYear == 0)
                {
                    errors.Add(new VehicleImportError(rowNumber, "ModelYear", "invalid_model_year", "ModelYear must be a whole number."));
                }
                if (!string.IsNullOrWhiteSpace(arrivalDateText) && arrivalDate is null)
                {
                    errors.Add(new VehicleImportError(rowNumber, "ArrivalDate", "invalid_arrival_date", "ArrivalDate must use yyyy-MM-dd."));
                }

                rows.Add(new VehicleCsvRow(
                    rowNumber,
                    new VehicleWriteRequest
                    {
                        Vin = csv.GetField(0) ?? string.Empty,
                        StockNumber = csv.GetField(1),
                        Make = csv.GetField(2) ?? string.Empty,
                        Model = csv.GetField(3) ?? string.Empty,
                        VehicleType = vehicleType,
                        ModelYear = modelYear,
                        ArrivalDate = arrivalDate,
                        AskingPriceMinorUnits = askingPriceMinorUnits
                    }));
            }

            if (dataRowCount == 0)
            {
                errors.Add(new VehicleImportError(1, "file", "empty_file", "The CSV file must contain at least one vehicle row."));
            }
        }
        catch (CsvHelperException)
        {
            errors.Add(new VehicleImportError(
                0,
                "file",
                "malformed_csv",
                "The CSV file contains malformed quoting or records."));
        }
        catch (InvalidDataException)
        {
            errors.Add(new VehicleImportError(
                0,
                "file",
                "malformed_csv",
                "The CSV file contains malformed quoting or records."));
        }
        catch (DecoderFallbackException)
        {
            errors.Add(new VehicleImportError(
                0,
                "file",
                "invalid_encoding",
                "The CSV file must be valid UTF-8."));
        }

        return new VehicleCsvParseResult(rows, errors);
    }

    private static long ParseAskingPrice(
        string value,
        string currencyCode,
        int rowNumber,
        ICollection<VehicleImportError> errors)
    {
        if (!decimal.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount) ||
            amount <= 0)
        {
            errors.Add(new VehicleImportError(
                rowNumber,
                "AskingPrice",
                "invalid_asking_price",
                "AskingPrice must be a positive invariant-culture decimal."));
            return 0;
        }

        var fractionDigits = GetCurrencyFractionDigits(currencyCode);
        var scale = (decimal)Math.Pow(10, fractionDigits);
        if (amount > long.MaxValue / scale)
        {
            errors.Add(new VehicleImportError(
                rowNumber,
                "AskingPrice",
                "invalid_currency_precision",
                "AskingPrice exceeds the supported integer minor-unit range."));
            return 0;
        }
        var minorUnits = amount * scale;
        if (minorUnits != decimal.Truncate(minorUnits) || minorUnits > long.MaxValue)
        {
            errors.Add(new VehicleImportError(
                rowNumber,
                "AskingPrice",
                "invalid_currency_precision",
                $"AskingPrice cannot have more than {fractionDigits} fractional digits for {currencyCode}."));
            return 0;
        }

        return decimal.ToInt64(minorUnits);
    }

    private static int GetCurrencyFractionDigits(string currencyCode)
    {
        var culture = CultureInfo.GetCultures(CultureTypes.SpecificCultures)
            .FirstOrDefault(candidate =>
                string.Equals(
                    new RegionInfo(candidate.Name).ISOCurrencySymbol,
                    currencyCode,
                    StringComparison.OrdinalIgnoreCase));
        return culture?.NumberFormat.CurrencyDecimalDigits
            ?? throw new InvalidOperationException($"Currency '{currencyCode}' is not supported by the runtime.");
    }
}
