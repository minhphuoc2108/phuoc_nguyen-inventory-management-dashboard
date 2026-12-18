using System.Text;
using InventoryDashboard.Infrastructure.Csv;
using InventoryDashboard.Application.Features.Inventory.Contracts;

namespace InventoryDashboard.IntegrationTests.Features.Inventory;

public sealed class VehicleCsvImportTests
{
    private const string Header = "VIN,StockNumber,Make,Model,VehicleType,ModelYear,ArrivalDate,AskingPrice";
    private readonly VehicleCsvImportParser _parser = new();

    [Fact]
    public async Task Parses_supported_rows_and_currency_to_minor_units()
    {
        var result = await ParseAsync(
            $"{Header}\r\n1HGCM82633A004352,HND-1,Honda,Accord,Sedan,2024,2026-01-02,25990.00\r\n");

        Assert.Empty(result.Errors);
        var row = Assert.Single(result.Rows);
        Assert.Equal(2, row.RowNumber);
        Assert.Equal(2_599_000, row.Request.AskingPriceMinorUnits);
        Assert.Equal(new DateOnly(2026, 1, 2), row.Request.ArrivalDate);
    }

    [Fact]
    public async Task Enforces_exact_headers_and_invariant_currency_precision()
    {
        var badHeader = await ParseAsync("VIN,Make\r\n");
        Assert.Contains(badHeader.Errors, error => error.Code == "unsupported_headers");

        var extraFraction = await ParseAsync(
            $"{Header}\r\n1HGCM82633A004352,,Honda,Accord,Sedan,2024,2026-01-02,10.001\r\n");
        Assert.Contains(extraFraction.Errors, error =>
            error.RowNumber == 2 && error.Field == "AskingPrice" && error.Code == "invalid_currency_precision");
    }

    [Fact]
    public async Task Reports_physical_start_line_for_records_spanning_quoted_newlines()
    {
        var result = await ParseAsync(
            $"{Header}\r\n" +
            "1HGCM82633A004352,,Honda,Accord,Sedan,2024,2026-01-02,10.00\r\n" +
            "1HGCM82633A004353,,Honda,\"Accord\r\nTouring\",Sedan,2024,2026-01-02,11.00\r\n" +
            "1HGCM82633A004354,,Honda,Civic,Sedan,2024,2026-01-02,12.00\r\n");

        Assert.Empty(result.Errors);
        Assert.Equal(new[] { 2, 3, 5 }, result.Rows.Select(row => row.RowNumber));
    }

    [Fact]
    public async Task Rejects_malformed_csv_and_the_first_row_over_the_limit()
    {
        var malformed = await ParseAsync($"{Header}\r\n1HGCM82633A004352,,Honda,\"Accord,Sedan,2024,2026-01-02,10.00\r\n");
        Assert.Contains(malformed.Errors, error => error.Code == "malformed_csv");

        var rows = Enumerable.Range(1, VehicleCsvImportParser.MaximumDataRows + 1)
            .Select(index => $"1HGCM82633A{index:000000},,Honda,Accord,Sedan,2024,2026-01-02,10.00");
        var overLimit = await ParseAsync($"{Header}\r\n{string.Join("\r\n", rows)}");
        Assert.Contains(overLimit.Errors, error => error.Code == "too_many_rows");
        Assert.Equal(VehicleCsvImportParser.MaximumDataRows, overLimit.Rows.Count);
    }

    [Fact]
    public async Task Rejects_invalid_utf8()
    {
        var bytes = Encoding.UTF8.GetBytes($"{Header}\r\n")
            .Concat(new byte[] { 0xC3, 0x28 })
            .ToArray();
        using var stream = new MemoryStream(bytes);

        var result = await _parser.ParseAsync(stream, "USD", CancellationToken.None);

        Assert.Contains(result.Errors, error => error.Code == "invalid_encoding");
    }

    private async Task<VehicleCsvParseResult> ParseAsync(string text)
    {
        await using var stream = new MemoryStream(Encoding.UTF8.GetBytes(text));
        return await _parser.ParseAsync(stream, "USD", CancellationToken.None);
    }
}
