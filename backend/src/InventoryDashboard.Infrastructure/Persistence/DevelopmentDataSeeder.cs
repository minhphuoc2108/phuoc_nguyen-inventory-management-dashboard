using InventoryDashboard.Domain.Inventory;
using InventoryDashboard.Infrastructure.Persistence.Adapters;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.EntityFrameworkCore;

namespace InventoryDashboard.Infrastructure.Persistence;

public sealed class DevelopmentDataSeeder(
    InventoryDbContext dbContext,
    VehicleCatalogResolver catalogResolver,
    IConfiguration configuration,
    IHostEnvironment environment,
    TimeProvider timeProvider)
{
    public async Task SeedAsync(CancellationToken cancellationToken = default)
    {
        var options = configuration.GetSection("Inventory:Dealership").Get<DealershipSettings>()
            ?? throw new InvalidOperationException("Inventory:Dealership configuration is required.");
        var dealership = await dbContext.Dealerships.FindAsync([options.Id], cancellationToken);
        if (dealership is null)
        {
            dealership = new Dealership
            {
                Id = options.Id,
                Name = options.Name,
                TimeZoneId = options.TimeZoneId,
                CurrencyCode = options.CurrencyCode
            };
            dbContext.Dealerships.Add(dealership);
        }

        if (!environment.IsDevelopment() ||
            !configuration.GetValue<bool>("Inventory:SeedDemoData") ||
            await dbContext.Vehicles.AnyAsync(cancellationToken))
        {
            await dbContext.SaveChangesAsync(cancellationToken);
            return;
        }

        var timeZone = TimeZoneInfo.FindSystemTimeZoneById(options.TimeZoneId);
        var localToday = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(timeProvider.GetUtcNow(), timeZone).DateTime);
        var makes = new[] { "Honda", "Ford", "Toyota", "BMW", "Tesla", "Chevrolet", "Subaru" };
        var models = new[] { "Accord", "F-150", "Camry", "330i", "Model 3", "Equinox", "Outback" };
        var types = Enum.GetValues<VehicleType>();
        var ageOffsets = new[] { 0, 15, 30, 31, 45, 60, 61, 75, 90, 91, 100, 120, 121, 150, 180, 181, 240 };

        for (var index = 0; index < 100; index++)
        {
            var model = await catalogResolver.ResolveModelAsync(
                makes[index % makes.Length],
                models[index % models.Length],
                cancellationToken);
            var now = timeProvider.GetUtcNow().UtcDateTime;
            dbContext.Vehicles.Add(Vehicle.Create(
                dealership.Id,
                $"1DUMMY{index + 1:00000000000}",
                $"DEMO-{index + 1:000}",
                model,
                types[index % types.Length],
                2018 + index % 9,
                index == 99 ? null : localToday.AddDays(-ageOffsets[index % ageOffsets.Length]),
                1_500_000 + index * 25_000L,
                localToday,
                now,
                Guid.Parse($"00000000-0000-4000-8000-{index + 1:000000000000}")));
        }

        await dbContext.SaveChangesAsync(cancellationToken);
    }
}
