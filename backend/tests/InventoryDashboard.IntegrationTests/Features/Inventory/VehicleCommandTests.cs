using System.Net;
using System.Net.Http.Json;
using InventoryDashboard.Application.Features.Inventory.Contracts;
using InventoryDashboard.Infrastructure.Persistence;
using InventoryDashboard.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace InventoryDashboard.IntegrationTests.Features.Inventory;

public sealed class VehicleCommandTests
{
    [Fact]
    public async Task Create_update_and_deactivate_preserves_vehicle_and_rejects_normalized_duplicates()
    {
        using var factory = new SqliteApiFactory();
        await SeedDealershipAsync(factory);
        using var client = factory.CreateClient();
        var request = VehicleRequest();

        using var createResponse = await client.PostAsJsonAsync("/api/v1/vehicles", request);
        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);
        var created = await createResponse.Content.ReadFromJsonAsync<VehicleDto>();
        Assert.NotNull(created);
        Assert.Equal("1HGCM82633A004352", created!.Vin);
        Assert.Equal("Sedan", created.VehicleType);

        using var duplicateResponse = await client.PostAsJsonAsync(
            "/api/v1/vehicles",
            VehicleRequest(vin: "1hgcm82633a004352"));
        Assert.Equal(HttpStatusCode.Conflict, duplicateResponse.StatusCode);

        using var updateResponse = await client.PutAsJsonAsync(
            $"/api/v1/vehicles/{created.Id}",
            VehicleRequest(vin: "1hgcm82633a004352", askingPriceMinorUnits: 2_800_000));
        Assert.Equal(HttpStatusCode.OK, updateResponse.StatusCode);
        var updated = await updateResponse.Content.ReadFromJsonAsync<VehicleDto>();
        Assert.NotNull(updated);
        Assert.Equal(2_800_000, updated!.AskingPriceMinorUnits);

        using var deactivateResponse = await client.DeleteAsync($"/api/v1/vehicles/{created.Id}");
        Assert.Equal(HttpStatusCode.NoContent, deactivateResponse.StatusCode);

