using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using InventoryDashboard.Application.Features.Inventory.Contracts;
using InventoryDashboard.Domain.Inventory;
using InventoryDashboard.Infrastructure.Persistence;
using InventoryDashboard.IntegrationTests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace InventoryDashboard.IntegrationTests.Features.Inventory;

public sealed class VehicleImportApiTests
{
    private const string Header = "VIN,StockNumber,Make,Model,VehicleType,ModelYear,ArrivalDate,AskingPrice";

    [Fact]
    public async Task Imports_valid_csv_as_one_batch_and_includes_types()
    {
        using var factory = new SqliteApiFactory();
        await SeedDealershipAsync(factory);
        using var client = factory.CreateClient();
        using var response = await UploadAsync(
            client,
            $"{Header}\r\n" +
            "1HGCM82633A004352,HND-1,Honda,\"Accord, Touring\",Sedan,2024,2026-01-02,25990.00\r\n" +
            "1HGCM82633A004353,FRD-2,Ford,F-150,Truck,2023,2026-02-02,42990.00\r\n");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<VehicleImportResult>();
        Assert.Equal(2, result!.ImportedCount);
        using var listResponse = await client.GetAsync("/api/v1/vehicles?pageSize=100");
        var page = await listResponse.Content.ReadFromJsonAsync<VehiclePageDto>();
        Assert.Equal(2, page!.TotalCount);
        Assert.Contains(page.Items, vehicle => vehicle.Model == "Accord, Touring" && vehicle.VehicleType == "Sedan");
        Assert.Contains(page.Items, vehicle => vehicle.VehicleType == "Truck");
    }

    [Fact]
    public async Task Invalid_later_row_and_within_file_duplicates_reject_the_entire_batch()
    {
        using var factory = new SqliteApiFactory();
        await SeedDealershipAsync(factory);
        using var client = factory.CreateClient();
        using var invalid = await UploadAsync(
            client,
            $"{Header}\r\n" +
            "1HGCM82633A004352,,Uncommitted Make,Accord,Sedan,2024,2026-01-02,10.00\r\n" +
            "1HGCM82633A004353,,Honda,Civic,Sedan,3000,2026-01-02,10.00\r\n");
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        var invalidBody = await invalid.Content.ReadAsStringAsync();
        Assert.Contains("\"rowNumber\":3", invalidBody);
        Assert.Contains("\"field\":\"ModelYear\"", invalidBody);
        Assert.Equal(0, await GetVehicleCountAsync(factory));
        using (var catalogResponse = await client.GetAsync("/api/v1/catalog/makes"))
        {
            var makes = await catalogResponse.Content.ReadFromJsonAsync<MakeOptionDto[]>();
            Assert.DoesNotContain(makes!, make => make.Name == "Uncommitted Make");
        }

        using var duplicate = await UploadAsync(
            client,
            $"{Header}\r\n" +
            "1HGCM82633A004352,,Honda,Accord,Sedan,2024,2026-01-02,10.00\r\n" +
            "1hgcm82633a004352,,Honda,Civic,SUV,2024,2026-01-02,11.00\r\n");
        Assert.Equal(HttpStatusCode.BadRequest, duplicate.StatusCode);
        Assert.Contains("\"code\":\"duplicate_vin\"", await duplicate.Content.ReadAsStringAsync());
        Assert.Equal(0, await GetVehicleCountAsync(factory));
    }

    [Fact]
    public async Task Existing_inactive_vin_conflict_rejects_other_rows_without_partial_commit()
    {
        using var factory = new SqliteApiFactory();
        await SeedDealershipAsync(factory);
        using var client = factory.CreateClient();
        var request = new VehicleWriteRequest
        {
            Vin = "1HGCM82633A004352",
            StockNumber = null,
            Make = "Honda",
            Model = "Accord",
            VehicleType = "Sedan",
            ModelYear = 2024,
            ArrivalDate = DateOnly.FromDateTime(DateTime.UtcNow),
            AskingPriceMinorUnits = 10_000
        };
        using var create = await client.PostAsJsonAsync("/api/v1/vehicles", request);
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        var created = await create.Content.ReadFromJsonAsync<VehicleDto>();
        using var deactivate = await client.DeleteAsync($"/api/v1/vehicles/{created!.Id}");
        Assert.Equal(HttpStatusCode.NoContent, deactivate.StatusCode);

        using var response = await UploadAsync(
            client,
            $"{Header}\r\n" +
            "1HGCM82633A004353,,Ford,Focus,Sedan,2023,2026-02-02,15.00\r\n" +
            "1HGCM82633A004352,,Honda,Accord,Sedan,2024,2026-01-02,10.00\r\n");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("\"field\":\"VIN\"", await response.Content.ReadAsStringAsync());
        Assert.Equal(1, await GetVehicleCountAsync(factory));
    }

