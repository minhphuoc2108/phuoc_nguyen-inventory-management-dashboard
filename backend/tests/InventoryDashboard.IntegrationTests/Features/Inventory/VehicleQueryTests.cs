using System.Net;
using System.Net.Http.Json;
using InventoryDashboard.Application.Features.Inventory.Contracts;
using InventoryDashboard.Domain.Inventory;
using InventoryDashboard.Infrastructure.Persistence;
using InventoryDashboard.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace InventoryDashboard.IntegrationTests.Features.Inventory;

public sealed class VehicleQueryTests
{
    [Fact]
    public async Task List_filters_searches_sorts_and_pages_results()
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        using var factory = new SqliteApiFactory();
        var ids = await SeedAsync(factory, today);
        using var client = factory.CreateClient();

        var page = await client.GetFromJsonAsync<VehiclePageDto>(
            "/api/v1/vehicles?search=JH4KA&make=Honda&model=Civic&modelYear=2023&status=active&page=1&pageSize=1");
        var ascending = await client.GetFromJsonAsync<VehiclePageDto>(
            "/api/v1/vehicles?sortBy=askingPrice&sortDirection=asc&pageSize=2");
        var defaultPage = await client.GetFromJsonAsync<VehiclePageDto>("/api/v1/vehicles");
        var allVehicles = await client.GetFromJsonAsync<VehiclePageDto>("/api/v1/vehicles?status=all&pageSize=100");
        var makeSearch = await client.GetFromJsonAsync<VehiclePageDto>("/api/v1/vehicles?search=hOnDa");
        var modelSearch = await client.GetFromJsonAsync<VehiclePageDto>("/api/v1/vehicles?search=cIvIc");
        var stockSearch = await client.GetFromJsonAsync<VehiclePageDto>("/api/v1/vehicles?search=S-1001");
        var inactive = await client.GetFromJsonAsync<VehiclePageDto>("/api/v1/vehicles?status=inactive");
        var noMatches = await client.GetFromJsonAsync<VehiclePageDto>("/api/v1/vehicles?search=not-a-real-vehicle");
        var composed = await client.GetFromJsonAsync<VehiclePageDto>(
            "/api/v1/vehicles?search=honda&make=honda&model=cIvIc&modelYear=2023&minAgeDays=100&maxAgeDays=100&status=active");
        var stableSort = await client.GetFromJsonAsync<VehiclePageDto>(
            "/api/v1/vehicles?sortBy=askingPrice&sortDirection=asc&pageSize=50");
        using var maximumPageResponse = await client.GetAsync("/api/v1/vehicles?pageSize=100");
        using var tooLargePageResponse = await client.GetAsync("/api/v1/vehicles?pageSize=101");

