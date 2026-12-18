using System.Net;
using System.Net.Http.Json;
using InventoryDashboard.Application.Features.Inventory.Contracts;
using InventoryDashboard.Infrastructure.Persistence;
using InventoryDashboard.IntegrationTests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace InventoryDashboard.IntegrationTests.Features.Inventory;

public sealed class VehicleCatalogApiTests
{
    [Fact]
    public async Task Catalog_routes_are_sorted_make_scoped_and_vehicle_writes_add_values()
    {
        using var factory = new SqliteApiFactory();
        await SeedDealershipAsync(factory);
        using var client = factory.CreateClient();

        using var zetaWrite = await client.PostAsJsonAsync("/api/v1/vehicles", VehicleRequest(
            "1HGCM82633A000201", "zeta", "Coupe"));
        using var alphaWrite = await client.PostAsJsonAsync("/api/v1/vehicles", VehicleRequest(
            "1HGCM82633A000202", "Alpha", "Coupe"));
        Assert.Equal(HttpStatusCode.Created, zetaWrite.StatusCode);
        Assert.Equal(HttpStatusCode.Created, alphaWrite.StatusCode);
        var created = await zetaWrite.Content.ReadFromJsonAsync<VehicleDto>();
        Assert.NotNull(created);
        Assert.Equal("zeta", created!.Make);
        Assert.Equal("Coupe", created.Model);

        var makes = await client.GetFromJsonAsync<MakeOptionDto[]>("/api/v1/catalog/makes");
        Assert.NotNull(makes);
        Assert.Equal(["Alpha", "Honda", "zeta"], makes!.Select(make => make.Name));
        var alpha = Assert.Single(makes, make => make.Name == "Alpha");
        var alphaModels = await client.GetFromJsonAsync<ModelOptionDto[]>(
            $"/api/v1/catalog/makes/{alpha.Id}/models");
        Assert.Equal(["Coupe"], alphaModels!.Select(model => model.Name));
        var zeta = Assert.Single(makes, make => make.Name == "zeta");
        var zetaModels = await client.GetFromJsonAsync<ModelOptionDto[]>(
            $"/api/v1/catalog/makes/{zeta.Id}/models");
        Assert.Equal(["Coupe"], zetaModels!.Select(model => model.Name));
        using var missingMake = await client.GetAsync(
            "/api/v1/catalog/makes/ffffffff-ffff-4fff-8fff-ffffffffffff/models");
        Assert.Equal(HttpStatusCode.NotFound, missingMake.StatusCode);
    }

    [Fact]
    public async Task Invalid_vehicle_write_does_not_persist_new_catalog_values()
    {
        using var factory = new SqliteApiFactory();
        await SeedDealershipAsync(factory);
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync(
            "/api/v1/vehicles",
            VehicleRequest("INVALID", "Never persisted", "Uncommitted"));
        var makes = await client.GetFromJsonAsync<MakeOptionDto[]>("/api/v1/catalog/makes");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.DoesNotContain(makes!, make => make.Name == "Never persisted");
    }

    private static VehicleWriteRequest VehicleRequest(string vin, string make, string model) => new()
    {
        Vin = vin,
        StockNumber = null,
        Make = make,
        Model = model,
        VehicleType = "Sedan",
        ModelYear = 2024,
        ArrivalDate = DateOnly.FromDateTime(DateTime.UtcNow),
        AskingPriceMinorUnits = 2_000_000
    };

    private static async Task SeedDealershipAsync(SqliteApiFactory factory)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        await TestData.AddDealershipAsync(db);
    }
}
