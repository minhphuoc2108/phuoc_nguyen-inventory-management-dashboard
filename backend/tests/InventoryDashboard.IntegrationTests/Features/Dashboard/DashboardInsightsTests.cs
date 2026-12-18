using System.Net.Http.Json;
using InventoryDashboard.Domain.Actions;
using InventoryDashboard.Application.Features.Dashboard.Contracts;
using InventoryDashboard.Domain.Inventory;
using InventoryDashboard.Infrastructure.Persistence;
using InventoryDashboard.IntegrationTests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace InventoryDashboard.IntegrationTests.Features.Dashboard;

public sealed class DashboardInsightsTests
{
    [Fact]
    public async Task Summary_aggregates_every_active_vehicle_and_only_latest_action_status()
    {
        using var factory = new SqliteApiFactory();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        var dealershipId = await TestData.AddDealershipAsync(db);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var ages = new[] { 0, 30, 31, 60, 61, 90, 91, 120, 121, 180, 181 };
        var vehicles = ages.Select((age, index) =>
        {
            var vehicle = TestData.NewVehicle(
                dealershipId,
                $"1HGCM82633A{index + 100:000000}",
                today.AddDays(-age),
                askingPriceMinorUnits: 100 + index);
            return vehicle;
        }).ToArray();
        var unknown = TestData.NewVehicle(dealershipId, "1HGCM82633A000111", null, askingPriceMinorUnits: 111);
        var future = TestData.NewVehicle(dealershipId, "1HGCM82633A000112", today.AddDays(1), askingPriceMinorUnits: 112);
        var inactive = TestData.NewVehicle(
            dealershipId,
            "1HGCM82633A000113",
            today.AddDays(-200),
            false,
            askingPriceMinorUnits: 113);
        db.Vehicles.AddRange(vehicles);
        db.Vehicles.AddRange(unknown, future, inactive);
        db.ActionHistory.AddRange(
            new ActionHistoryEntry
            {
                VehicleId = vehicles[6].Id,
                ActionText = "Initial plan",
                Status = ActionStatus.Planned,
                RecordedAtUtc = DateTime.UtcNow.AddMinutes(-1)
            },
            new ActionHistoryEntry
            {
                VehicleId = vehicles[6].Id,
                ActionText = "Current plan",
                Status = ActionStatus.InProgress,
                RecordedAtUtc = DateTime.UtcNow
            },
            new ActionHistoryEntry
            {
                VehicleId = inactive.Id,
                ActionText = "Inactive history",
                Status = ActionStatus.Completed,
                RecordedAtUtc = DateTime.UtcNow
            });
        await db.SaveChangesAsync();

        using var client = factory.CreateClient();
        var summary = await client.GetFromJsonAsync<DashboardSummaryDto>("/api/v1/dashboard/summary");

        Assert.NotNull(summary);
        Assert.Equal(13, summary!.TotalActive);
        Assert.Equal(5, summary.AgingCount);
        Assert.Equal(4, summary.AgingWithoutActionCount);
        Assert.Equal(2, summary.UnknownAgeCount);
        Assert.Equal(1_378, summary.AskingPriceTotalMinorUnits);
        Assert.Equal("USD", summary.CurrencyCode);
        Assert.Equal(
            new[] { "0-30", "31-60", "61-89", "90+" },
            summary.AgeDistribution.Select(bucket => bucket.Key));
        Assert.Equal(
            new[] { "0–30 days", "31–60 days", "61–89 days", "90+ days" },
            summary.AgeDistribution.Select(bucket => bucket.Label));
        Assert.Equal(new[] { 2, 2, 1, 6 }, summary.AgeDistribution.Select(bucket => bucket.Count));
        Assert.Equal(new long[] { 201, 205, 104, 645 },
            summary.AgeDistribution.Select(bucket => bucket.AskingPriceTotalMinorUnits));
        Assert.Equal(summary.TotalActive - summary.UnknownAgeCount,
            summary.AgeDistribution.Sum(bucket => bucket.Count));
        Assert.DoesNotContain(summary.AgeDistribution, bucket => bucket.Key == "unknown");
        Assert.Equal(1, summary.ActionStatusCounts[nameof(ActionStatus.InProgress)]);
        Assert.Equal(0, summary.ActionStatusCounts[nameof(ActionStatus.Planned)]);
        Assert.Equal(0, summary.ActionStatusCounts[nameof(ActionStatus.Completed)]);
    }
}
