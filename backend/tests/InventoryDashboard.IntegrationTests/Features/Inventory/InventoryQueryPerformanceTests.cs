using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Runtime.InteropServices;
using InventoryDashboard.Application.Features.Inventory.Contracts;
using InventoryDashboard.Domain.Inventory;
using InventoryDashboard.Infrastructure.Persistence;
using InventoryDashboard.IntegrationTests.Support;
using InventoryDashboard.Infrastructure.Persistence.Adapters;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit.Abstractions;

namespace InventoryDashboard.IntegrationTests.Features.Inventory;

public sealed class InventoryQueryPerformanceTests(ITestOutputHelper output)
{
    [Fact]
    public async Task Filtered_sorted_inventory_query_returns_within_two_seconds_for_five_thousand_vehicles()
    {
        using var factory = new SqliteApiFactory();
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
            var dealershipId = await TestData.AddDealershipAsync(db);
            var catalogResolver = new VehicleCatalogResolver(db);
            var vehicles = new List<Vehicle>(5_000);
            for (var index = 0; index < 5_000; index++)
            {
                var makeName = index % 2 == 0 ? "Honda" : "Toyota";
                var modelName = index % 3 == 0 ? "Accord" : "Civic";
                var model = await catalogResolver.ResolveModelAsync(makeName, modelName, CancellationToken.None);
                vehicles.Add(Vehicle.Create(
                    dealershipId,
                    $"1HGCM82633A{index:D6}",
                    $"STK-{index:D5}",
                    model,
                    VehicleType.Sedan,
                    2021 + index % 5,
                    today.AddDays(-(index % 180)),
                    2_000_000 + index,
                    today.AddDays(1),
                    DateTime.UtcNow));
            }

            db.Vehicles.AddRange(vehicles);
            await db.SaveChangesAsync();
            await db.Database.OpenConnectionAsync();
            await using var planCommand = db.Database.GetDbConnection().CreateCommand();
            planCommand.CommandText = """
                EXPLAIN QUERY PLAN
                SELECT vehicle."Id"
                FROM "Vehicles" AS vehicle
                INNER JOIN "Models" AS model ON vehicle."ModelId" = model."Id"
                INNER JOIN "Makes" AS make ON model."MakeId" = make."Id"
                WHERE vehicle."IsActive" = 1
                  AND vehicle."ArrivalDate" >= $minArrivalDate
                  AND vehicle."ArrivalDate" <= $maxArrivalDate
                  AND make."NormalizedName" = $make
                  AND instr(lower(make."Name"), $term) > 0
                ORDER BY CASE WHEN vehicle."ArrivalDate" IS NULL OR vehicle."ArrivalDate" > $today THEN 1 ELSE 0 END,
                         vehicle."ArrivalDate" ASC,
                         vehicle."Id" ASC
                LIMIT 50
                """;
            planCommand.Parameters.Add(new SqliteParameter("$minArrivalDate", today.AddDays(-120).ToString("yyyy-MM-dd")));
            planCommand.Parameters.Add(new SqliteParameter("$maxArrivalDate", today.AddDays(-30).ToString("yyyy-MM-dd")));
            planCommand.Parameters.Add(new SqliteParameter("$today", today.ToString("yyyy-MM-dd")));
            planCommand.Parameters.Add(new SqliteParameter("$make", "HONDA"));
            planCommand.Parameters.Add(new SqliteParameter("$term", "honda"));
            await using var planReader = await planCommand.ExecuteReaderAsync();
            var plan = new List<string>();
            while (await planReader.ReadAsync())
            {
                plan.Add(planReader.GetString(3));
            }

            output.WriteLine($"Representative SQLite query plan: {string.Join(" | ", plan)}");
            var summaryPlans = new[]
            {
                ("Active inventory count", """
                    EXPLAIN QUERY PLAN
                    SELECT COUNT(*)
                    FROM "Vehicles"
                    WHERE "IsActive" = 1
                    """),
                ("Latest action status counts", """
                    EXPLAIN QUERY PLAN
                    SELECT "action"."Status", COUNT(*)
                    FROM "ActionHistory" AS "action"
                    INNER JOIN "Vehicles" AS "vehicle" ON "action"."VehicleId" = "vehicle"."Id"
                    WHERE "vehicle"."IsActive" = 1
                      AND NOT EXISTS (
                          SELECT 1
                          FROM "ActionHistory" AS "later"
                          WHERE "later"."VehicleId" = "action"."VehicleId"
                            AND "later"."Id" > "action"."Id")
                    GROUP BY "action"."Status"
                    """)
            };
            foreach (var (name, sql) in summaryPlans)
            {
                await using var summaryPlanCommand = db.Database.GetDbConnection().CreateCommand();
                summaryPlanCommand.CommandText = sql;
                await using var summaryPlanReader = await summaryPlanCommand.ExecuteReaderAsync();
                var summaryPlan = new List<string>();
                while (await summaryPlanReader.ReadAsync())
                {
                    summaryPlan.Add(summaryPlanReader.GetString(3));
                }

                output.WriteLine($"{name} SQLite query plan: {string.Join(" | ", summaryPlan)}");
            }
        }

        using var client = factory.CreateClient();
        var stopwatch = Stopwatch.StartNew();
        using var response = await client.GetAsync(
            "/api/v1/vehicles?search=honda&make=Honda&minAgeDays=30&maxAgeDays=120&sortBy=stockAgeDays&sortDirection=desc&page=1&pageSize=50");
        stopwatch.Stop();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<VehiclePageDto>();
        Assert.NotNull(result);
        Assert.Equal(50, result!.Items.Count);
        Assert.Equal(1_288, result.TotalCount);
        output.WriteLine(
            $"5,000-vehicle filtered/sorted API response: {stopwatch.Elapsed.TotalMilliseconds:F1} ms; " +
            $"{RuntimeInformation.OSDescription}; {Environment.ProcessorCount} logical processors; .NET {Environment.Version}.");
        Assert.True(
            stopwatch.Elapsed < TimeSpan.FromSeconds(2),
            $"The filtered inventory API response took {stopwatch.Elapsed.TotalMilliseconds:F1} ms; target is under 2,000 ms.");
    }
}