        using var inactiveDuplicateResponse = await client.PostAsJsonAsync("/api/v1/vehicles", request);
        Assert.Equal(HttpStatusCode.Conflict, inactiveDuplicateResponse.StatusCode);
        var retained = await client.GetFromJsonAsync<VehicleDto>($"/api/v1/vehicles/{created.Id}");
        Assert.NotNull(retained);
        Assert.False(retained!.IsActive);
    }

    [Fact]
    public async Task Dealership_scoped_routes_support_vehicle_crud_for_an_authorized_dealership()
    {
        using var factory = new SqliteApiFactory();
        await SeedDealershipAsync(factory);
        using var client = factory.CreateClient();
        var collection = $"/api/v1/dealerships/{SqliteApiFactory.DealershipId:D}/vehicles";

        using var createResponse = await client.PostAsJsonAsync(
            collection,
            VehicleRequest(vin: "1HGCM82633A004359"));
        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);
        var created = await createResponse.Content.ReadFromJsonAsync<VehicleDto>();
        Assert.NotNull(created);

        using var listResponse = await client.GetAsync($"{collection}?status=all");
        Assert.Equal(HttpStatusCode.OK, listResponse.StatusCode);
        var page = await listResponse.Content.ReadFromJsonAsync<VehiclePageDto>();
        Assert.Contains(page!.Items, item => item.Id == created!.Id);

        var itemUrl = $"{collection}/{created!.Id:D}";
        using var detailResponse = await client.GetAsync(itemUrl);
        Assert.Equal(HttpStatusCode.OK, detailResponse.StatusCode);

        using var updateResponse = await client.PutAsJsonAsync(
            itemUrl,
            VehicleRequest(vin: created.Vin, askingPriceMinorUnits: 2_750_000));
        Assert.Equal(HttpStatusCode.OK, updateResponse.StatusCode);
        Assert.Equal(
            2_750_000,
            (await updateResponse.Content.ReadFromJsonAsync<VehicleDto>())!.AskingPriceMinorUnits);

        using var deleteResponse = await client.DeleteAsync(itemUrl);
        Assert.Equal(HttpStatusCode.NoContent, deleteResponse.StatusCode);
    }

    [Fact]
    public async Task Created_vehicle_is_still_available_after_the_api_host_restarts()
    {
        var databasePath = Path.Combine(Path.GetTempPath(), $"inventory-restart-{Guid.NewGuid():N}.db");
        try
        {
            Guid vehicleId;
            using (var firstFactory = new SqliteApiFactory(databasePath))
            {
                await SeedDealershipAsync(firstFactory);
                using var firstClient = firstFactory.CreateClient();
                using var response = await firstClient.PostAsJsonAsync("/api/v1/vehicles", VehicleRequest());
                Assert.Equal(HttpStatusCode.Created, response.StatusCode);
                vehicleId = (await response.Content.ReadFromJsonAsync<VehicleDto>())!.Id;
            }

            using var secondFactory = new SqliteApiFactory(databasePath);
            using var secondClient = secondFactory.CreateClient();
            var retained = await secondClient.GetFromJsonAsync<VehicleDto>($"/api/v1/vehicles/{vehicleId}");
            Assert.NotNull(retained);
            Assert.Equal("1HGCM82633A004352", retained!.Vin);
        }
        finally
        {
            SqliteApiFactory.ClearPoolForDatabase(databasePath);
            if (File.Exists(databasePath))
            {
                File.Delete(databasePath);
            }
        }
    }

    [Fact]
    public async Task Invalid_write_is_rejected_with_field_errors()
    {
        using var factory = new SqliteApiFactory();
        await SeedDealershipAsync(factory);
        using var client = factory.CreateClient();
        using var response = await client.PostAsJsonAsync(
            "/api/v1/vehicles",
            VehicleRequest(modelYear: DateTime.UtcNow.Year + 2));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadAsStringAsync();
        Assert.Contains("modelYear", problem);
    }

    [Fact]
    public async Task Scoped_routes_hide_foreign_dealership_vehicle_details_and_history()
    {
        using var factory = new SqliteApiFactory();
        Guid foreignDealershipId;
        Guid vehicleId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
            await TestData.AddDealershipAsync(db);
            foreignDealershipId = Guid.NewGuid();
            db.Dealerships.Add(new()
            {
                Id = foreignDealershipId,
                Name = "Foreign Dealership",
                TimeZoneId = "UTC",
                CurrencyCode = "USD"
            });
            var vehicle = TestData.NewVehicle(
                foreignDealershipId,
                "1HGCM82633A009991",
                DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-120));
            db.Vehicles.Add(vehicle);
            await db.SaveChangesAsync();
            vehicleId = vehicle.Id;
        }

        using var client = factory.CreateClient();
        using var foreignDealershipRequest = await client.GetAsync(
            $"/api/v1/dealerships/{foreignDealershipId:D}/vehicles/{vehicleId:D}");
        using var hiddenVehicleRequest = await client.GetAsync(
            $"/api/v1/dealerships/{SqliteApiFactory.DealershipId:D}/vehicles/{vehicleId:D}");
        using var hiddenHistoryRequest = await client.GetAsync(
            $"/api/v1/dealerships/{SqliteApiFactory.DealershipId:D}/vehicles/{vehicleId:D}/actions");

        Assert.Equal(HttpStatusCode.Forbidden, foreignDealershipRequest.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, hiddenVehicleRequest.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, hiddenHistoryRequest.StatusCode);
    }

    [Fact]
    public async Task Vehicle_type_round_trips_and_database_rejects_unsupported_values()
    {
        using var factory = new SqliteApiFactory();
        await SeedDealershipAsync(factory);
        using var client = factory.CreateClient();
        using var create = await client.PostAsJsonAsync(
            "/api/v1/vehicles",
            VehicleRequest(vin: "1HGCM82633A004353", vehicleType: "sUv"));

        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        var created = await create.Content.ReadFromJsonAsync<VehicleDto>();
        Assert.NotNull(created);
        Assert.Equal("SUV", created!.VehicleType);

        using var listResponse = await client.GetAsync("/api/v1/vehicles");
        var page = await listResponse.Content.ReadFromJsonAsync<VehiclePageDto>();
        Assert.Equal("SUV", Assert.Single(page!.Items).VehicleType);
        var read = await client.GetFromJsonAsync<VehicleDto>($"/api/v1/vehicles/{created.Id}");
        Assert.Equal("SUV", read!.VehicleType);
        using var update = await client.PutAsJsonAsync(
            $"/api/v1/vehicles/{created.Id}",
            VehicleRequest(vin: created.Vin, vehicleType: "truck"));
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        var updated = await update.Content.ReadFromJsonAsync<VehicleDto>();
        Assert.Equal("Truck", updated!.VehicleType);

        using var invalidType = await client.PostAsJsonAsync(
            "/api/v1/vehicles",
            VehicleRequest(vin: "1HGCM82633A004354", vehicleType: "Motorcycle"));
        Assert.Equal(HttpStatusCode.BadRequest, invalidType.StatusCode);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        await Assert.ThrowsAsync<Microsoft.Data.Sqlite.SqliteException>(
            () => db.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE Vehicles SET VehicleType = 'Motorcycle' WHERE Id = {created.Id}"));
    }

    private static VehicleWriteRequest VehicleRequest(
        string vin = "1HGCM82633A004352",
        long askingPriceMinorUnits = 2_599_000,
        int? modelYear = null,
        string vehicleType = "Sedan") => new()
    {
        Vin = vin,
        StockNumber = "HND-001",
        Make = "Honda",
        Model = "Accord",
        VehicleType = vehicleType,
        ModelYear = modelYear ?? DateTime.UtcNow.Year,
        ArrivalDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-10),
        AskingPriceMinorUnits = askingPriceMinorUnits
    };

    private static async Task SeedDealershipAsync(SqliteApiFactory factory)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        await TestData.AddDealershipAsync(db);
    }
}
