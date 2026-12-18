using System.Net;
using System.Net.Http.Json;
using InventoryDashboard.Application.Features.Actions.Contracts;
using InventoryDashboard.Domain.Actions;
using InventoryDashboard.Application.Features.Inventory.Contracts;
using InventoryDashboard.Domain.Inventory;
using InventoryDashboard.Infrastructure.Persistence;
using InventoryDashboard.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace InventoryDashboard.IntegrationTests.Features.Actions;

public sealed class ActionHistoryApiTests
{
    [Fact]
    public async Task Action_changes_append_in_order_and_remain_after_vehicle_deactivation()
    {
        using var factory = new SqliteApiFactory();
        var vehicleId = await SeedVehicleAsync(factory, arrivalDaysAgo: 91);
        using var client = factory.CreateClient();

        using var firstResponse = await client.PostAsJsonAsync(
            $"/api/v1/vehicles/{vehicleId}/actions",
            new ActionWriteRequest
            {
                ActionText = "  Contact customer  ",
                Status = "Planned",
                Note = "  Initial note  ",
                TargetDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(2)
            });
        Assert.Equal(HttpStatusCode.Created, firstResponse.StatusCode);
        var first = await firstResponse.Content.ReadFromJsonAsync<ActionHistoryEntryDto>();
        Assert.NotNull(first);
        Assert.Equal("Contact customer", first!.ActionText);
        Assert.Equal("Initial note", first.Note);
        Assert.Equal(SqliteApiFactory.TestManagerId, first.CreatedBy);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
            var vehicle = await db.Vehicles.Include(item => item.Model).SingleAsync(item => item.Id == vehicleId);
            Assert.NotNull(vehicle);
            vehicle!.Update(
                vehicle.Vin,
                vehicle.StockNumber,
                vehicle.Model,
                vehicle.VehicleType,
                vehicle.ModelYear,
                DateOnly.FromDateTime(DateTime.UtcNow),
                vehicle.AskingPriceMinorUnits,
                DateOnly.FromDateTime(DateTime.UtcNow),
                DateTime.UtcNow);
            await db.SaveChangesAsync();
        }

        using var secondResponse = await client.PostAsJsonAsync(
            $"/api/v1/vehicles/{vehicleId}/actions",
            new ActionWriteRequest { ActionText = "Schedule follow-up", Status = "InProgress" });
        Assert.Equal(HttpStatusCode.Conflict, secondResponse.StatusCode);

        var history = await client.GetFromJsonAsync<ActionHistoryEntryDto[]>($"/api/v1/vehicles/{vehicleId}/actions");
        Assert.NotNull(history);
        Assert.Single(history!);
        Assert.Equal("Planned", history[0].Status);

        var detail = await client.GetFromJsonAsync<VehicleDto>($"/api/v1/vehicles/{vehicleId}");
        Assert.NotNull(detail);
        Assert.Equal(history[0].Id, detail!.CurrentAction!.Id);