    [Fact]
    public async Task File_size_limit_is_enforced_and_failed_import_is_not_persisted()
    {
        using var factory = new SqliteApiFactory();
        await SeedDealershipAsync(factory);
        using var client = factory.CreateClient();
        var content = new ByteArrayContent(new byte[5 * 1024 * 1024 + 1]);
        content.Headers.ContentType = new MediaTypeHeaderValue("text/csv");
        using var multipart = new MultipartFormDataContent();
        multipart.Add(content, "file", "oversized.csv");

        using var response = await client.PostAsync("/api/v1/vehicles/import", multipart);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Equal(0, await GetVehicleCountAsync(factory));
    }

    [Fact]
    public async Task Empty_unsupported_and_malformed_files_are_rejected_without_persistence()
    {
        using var factory = new SqliteApiFactory();
        await SeedDealershipAsync(factory);
        using var client = factory.CreateClient();

        using var empty = await UploadAsync(client, string.Empty);
        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
        Assert.Contains("\"code\":\"empty_file\"", await empty.Content.ReadAsStringAsync());

        using var unsupported = await UploadAsync(client, "VIN,Make,Model\r\n1HGCM82633A004352,Honda,Accord\r\n");
        Assert.Equal(HttpStatusCode.BadRequest, unsupported.StatusCode);
        Assert.Contains("\"code\":\"unsupported_headers\"", await unsupported.Content.ReadAsStringAsync());

        using var malformed = await UploadAsync(client, $"{Header}\r\n\"unterminated");
        Assert.Equal(HttpStatusCode.BadRequest, malformed.StatusCode);
        Assert.Contains("\"code\":\"malformed_csv\"", await malformed.Content.ReadAsStringAsync());
        Assert.Equal(0, await GetVehicleCountAsync(factory));
    }

    [Fact]
    public async Task More_than_one_thousand_rows_is_rejected_without_persistence()
    {
        using var factory = new SqliteApiFactory();
        await SeedDealershipAsync(factory);
        using var client = factory.CreateClient();
        var csv = new StringBuilder(Header).AppendLine();
        for (var index = 0; index < 1001; index++)
        {
            csv.Append("1HGCM82633A").Append(index.ToString("D6"))
                .Append(",STK-").Append(index)
                .Append(",Honda,Accord,Sedan,2024,2026-01-02,100.00\r\n");
        }

        using var response = await UploadAsync(client, csv.ToString());

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Contains("\"code\":\"too_many_rows\"", await response.Content.ReadAsStringAsync());
        Assert.Equal(0, await GetVehicleCountAsync(factory));
    }

    [Fact]
    public async Task Concurrent_imports_of_the_same_vin_commit_exactly_once()
    {
        using var factory = new SqliteApiFactory();
        await SeedDealershipAsync(factory);
        using var client = factory.CreateClient();
        var csv = $"{Header}\r\n1HGCM82633A004352,,Honda,Accord,Sedan,2024,2026-01-02,10.00\r\n";

        var responses = await Task.WhenAll(UploadAsync(client, csv), UploadAsync(client, csv));

        Assert.Equal(
            [HttpStatusCode.OK, HttpStatusCode.Conflict],
            responses.Select(response => response.StatusCode).Order().ToArray());
        foreach (var response in responses)
        {
            response.Dispose();
        }
        Assert.Equal(1, await GetVehicleCountAsync(factory));
    }

    private static async Task<HttpResponseMessage> UploadAsync(HttpClient client, string csv)
    {
        using var content = new StringContent(csv, Encoding.UTF8, "text/csv");
        using var multipart = new MultipartFormDataContent();
        multipart.Add(content, "file", "vehicles.csv");
        return await client.PostAsync("/api/v1/vehicles/import", multipart);
    }

    private static async Task<int> GetVehicleCountAsync(SqliteApiFactory factory)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        return await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.CountAsync(db.Vehicles);
    }

    private static async Task SeedDealershipAsync(SqliteApiFactory factory)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        await TestData.AddDealershipAsync(db);
    }
}
