using System.Net;
using System.Net.Http.Json;
using InventoryDashboard.Application.Features.Dashboard.Contracts;
using InventoryDashboard.Domain.Actions;
using InventoryDashboard.Domain.Inventory;
using InventoryDashboard.Infrastructure.Persistence;
using InventoryDashboard.IntegrationTests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace InventoryDashboard.IntegrationTests.Features.Dashboard;

public sealed class DashboardActionPrioritiesTests
{
    [Fact]
    public async Task Action_priorities_returns_oldest_active_aging_vehicles_without_action_history()
    {
        using var factory = new SqliteApiFactory();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        var dealershipId = await TestData.AddDealershipAsync(db);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var oldest = TestData.NewVehicle(
            dealershipId,
            "1HGCM82633A000001",
            today.AddDays(-500),
            id: Guid.Parse("00000000-0000-0000-0000-000000000001"));
        var tiedFirst = TestData.NewVehicle(
            dealershipId,
            "1HGCM82633A000002",
            today.AddDays(-365),
            id: Guid.Parse("00000000-0000-0000-0000-000000000002"));
        var tiedSecond = TestData.NewVehicle(
            dealershipId,
            "1HGCM82633A000003",
            today.AddDays(-365),
            id: Guid.Parse("00000000-0000-0000-0000-000000000003"));
        var middle = TestData.NewVehicle(dealershipId, "1HGCM82633A000004", today.AddDays(-200));
        var threshold = TestData.NewVehicle(dealershipId, "1HGCM82633A000005", today.AddDays(-91));
        var handled = TestData.NewVehicle(dealershipId, "1HGCM82633A000006", today.AddDays(-600));
        var boundary = TestData.NewVehicle(dealershipId, "1HGCM82633A000007", today.AddDays(-90));
        var inactive = TestData.NewVehicle(
            dealershipId,
            "1HGCM82633A000008",
            today.AddDays(-700),
            active: false);
        var unknown = TestData.NewVehicle(dealershipId, "1HGCM82633A000009", null);
        db.Vehicles.AddRange(oldest, tiedFirst, tiedSecond, middle, threshold, handled, boundary, inactive, unknown);
        db.ActionHistory.Add(new ActionHistoryEntry
        {
            VehicleId = handled.Id,
            ActionText = "Already contacted",
            Status = ActionStatus.Completed,
            RecordedAtUtc = DateTime.UtcNow
        });
        await db.SaveChangesAsync();

        using var client = factory.CreateClient();
        var limited = await client.GetFromJsonAsync<ActionPriorityListDto>(
            $"/api/v1/dealerships/{dealershipId}/inventory/action-priorities?limit=3");
        var all = await client.GetFromJsonAsync<ActionPriorityListDto>(
            $"/api/v1/dealerships/{dealershipId}/inventory/action-priorities");

        Assert.NotNull(limited);
        Assert.Equal(5, limited!.TotalEligibleCount);
        Assert.Equal(3, limited.Items.Count);
        Assert.Equal(
            new[] { oldest.Id, tiedFirst.Id, tiedSecond.Id },
            limited.Items.Select(vehicle => vehicle.Id));
        Assert.All(limited.Items, vehicle =>
        {
            Assert.True(vehicle.IsActive);
            Assert.True(vehicle.IsAging);
            Assert.Null(vehicle.CurrentAction);
        });

        Assert.NotNull(all);
        Assert.Equal(5, all!.TotalEligibleCount);
        Assert.Equal(5, all.Items.Count);
        Assert.DoesNotContain(all.Items, vehicle => vehicle.Id == handled.Id);
        Assert.DoesNotContain(all.Items, vehicle => vehicle.Id == boundary.Id);
        Assert.DoesNotContain(all.Items, vehicle => vehicle.Id == inactive.Id);
        Assert.DoesNotContain(all.Items, vehicle => vehicle.Id == unknown.Id);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(6)]
    public async Task Action_priorities_rejects_limits_outside_three_to_five(int limit)
    {
        using var factory = new SqliteApiFactory();
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(
            $"/api/v1/dealerships/{SqliteApiFactory.DealershipId}/inventory/action-priorities?limit={limit}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.StartsWith("application/problem+json", response.Content.Headers.ContentType?.ToString());
    }

    [Fact]
    public async Task Action_priorities_rejects_a_dealership_outside_the_manager_scope()
    {
        using var factory = new SqliteApiFactory();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        await TestData.AddDealershipAsync(db);
        var otherDealershipId = Guid.NewGuid();
        db.Dealerships.Add(new Dealership
        {
            Id = otherDealershipId,
            Name = "Other Dealership",
            TimeZoneId = "UTC",
            CurrencyCode = "USD"
        });
        await db.SaveChangesAsync();

        using var client = factory.CreateClient();
        using var response = await client.GetAsync(
            $"/api/v1/dealerships/{otherDealershipId}/inventory/action-priorities");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }
}
