using InventoryDashboard.Application.Abstractions;
using InventoryDashboard.Application.Features.Inventory.Contracts;
using InventoryDashboard.Application.Inventory;
using InventoryDashboard.Domain.Inventory;

namespace InventoryDashboard.ApplicationTests.Import;

public sealed class VehicleImportServiceTests
{
    private static readonly DateOnly Today = new(2026, 4, 3);
    private static readonly DateTimeOffset UtcNow = new(2026, 4, 3, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Import_validates_rows_and_saves_the_whole_batch_atomically()
    {
        var row = ValidRow();
        var parser = new FakeCsvParser(new([row], []));
        var store = new FakeImportStore();
        var service = CreateService(parser, store);
        var dealershipId = Guid.NewGuid();

        var result = await service.ImportAsync(dealershipId, new MemoryStream(), CancellationToken.None);

        Assert.Equal(1, result.ImportedCount);
        Assert.Equal(dealershipId, store.SavedDealershipId);
        var vehicle = Assert.Single(store.SavedVehicles);
        Assert.Equal(row.Request.Vin, vehicle.Vin);
        Assert.Equal(Today.AddDays(-91), vehicle.ArrivalDate);
        Assert.Equal(UtcNow.UtcDateTime, vehicle.CreatedAtUtc);
        Assert.Equal("Civic", vehicle.Model.Name);
        Assert.Equal(1, store.SaveCalls);
    }

    [Fact]
    public async Task Import_rejects_invalid_rows_without_resolving_or_saving()
    {
        var invalid = ValidRow() with
        {
            Request = new VehicleWriteRequest
            {
                Vin = "1HGCM82633A004352",
                Make = "Honda",
                Model = "Civic",
                VehicleType = "Sedan",
                ModelYear = 1800,
                ArrivalDate = Today,
                AskingPriceMinorUnits = 2_000_000
            }
        };
        var invalidSecond = ValidRow(3) with
        {
            Request = new VehicleWriteRequest
            {
                Vin = "1HGCM82633A004353",
                Make = "Honda",
                Model = "Civic",
                VehicleType = "Sedan",
                ModelYear = 2024,
                ArrivalDate = Today,
                AskingPriceMinorUnits = 0
            }
        };
        var store = new FakeImportStore();
        var service = CreateService(new FakeCsvParser(new([invalid, invalidSecond], [])), store);

        var failure = await Assert.ThrowsAsync<ApplicationFailure>(() =>
            service.ImportAsync(Guid.NewGuid(), new MemoryStream(), CancellationToken.None));

        Assert.Equal(ApplicationFailureKind.Validation, failure.Kind);
        Assert.Contains(failure.ImportErrors!, error => error.RowNumber == invalid.RowNumber && error.Field == "ModelYear");
        Assert.Contains(failure.ImportErrors!, error => error.RowNumber == invalidSecond.RowNumber && error.Field == "AskingPrice");
        Assert.Equal(0, store.ResolveCalls);
        Assert.Equal(0, store.SaveCalls);
    }

    [Fact]
    public async Task Import_rejects_duplicate_vins_in_the_file_before_writing()
    {
        var first = ValidRow();
        var second = ValidRow(2) with
        {
            Request = new VehicleWriteRequest
            {
                Vin = first.Request.Vin.ToLowerInvariant(),
                Make = "Honda",
                Model = "Civic",
                VehicleType = "Sedan",
                ModelYear = 2024,
                ArrivalDate = Today,
                AskingPriceMinorUnits = 2_000_000
            }
        };
        var store = new FakeImportStore();
        var service = CreateService(new FakeCsvParser(new([first, second], [])), store);

        var failure = await Assert.ThrowsAsync<ApplicationFailure>(() =>
            service.ImportAsync(Guid.NewGuid(), new MemoryStream(), CancellationToken.None));

        Assert.Equal(ApplicationFailureKind.Validation, failure.Kind);
        Assert.Equal(2, failure.ImportErrors!.Count(error => error.Code == "duplicate_vin"));
        Assert.Equal(0, store.SaveCalls);
    }

    [Fact]
    public async Task Import_reports_existing_vin_conflicts_without_writing()
    {
        var row = ValidRow();
        var store = new FakeImportStore { ExistingVins = [row.Request.Vin] };
        var service = CreateService(new FakeCsvParser(new([row], [])), store);

        var failure = await Assert.ThrowsAsync<ApplicationFailure>(() =>
            service.ImportAsync(Guid.NewGuid(), new MemoryStream(), CancellationToken.None));

        Assert.Equal(ApplicationFailureKind.Conflict, failure.Kind);
        Assert.Equal("duplicate_vin", Assert.Single(failure.ImportErrors!).Code);
        Assert.Equal(0, store.SaveCalls);
    }

    [Fact]
    public async Task Import_reports_database_race_conflicts_after_atomic_write()
    {
        var row = ValidRow();
        var store = new FakeImportStore { RacedVins = [row.Request.Vin] };
        var service = CreateService(new FakeCsvParser(new([row], [])), store);

        var failure = await Assert.ThrowsAsync<ApplicationFailure>(() =>
            service.ImportAsync(Guid.NewGuid(), new MemoryStream(), CancellationToken.None));

        Assert.Equal(ApplicationFailureKind.Conflict, failure.Kind);
        Assert.Contains("another request", Assert.Single(failure.ImportErrors!).Message);
        Assert.Equal(1, store.SaveCalls);
    }

    [Fact]
    public async Task Import_rejects_parser_errors_before_accessing_inventory()
    {
        var store = new FakeImportStore();
        var parser = new FakeCsvParser(new([], [new VehicleImportError(0, "VIN", "invalid_csv", "Malformed CSV.")]));
        var service = CreateService(parser, store);

        var failure = await Assert.ThrowsAsync<ApplicationFailure>(() =>
            service.ImportAsync(Guid.NewGuid(), new MemoryStream(), CancellationToken.None));

        Assert.Equal(ApplicationFailureKind.Validation, failure.Kind);
        Assert.Equal(0, store.ResolveCalls);
        Assert.Equal(0, store.SaveCalls);
    }

    private static VehicleImportService CreateService(IVehicleCsvParser parser, IInventoryImportStore store) =>
        new(parser, store, new FixedTimeProvider(UtcNow));

    private static VehicleCsvRow ValidRow(int rowNumber = 2) =>
        new(rowNumber, new VehicleWriteRequest
        {
            Vin = "1HGCM82633A004352",
            StockNumber = "STK-1",
            Make = "Honda",
            Model = "Civic",
            VehicleType = "Sedan",
            ModelYear = 2024,
            ArrivalDate = Today.AddDays(-91),
            AskingPriceMinorUnits = 2_000_000
        });

    private sealed class FakeCsvParser(VehicleCsvParseResult result) : IVehicleCsvParser
    {
        public Task<VehicleCsvParseResult> ParseAsync(
            Stream input,
            string currencyCode,
            CancellationToken cancellationToken) =>
            Task.FromResult(result);
    }

    private sealed class FakeImportStore : IInventoryImportStore
    {
        private static readonly Make Honda = Make.Create("Honda");

        public IReadOnlyCollection<string> ExistingVins { get; init; } = [];
        public IReadOnlyCollection<string> RacedVins { get; init; } = [];
        public Guid SavedDealershipId { get; private set; }
        public IReadOnlyList<Vehicle> SavedVehicles { get; private set; } = [];
        public int ResolveCalls { get; private set; }
        public int SaveCalls { get; private set; }

        public Task<Dealership?> GetDealershipAsync(Guid dealershipId, CancellationToken cancellationToken) =>
            Task.FromResult<Dealership?>(new Dealership
            {
                Id = dealershipId,
                Name = "Test dealership",
                TimeZoneId = "UTC",
                CurrencyCode = "USD"
            });

        public Task<IReadOnlyCollection<string>> FindExistingVinsAsync(
            Guid dealershipId,
            IReadOnlyCollection<string> vins,
            CancellationToken cancellationToken) =>
            Task.FromResult(ExistingVins);

        public Task<Model> ResolveModelAsync(string make, string model, CancellationToken cancellationToken)
        {
            ResolveCalls++;
            return Task.FromResult(Model.Create(Honda, model));
        }

        public Task<IReadOnlyCollection<string>> SaveAtomicallyAsync(
            Guid dealershipId,
            IReadOnlyList<Vehicle> vehicles,
            CancellationToken cancellationToken)
        {
            SaveCalls++;
            SavedDealershipId = dealershipId;
            SavedVehicles = vehicles;
            return Task.FromResult(RacedVins);
        }
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