        using var deactivated = await client.DeleteAsync($"/api/v1/vehicles/{vehicleId}");
        Assert.Equal(HttpStatusCode.NoContent, deactivated.StatusCode);
        using var followUp = await client.PostAsJsonAsync(
            $"/api/v1/vehicles/{vehicleId}/actions",
            new ActionWriteRequest { ActionText = "Confirm handover", Status = "Completed" });
        Assert.Equal(HttpStatusCode.Conflict, followUp.StatusCode);
        var retained = await client.GetFromJsonAsync<ActionHistoryEntryDto[]>($"/api/v1/vehicles/{vehicleId}/actions");
        Assert.Single(retained!);
    }

    [Fact]
    public async Task Repeated_idempotency_key_returns_original_action_without_adding_history()
    {
        using var factory = new SqliteApiFactory();
        var vehicleId = await SeedVehicleAsync(factory, 91);
        using var client = factory.CreateClient();
        const string key = "assessment-action-001";
        var request = new ActionWriteRequest { ActionText = "Contact customer", Status = "Planned" };

        using var firstResponse = await PostWithIdempotencyKeyAsync(client, vehicleId, key, request);
        using var retryResponse = await PostWithIdempotencyKeyAsync(
            client,
            vehicleId,
            key,
            new ActionWriteRequest { ActionText = "A changed retry body", Status = "Completed" });
        var first = await firstResponse.Content.ReadFromJsonAsync<ActionHistoryEntryDto>();
        var retry = await retryResponse.Content.ReadFromJsonAsync<ActionHistoryEntryDto>();
        var history = await client.GetFromJsonAsync<ActionHistoryEntryDto[]>($"/api/v1/vehicles/{vehicleId}/actions");

        Assert.Equal(HttpStatusCode.Created, firstResponse.StatusCode);
        Assert.Equal(HttpStatusCode.Created, retryResponse.StatusCode);
        Assert.NotNull(first);
        Assert.NotNull(retry);
        Assert.Equal(first!.Id, retry!.Id);
        Assert.Equal("Contact customer", retry.ActionText);
        Assert.Single(history!);
    }

    [Fact]
    public async Task Action_history_is_returned_newest_first_without_mutating_prior_entries()
    {
        using var factory = new SqliteApiFactory();
        var vehicleId = await SeedVehicleAsync(factory, 91);
        using var client = factory.CreateClient();

        using var firstResponse = await client.PostAsJsonAsync(
            $"/api/v1/vehicles/{vehicleId}/actions",
            new ActionWriteRequest { ActionText = "First plan", Status = "Planned" });
        Assert.Equal(HttpStatusCode.Created, firstResponse.StatusCode);
        var firstEntry = await firstResponse.Content.ReadFromJsonAsync<ActionHistoryEntryDto>();
        Assert.NotNull(firstEntry);

        await Task.Delay(20);
        using var secondResponse = await client.PostAsJsonAsync(
            $"/api/v1/vehicles/{vehicleId}/actions",
            new ActionWriteRequest { ActionText = "Follow-up plan", Status = "InProgress" });
        Assert.Equal(HttpStatusCode.Created, secondResponse.StatusCode);

        var history = await client.GetFromJsonAsync<ActionHistoryEntryDto[]>(
            $"/api/v1/vehicles/{vehicleId}/actions");
        Assert.NotNull(history);
        Assert.Equal(["First plan", "Follow-up plan"], history!.Select(entry => entry.ActionText));
        Assert.Equal(firstEntry!.Id, history[0].Id);
        Assert.Equal("Planned", history[0].Status);
    }

    [Fact]
    public async Task Concurrent_retries_with_the_same_key_append_only_one_action()
    {
        using var factory = new SqliteApiFactory();
        var vehicleId = await SeedVehicleAsync(factory, 91);
        using var client = factory.CreateClient();
        const string key = "concurrent-action-retry";
        var requests = Enumerable.Range(0, 8)
            .Select(_ => PostWithIdempotencyKeyAsync(
                client,
                vehicleId,
                key,
                new ActionWriteRequest { ActionText = "Contact customer", Status = "Planned" }));
        var responses = await Task.WhenAll(requests);
        try
        {
            Assert.All(responses, response => Assert.Equal(HttpStatusCode.Created, response.StatusCode));
            var entries = await Task.WhenAll(responses.Select(
                response => response.Content.ReadFromJsonAsync<ActionHistoryEntryDto>()));
            Assert.All(entries, entry => Assert.NotNull(entry));
            Assert.Single(entries.Select(entry => entry!.Id).Distinct());

            var history = await client.GetFromJsonAsync<ActionHistoryEntryDto[]>(
                $"/api/v1/vehicles/{vehicleId}/actions");
            Assert.Single(history!);
        }
        finally
        {
            foreach (var response in responses)
            {
                response.Dispose();
            }
        }
    }

    [Theory]
    [InlineData(90, true, 409)]
    [InlineData(91, false, 409)]
    [InlineData(91, true, 201)]
    public async Task First_action_requires_active_stock_older_than_ninety_days(
        int ageInDays,
        bool active,
        int expectedStatus)
    {
        using var factory = new SqliteApiFactory();
        var vehicleId = await SeedVehicleAsync(factory, ageInDays, active);
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync(
            $"/api/v1/vehicles/{vehicleId}/actions",
            new ActionWriteRequest { ActionText = "Start", Status = "Planned" });

        Assert.Equal((HttpStatusCode)expectedStatus, response.StatusCode);
    }

    [Fact]
    public async Task Invalid_action_payload_returns_validation_problem()
    {
        using var factory = new SqliteApiFactory();
        var vehicleId = await SeedVehicleAsync(factory, 91);
        using var client = factory.CreateClient();
        using var response = await client.PostAsJsonAsync(
            $"/api/v1/vehicles/{vehicleId}/actions",
            new ActionWriteRequest
            {
                ActionText = new string('x', 251),
                Status = "Unknown",
                Note = new string('n', 1001)
            });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("actionText", body);
        Assert.Contains("status", body);
        Assert.Contains("note", body);
    }

    [Fact]
    public async Task Appended_action_survives_api_host_recreation()
    {
        var databasePath = Path.Combine(Path.GetTempPath(), $"inventory-actions-{Guid.NewGuid():N}.db");
        try
        {
            Guid vehicleId;
            using (var firstFactory = new SqliteApiFactory(databasePath))
            {
                vehicleId = await SeedVehicleAsync(firstFactory, 91);
                using var client = firstFactory.CreateClient();
                using var response = await client.PostAsJsonAsync(
                    $"/api/v1/vehicles/{vehicleId}/actions",
                    new ActionWriteRequest { ActionText = "Persist this plan", Status = "Planned" });
                Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            }

            using var secondFactory = new SqliteApiFactory(databasePath);
            using var secondClient = secondFactory.CreateClient();
            var entries = await secondClient.GetFromJsonAsync<ActionHistoryEntryDto[]>(
                $"/api/v1/vehicles/{vehicleId}/actions");
            Assert.NotNull(entries);
            Assert.Single(entries!);
            Assert.Equal("Persist this plan", entries[0].ActionText);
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

    private static async Task<Guid> SeedVehicleAsync(
        SqliteApiFactory factory,
        int arrivalDaysAgo,
        bool active = true)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        var dealershipId = await TestData.AddDealershipAsync(db);
        var vehicle = TestData.NewVehicle(
            dealershipId,
            $"1HGCM82633A{Guid.NewGuid():N}"[..17].ToUpperInvariant(),
            DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-arrivalDaysAgo),
            active);
        db.Vehicles.Add(vehicle);
        await db.SaveChangesAsync();
        return vehicle.Id;
    }

    private static Task<HttpResponseMessage> PostWithIdempotencyKeyAsync(
        HttpClient client,
        Guid vehicleId,
        string key,
        ActionWriteRequest request)
    {
        var message = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/vehicles/{vehicleId}/actions")
        {
            Content = JsonContent.Create(request)
        };
        message.Headers.Add("Idempotency-Key", key);
        return client.SendAsync(message);
    }
}
