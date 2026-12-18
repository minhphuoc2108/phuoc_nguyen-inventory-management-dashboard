using System.Net;
using System.Net.Http.Json;
using InventoryDashboard.Domain.Actions;
using InventoryDashboard.Application.Features.Dashboard.Contracts;
using InventoryDashboard.Domain.Inventory;
using InventoryDashboard.Infrastructure.Persistence;
using InventoryDashboard.IntegrationTests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace InventoryDashboard.IntegrationTests.Features.Dashboard;

public sealed class DashboardQueryTests
{
    [Fact]
    public async Task Summary_counts_active_aging_and_unknown_age_vehicles()
    {
        using var factory = new SqliteApiFactory();
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        var dealershipId = await TestData.AddDealershipAsync(db);
        var agingVehicle = TestData.NewVehicle(dealershipId, "JH4KA8260MC001234", today.AddDays(-91));
        var boundaryVehicle = TestData.NewVehicle(dealershipId, "2T1BURHE5JC001234", today.AddDays(-90));
        var unknownAgeVehicle = TestData.NewVehicle(dealershipId, "1N4AL3AP7JC001234", null);
        var futureDateVehicle = TestData.NewVehicle(dealershipId, "3N1AB7AP0JY245678", today.AddDays(1));
        var inactiveVehicle = TestData.NewVehicle(dealershipId, "1G1ZD5ST0JF123456", today.AddDays(-120), false);
        db.Vehicles.AddRange(agingVehicle, boundaryVehicle, unknownAgeVehicle, futureDateVehicle, inactiveVehicle);
        db.ActionHistory.AddRange(
            new ActionHistoryEntry
            {
                VehicleId = agingVehicle.Id,
                ActionText = "Initial plan",
                Status = ActionStatus.Planned,
                RecordedAtUtc = DateTime.UtcNow
            },
            new ActionHistoryEntry
            {
                VehicleId = agingVehicle.Id,
                ActionText = "In progress",
                Status = ActionStatus.InProgress,
                RecordedAtUtc = DateTime.UtcNow
            },
            new ActionHistoryEntry
            {
                VehicleId = inactiveVehicle.Id,
                ActionText = "Inactive status",
                Status = ActionStatus.Completed,
                RecordedAtUtc = DateTime.UtcNow
            });
        await db.SaveChangesAsync();
        using var client = factory.CreateClient();

        var summary = await client.GetFromJsonAsync<DashboardSummaryDto>("/api/v1/dashboard/summary");

        Assert.NotNull(summary);
        Assert.Equal(4, summary!.TotalActive);
        Assert.Equal(1, summary.AgingCount);
        Assert.Equal(2, summary.UnknownAgeCount);
        Assert.Equal(1, summary.ActionStatusCounts[nameof(ActionStatus.InProgress)]);
        Assert.Equal(0, summary.ActionStatusCounts[nameof(ActionStatus.Planned)]);
        Assert.Equal(0, summary.ActionStatusCounts[nameof(ActionStatus.Completed)]);
    }

    [Fact]
    public async Task Unknown_vehicle_returns_not_found_problem()
    {
        using var factory = new SqliteApiFactory();
        using var client = factory.CreateClient();
        using var response = await client.GetAsync($"/api/v1/vehicles/{Guid.NewGuid()}");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.StartsWith("application/problem+json", response.Content.Headers.ContentType?.ToString());
    }
}
