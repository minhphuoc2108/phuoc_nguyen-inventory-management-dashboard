using InventoryDashboard.Domain.Inventory;
using InventoryDashboard.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace InventoryDashboard.IntegrationTests.Support;

internal static class TestData
{
    private static readonly Guid DefaultMakeId = Guid.Parse("aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa");
    private static readonly Guid DefaultModelId = Guid.Parse("bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb");

    private static Make NewDefaultMake() => Make.Create("Honda", DefaultMakeId);

    private static Model NewDefaultModel() => Model.Create(NewDefaultMake(), "Civic", DefaultModelId);

    public static async Task<Guid> AddDealershipAsync(InventoryDbContext db)
    {
        var dealership = await db.Dealerships.SingleOrDefaultAsync();
        if (dealership is null)
        {
            dealership = new Dealership
            {
                Id = Guid.Parse("dceea010-31e8-40b8-b10b-533119c63bd0"),
                Name = "Test Dealership",
                TimeZoneId = "UTC",
                CurrencyCode = "USD"
            };
            db.Dealerships.Add(dealership);
        }

        dealership.TimeZoneId = "UTC";
        var make = await db.Makes.SingleOrDefaultAsync(item => item.NormalizedName == "HONDA");
        if (make is null)
        {
            make = NewDefaultMake();
            db.Makes.Add(make);
        }

        if (!await db.Models.AnyAsync(item => item.MakeId == make.Id && item.NormalizedName == "CIVIC"))
        {
            db.Models.Add(Model.Create(make, "Civic", DefaultModelId));
        }

        await db.SaveChangesAsync();
        return dealership.Id;
    }

    public static Vehicle NewVehicle(
        Guid dealershipId,
        string vin,
        DateOnly? arrivalDate,
        bool active = true,
        long askingPriceMinorUnits = 2_100_000,
        Guid? id = null,
        VehicleType vehicleType = VehicleType.Sedan,
        int modelYear = 2023)
    {
        var vehicle = Vehicle.Create(
            dealershipId,
            vin,
            $"S-{vin[^4..]}",
            NewDefaultModel(),
            vehicleType,
            modelYear,
            arrivalDate,
            askingPriceMinorUnits,
            new DateOnly(2030, 1, 1),
            DateTime.UtcNow,
            id);
        vehicle.Model = null!;
        if (!active)
        {
            vehicle.Deactivate(DateTime.UtcNow);
        }

        return vehicle;
    }
}
