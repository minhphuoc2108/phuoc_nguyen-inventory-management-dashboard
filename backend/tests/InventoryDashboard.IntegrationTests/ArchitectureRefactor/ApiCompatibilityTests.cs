using System.Net;
using System.Net.Http.Json;
using InventoryDashboard.Application.Features.Actions.Contracts;
using InventoryDashboard.Application.Features.Dashboard.Contracts;
using InventoryDashboard.Application.Features.Inventory.Contracts;
using InventoryDashboard.Domain.Inventory;
using InventoryDashboard.Infrastructure.Persistence;
using InventoryDashboard.IntegrationTests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace InventoryDashboard.IntegrationTests.ArchitectureRefactor;

public sealed class ApiCompatibilityTests
{
    [Fact]
    public async Task Public_health_and_catalog_routes_keep_their_existing_contract()
    {
        using var factory = new SqliteApiFactory();
        using var client = factory.CreateClient();

        using var live = await client.GetAsync("/health/live");
        using var ready = await client.GetAsync("/health/ready");
        using var makes = await client.GetAsync("/api/v1/catalog/makes");

        Assert.Equal(HttpStatusCode.OK, live.StatusCode);
        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
        Assert.Equal(HttpStatusCode.OK, makes.StatusCode);
    }

    [Fact]
    public async Task Authentication_and_dealership_authorization_keep_problem_details_responses()
    {
        using var factory = new SqliteApiFactory();
        using var unauthenticated = factory.CreateUnauthenticatedClient();
        using var missingAuth = await unauthenticated.GetAsync("/api/v1/vehicles");
        Assert.Equal(HttpStatusCode.Unauthorized, missingAuth.StatusCode);

        using var client = factory.CreateClient();
        using var forbidden = await client.GetAsync(
            $"/api/v1/dealerships/{Guid.NewGuid():D}/vehicles");
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
    }

    [Fact]
    public async Task Vehicle_dashboard_action_history_and_idempotency_remain_compatible()
    {
        using var factory = new SqliteApiFactory();
        var dealershipId = await SeedDealershipAsync(factory);
        using var client = factory.CreateClient();
        using var create = await client.PostAsJsonAsync("/api/v1/vehicles", Request());
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        var vehicle = await create.Content.ReadFromJsonAsync<VehicleDto>();
        Assert.NotNull(vehicle);
        Assert.NotNull(create.Headers.Location);
        using var createdResource = await client.GetAsync(create.Headers.Location);
        Assert.Equal(HttpStatusCode.OK, createdResource.StatusCode);

        using var list = await client.GetAsync("/api/v1/vehicles?status=active&make=Honda&model=Civic");
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        var page = await list.Content.ReadFromJsonAsync<VehiclePageDto>();
        Assert.Contains(page!.Items, item => item.Id == vehicle!.Id);

        using var summaryResponse = await client.GetAsync("/api/v1/dashboard/summary");
        Assert.Equal(HttpStatusCode.OK, summaryResponse.StatusCode);
        var summary = await summaryResponse.Content.ReadFromJsonAsync<DashboardSummaryDto>();
        Assert.NotNull(summary);

        var actionUrl = $"/api/v1/vehicles/{vehicle!.Id}/actions";
        using var action = new HttpRequestMessage(HttpMethod.Post, actionUrl)
        {
            Content = JsonContent.Create(new ActionWriteRequest { ActionText = "Plan price review", Status = "Planned" })
        };
        action.Headers.Add("Idempotency-Key", "compatibility-action-1");
        using var first = await client.SendAsync(action);
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);

        using var retry = new HttpRequestMessage(HttpMethod.Post, actionUrl)
        {
            Content = JsonContent.Create(new ActionWriteRequest { ActionText = "Different retry", Status = "Completed" })
        };
        retry.Headers.Add("Idempotency-Key", "compatibility-action-1");
        using var replay = await client.SendAsync(retry);
        Assert.Equal(HttpStatusCode.Created, replay.StatusCode);
        var history = await client.GetFromJsonAsync<ActionHistoryEntryDto[]>(actionUrl);
        Assert.Single(history!);