        Assert.NotNull(page);
        Assert.Equal(1, page!.TotalCount);
        Assert.Single(page.Items);
        Assert.NotNull(ascending);
        Assert.Equal(2, ascending!.Items.Count);
        Assert.All(ascending.Items, item => Assert.Contains(ids, id => id == item.Id));
        Assert.Equal(50, defaultPage!.PageSize);
        Assert.Equal(3, allVehicles!.TotalCount);
        Assert.Equal(2, makeSearch!.TotalCount);
        Assert.Equal(2, modelSearch!.TotalCount);
        Assert.Single(stockSearch!.Items);
        Assert.Equal(ids[0], stockSearch.Items[0].Id);
        Assert.Equal(ids[2], inactive!.Items.Single().Id);
        Assert.Empty(noMatches!.Items);
        Assert.Equal(ids[1], composed!.Items.Single().Id);
        Assert.Equal(
            stableSort!.Items.OrderBy(item => item.Id.ToString(), StringComparer.Ordinal).Select(item => item.Id),
            stableSort.Items.Select(item => item.Id));
        Assert.Equal(HttpStatusCode.OK, maximumPageResponse.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, tooLargePageResponse.StatusCode);
    }

    [Fact]
    public async Task Invalid_query_values_return_problem_details()
    {
        using var factory = new SqliteApiFactory();
        using var client = factory.CreateClient();
        using var response = await client.GetAsync("/api/v1/vehicles?sortBy=notAllowed&pageSize=101");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.StartsWith("application/problem+json", response.Content.Headers.ContentType?.ToString());
    }

    [Fact]
    public async Task Arrival_date_bounds_are_inclusive_and_reject_invalid_ranges_and_ambiguous_models()
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        using var factory = new SqliteApiFactory();
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
            var dealershipId = await TestData.AddDealershipAsync(db);
            db.Vehicles.AddRange(
                TestData.NewVehicle(dealershipId, "1HGCM82633A000101", today.AddDays(-30)),
                TestData.NewVehicle(dealershipId, "1HGCM82633A000102", today.AddDays(-20)),
                TestData.NewVehicle(dealershipId, "1HGCM82633A000103", today.AddDays(-10)),
                TestData.NewVehicle(dealershipId, "1HGCM82633A000104", null));
            await db.SaveChangesAsync();
        }

        using var client = factory.CreateClient();
        var from = today.AddDays(-20).ToString("yyyy-MM-dd");
        var to = today.AddDays(-10).ToString("yyyy-MM-dd");
        var bounded = await client.GetFromJsonAsync<VehiclePageDto>(
            $"/api/v1/vehicles?status=all&fromDate={from}&toDate={to}&pageSize=100");
        var fromOnly = await client.GetFromJsonAsync<VehiclePageDto>(
            $"/api/v1/vehicles?status=all&fromDate={from}&pageSize=100");
        var toOnly = await client.GetFromJsonAsync<VehiclePageDto>(
            $"/api/v1/vehicles?status=all&toDate={to}&pageSize=100");
        using var malformed = await client.GetAsync("/api/v1/vehicles?fromDate=2026-1-2");
        using var reversed = await client.GetAsync($"/api/v1/vehicles?fromDate={to}&toDate={from}");
        using var modelWithoutMake = await client.GetAsync("/api/v1/vehicles?model=Civic");

        Assert.Equal(2, bounded!.TotalCount);
        Assert.Equal(2, fromOnly!.TotalCount);
        Assert.Equal(3, toOnly!.TotalCount);
        Assert.DoesNotContain(bounded.Items, vehicle => vehicle.ArrivalDate is null);
        Assert.Equal(HttpStatusCode.BadRequest, malformed.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, reversed.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, modelWithoutMake.StatusCode);
    }

    [Fact]
    public async Task Cursor_pages_use_a_stable_tiebreaker_without_repeating_vehicles()
    {
        using var factory = new SqliteApiFactory();
        var ids = await SeedAsync(factory, DateOnly.FromDateTime(DateTime.UtcNow));
        using var client = factory.CreateClient();

        var firstPage = await client.GetFromJsonAsync<VehiclePageDto>(
            "/api/v1/dealerships/dceea010-31e8-40b8-b10b-533119c63bd0/vehicles?status=all&pageSize=2&sortBy=askingPrice&sortDirection=asc");
        Assert.NotNull(firstPage);
        Assert.Equal(3, firstPage!.TotalCount);
        Assert.Equal(2, firstPage.Items.Count);
        Assert.NotNull(firstPage.NextCursor);

        var secondPage = await client.GetFromJsonAsync<VehiclePageDto>(
            $"/api/v1/dealerships/dceea010-31e8-40b8-b10b-533119c63bd0/vehicles?status=all&pageSize=2&sortBy=askingPrice&sortDirection=asc&cursor={firstPage.NextCursor}");
        Assert.NotNull(secondPage);
        Assert.Single(secondPage!.Items);
        Assert.Null(secondPage.NextCursor);
        Assert.Equal(
            ids.OrderBy(id => id.ToString(), StringComparer.Ordinal),
            firstPage.Items.Concat(secondPage.Items).Select(item => item.Id).OrderBy(id => id.ToString(), StringComparer.Ordinal));
        Assert.Equal(3, firstPage.Items.Concat(secondPage.Items).Select(item => item.Id).Distinct().Count());

        using var malformed = await client.GetAsync(
            "/api/v1/dealerships/dceea010-31e8-40b8-b10b-533119c63bd0/vehicles?cursor=not-a-cursor");
        using var mismatchedSort = await client.GetAsync(
            $"/api/v1/dealerships/dceea010-31e8-40b8-b10b-533119c63bd0/vehicles?sortBy=arrivalDate&cursor={firstPage.NextCursor}");
        Assert.Equal(HttpStatusCode.BadRequest, malformed.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, mismatchedSort.StatusCode);
    }

    [Fact]
    public async Task Sortable_vehicle_columns_are_ordered_by_the_backend_and_cursor_paged()
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        using var factory = new SqliteApiFactory();
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
            var dealershipId = await TestData.AddDealershipAsync(db);
            var honda = await db.Makes.SingleAsync(item => item.NormalizedName == "HONDA");
            var civic = await db.Models.SingleAsync(item => item.MakeId == honda.Id);
            var toyota = Make.Create("Toyota");
            var corolla = Model.Create(toyota, "Corolla");
            var ford = Make.Create("Ford");
            var escape = Model.Create(ford, "Escape");
            db.Makes.AddRange(toyota, ford);
            db.Models.AddRange(corolla, escape);
            var inactiveFord = Vehicle.Create(
                dealershipId,
                "3FAHP0HA5AR000103",
                "F-103",
                escape,
                VehicleType.Truck,
                2024,
                today.AddDays(-30),
                2_300_000,
                today,
                DateTime.UtcNow);
            inactiveFord.Deactivate(DateTime.UtcNow);
            db.Vehicles.AddRange(
                Vehicle.Create(dealershipId, "1HGCM82633A000101", "H-101", civic, VehicleType.Sedan, 2023,
                    today.AddDays(-10), 2_100_000, today, DateTime.UtcNow),
                Vehicle.Create(dealershipId, "2T1BURHE5JC000102", "T-102", corolla, VehicleType.SUV, 2022,
                    today.AddDays(-20), 2_200_000, today, DateTime.UtcNow),
                inactiveFord);
            await db.SaveChangesAsync();
        }

        using var client = factory.CreateClient();
        var makes = await client.GetFromJsonAsync<VehiclePageDto>(
            "/api/v1/vehicles?status=all&sortBy=make&sortDirection=asc&pageSize=10");
        var types = await client.GetFromJsonAsync<VehiclePageDto>(
            "/api/v1/vehicles?status=all&sortBy=vehicleType&sortDirection=asc&pageSize=10");
        var years = await client.GetFromJsonAsync<VehiclePageDto>(
            "/api/v1/vehicles?status=all&sortBy=modelYear&sortDirection=asc&pageSize=10");
        var vins = await client.GetFromJsonAsync<VehiclePageDto>(
            "/api/v1/vehicles?status=all&sortBy=vin&sortDirection=desc&pageSize=10");
        var statuses = await client.GetFromJsonAsync<VehiclePageDto>(
            "/api/v1/vehicles?status=all&sortBy=status&sortDirection=asc&pageSize=10");
        var firstMakePage = await client.GetFromJsonAsync<VehiclePageDto>(
            "/api/v1/vehicles?status=all&sortBy=make&sortDirection=asc&pageSize=1");
        var nextMakePage = await client.GetFromJsonAsync<VehiclePageDto>(
            $"/api/v1/vehicles?status=all&sortBy=make&sortDirection=asc&pageSize=1&cursor={firstMakePage!.NextCursor}");
        var firstYearPage = await client.GetFromJsonAsync<VehiclePageDto>(
            "/api/v1/vehicles?status=all&sortBy=modelYear&sortDirection=asc&pageSize=1");
        var nextYearPage = await client.GetFromJsonAsync<VehiclePageDto>(
            $"/api/v1/vehicles?status=all&sortBy=modelYear&sortDirection=asc&pageSize=1&cursor={firstYearPage!.NextCursor}");

        Assert.Equal(["Ford", "Honda", "Toyota"], makes!.Items.Select(item => item.Make));
        Assert.Equal(["SUV", "Sedan", "Truck"], types!.Items.Select(item => item.VehicleType));
        Assert.Equal([2022, 2023, 2024], years!.Items.Select(item => item.ModelYear));
        Assert.Equal(
            ["3FAHP0HA5AR000103", "2T1BURHE5JC000102", "1HGCM82633A000101"],
            vins!.Items.Select(item => item.Vin));
        Assert.False(statuses!.Items[0].IsActive);
        Assert.Equal("Ford", firstMakePage.Items.Single().Make);
        Assert.Equal("Honda", nextMakePage!.Items.Single().Make);
        Assert.Equal(2022, firstYearPage.Items.Single().ModelYear);
        Assert.Equal(2023, nextYearPage!.Items.Single().ModelYear);
    }

    private static async Task<Guid[]> SeedAsync(SqliteApiFactory factory, DateOnly today)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        var dealershipId = await TestData.AddDealershipAsync(db);
        var records = new[]
        {
            TestData.NewVehicle(dealershipId, "JH4KA8260MC001001", today.AddDays(-10)),
            TestData.NewVehicle(dealershipId, "2T1BURHE5JC002002", today.AddDays(-100)),
            TestData.NewVehicle(dealershipId, "1N4AL3AP7JC003003", today.AddDays(-20), false)
        };
        db.Vehicles.AddRange(records);
        await db.SaveChangesAsync();
        return records.Select(item => item.Id).ToArray();
    }
}