        using var scoped = await client.GetAsync(
            $"/api/v1/dealerships/{dealershipId:D}/vehicles/{vehicle.Id:D}");
        Assert.Equal(HttpStatusCode.OK, scoped.StatusCode);
    }

    [Fact]
    public async Task Csv_import_and_validation_problem_shape_remain_compatible()
    {
        using var factory = new SqliteApiFactory();
        await SeedDealershipAsync(factory);
        using var client = factory.CreateClient();

        using var content = new MultipartFormDataContent();
        content.Add(new ByteArrayContent(System.Text.Encoding.UTF8.GetBytes(
            "VIN,StockNumber,Make,Model,VehicleType,ModelYear,ArrivalDate,AskingPrice\n" +
            "1HGCM82633A004351,COMPAT-1,Honda,Civic,Sedan,2023,2026-01-01,2100000\n")), "file", "compat.csv");
        using var imported = await client.PostAsync("/api/v1/vehicles/import", content);
        Assert.Equal(HttpStatusCode.OK, imported.StatusCode);
        var result = await imported.Content.ReadFromJsonAsync<VehicleImportResult>();
        Assert.Equal(1, result!.ImportedCount);

        using var invalid = await client.PostAsJsonAsync("/api/v1/vehicles", Request(vin: "not-a-valid-vin"));
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.StartsWith("application/problem+json", invalid.Content.Headers.ContentType?.ToString());
    }

    [Fact]
    public async Task Application_failures_use_problem_details_with_correlation_context()
    {
        using var factory = new SqliteApiFactory();
        await SeedDealershipAsync(factory);
        using var client = factory.CreateClient();
        using var create = await client.PostAsJsonAsync("/api/v1/vehicles", Request());
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);

        using var duplicate = new HttpRequestMessage(HttpMethod.Post, "/api/v1/vehicles")
        {
            Content = JsonContent.Create(Request())
        };
        duplicate.Headers.Add("X-Correlation-ID", "inventory-test-correlation");
        const string traceId = "4bf92f3577b34da6a3ce929d0e0e4736";
        duplicate.Headers.TryAddWithoutValidation(
            "traceparent",
            $"00-{traceId}-00f067aa0ba902b7-01");
        using var response = await client.SendAsync(duplicate);
        var body = await response.Content.ReadAsStringAsync();
        using var problem = System.Text.Json.JsonDocument.Parse(body);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.StartsWith("application/problem+json", response.Content.Headers.ContentType?.ToString());
        Assert.Equal("inventory-test-correlation", response.Headers.GetValues("X-Correlation-ID").Single());
        Assert.Equal(traceId, response.Headers.GetValues("X-Trace-ID").Single());
        Assert.Equal("inventory-test-correlation",
            problem.RootElement.GetProperty("correlationId").GetString());
        Assert.Equal(traceId, problem.RootElement.GetProperty("traceId").GetString());
        Assert.Equal("/api/v1/vehicles", problem.RootElement.GetProperty("instance").GetString());
        Assert.Equal("duplicate_vin", problem.RootElement.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Missing_or_invalid_correlation_ids_are_replaced_with_generated_ids()
    {
        using var factory = new SqliteApiFactory();
        using var client = factory.CreateClient();

        using var missingIdResponse = await client.GetAsync("/health/live");
        var missingId = missingIdResponse.Headers.GetValues("X-Correlation-ID").Single();

        using var invalidIdRequest = new HttpRequestMessage(HttpMethod.Get, "/health/live");
        invalidIdRequest.Headers.Add("X-Correlation-ID", "invalid correlation id");
        using var invalidIdResponse = await client.SendAsync(invalidIdRequest);
        var sanitizedId = invalidIdResponse.Headers.GetValues("X-Correlation-ID").Single();

        Assert.True(Guid.TryParseExact(missingId, "N", out _));
        Assert.True(Guid.TryParseExact(sanitizedId, "N", out _));
        Assert.NotEqual("invalid correlation id", sanitizedId);
        Assert.NotEqual(missingId, sanitizedId);
    }

    private static async Task<Guid> SeedDealershipAsync(SqliteApiFactory factory)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        return await TestData.AddDealershipAsync(db);
    }

    private static VehicleWriteRequest Request(string vin = "1HGCM82633A004350") => new()
    {
        Vin = vin,
        Make = "Honda",
        Model = "Civic",
        VehicleType = nameof(VehicleType.Sedan),
        ModelYear = 2023,
        ArrivalDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-100),
        AskingPriceMinorUnits = 2_100_000
    };
}
