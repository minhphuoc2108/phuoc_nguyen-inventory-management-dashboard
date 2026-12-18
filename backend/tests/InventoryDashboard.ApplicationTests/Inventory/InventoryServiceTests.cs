using InventoryDashboard.Application.Abstractions;
using InventoryDashboard.Application.Features.Inventory.Contracts;
using InventoryDashboard.Application.Features.Inventory.Queries;
using InventoryDashboard.Application.Inventory;
using InventoryDashboard.Domain.Inventory;

namespace InventoryDashboard.ApplicationTests.Inventory;

public sealed class InventoryServiceTests
{
    [Fact]
    public async Task List_delegates_combined_search_criteria_and_returns_the_store_page()
    {
        var store = new FakeInventoryOperations();
        var service = CreateService(store, new FakeVehicleLifecycleStore());
        var query = new VehicleListQuery
        {
            Search = "Honda",
            Make = "Honda",
            Model = "Civic",
            MinAgeDays = 91,
            SortBy = "stockAgeDays",
            SortDirection = "desc"
        };

        var page = await service.ListAsync(Guid.NewGuid(), query, CancellationToken.None);

        Assert.Same(store.Page, page);
        Assert.Same(query, store.LastQuery);
    }

    [Fact]
    public async Task Create_validates_resolves_catalog_and_persists_through_the_lifecycle_port()
    {
        var store = new FakeInventoryOperations();
        var lifecycle = new FakeVehicleLifecycleStore();
        var service = CreateService(store, lifecycle);
        var dealershipId = Guid.NewGuid();
        var request = ValidRequest();

        var vehicle = await service.CreateAsync(dealershipId, request, CancellationToken.None);

        Assert.Equal(request.Vin, vehicle.Vin);
        Assert.Equal(dealershipId, lifecycle.SavedVehicle!.DealershipId);
        Assert.Equal("Civic", lifecycle.SavedVehicle.Model.Name);
        Assert.Equal(1, lifecycle.SaveCalls);
    }

    [Fact]
    public async Task Create_rejects_duplicate_vin_before_resolving_or_saving()
    {
        var lifecycle = new FakeVehicleLifecycleStore { VinAlreadyExists = true };
        var service = CreateService(new FakeInventoryOperations(), lifecycle);

        var failure = await Assert.ThrowsAsync<ApplicationFailure>(() =>
            service.CreateAsync(Guid.NewGuid(), ValidRequest(), CancellationToken.None));

        Assert.Equal(ApplicationFailureKind.Conflict, failure.Kind);
        Assert.Equal(0, lifecycle.ResolveCalls);
        Assert.Equal(0, lifecycle.SaveCalls);
    }

    [Fact]
    public async Task Update_applies_validated_changes_to_the_loaded_domain_vehicle()
    {
        var lifecycle = new FakeVehicleLifecycleStore();
        var service = CreateService(new FakeInventoryOperations(), lifecycle);
        var dealershipId = Guid.NewGuid();
        var created = await service.CreateAsync(dealershipId, ValidRequest(), CancellationToken.None);
        var updatedRequest = new VehicleWriteRequest
        {
            Vin = "1HGCM82633A004352",
            StockNumber = "STK-2",
            Make = "Honda",
            Model = "Civic",
            VehicleType = "Sedan",
            ModelYear = 2024,
            ArrivalDate = new DateOnly(2026, 1, 2),
            AskingPriceMinorUnits = 2_100_000
        };

        await service.UpdateAsync(dealershipId, created.Id, updatedRequest, CancellationToken.None);

        Assert.Equal(updatedRequest.Vin, lifecycle.SavedVehicle!.Vin);
        Assert.Equal(2, lifecycle.SaveCalls);
    }

    [Fact]
    public async Task Deactivate_is_idempotent_and_persists_only_the_first_transition()
    {
        var lifecycle = new FakeVehicleLifecycleStore();
        var service = CreateService(new FakeInventoryOperations(), lifecycle);
        var dealershipId = Guid.NewGuid();
        var created = await service.CreateAsync(dealershipId, ValidRequest(), CancellationToken.None);

        await service.DeactivateAsync(dealershipId, created.Id, CancellationToken.None);
        await service.DeactivateAsync(dealershipId, created.Id, CancellationToken.None);

        Assert.False(lifecycle.SavedVehicle!.IsActive);
        Assert.Equal(2, lifecycle.SaveCalls);
    }

    private static InventoryService CreateService(
        IInventoryOperations operations,
        FakeVehicleLifecycleStore lifecycle) =>
        new(operations, lifecycle, new FixedTimeProvider(new DateTimeOffset(2026, 4, 3, 12, 0, 0, TimeSpan.Zero)));

    private static VehicleWriteRequest ValidRequest() => new()
    {
        Vin = "1HGCM82633A004352",
        StockNumber = "STK-1",
        Make = "Honda",
        Model = "Civic",
        VehicleType = "Sedan",
        ModelYear = 2024,
        ArrivalDate = new DateOnly(2026, 1, 2),
        AskingPriceMinorUnits = 2_100_000
    };

    private sealed class FakeInventoryOperations : IInventoryOperations
    {
        public VehiclePageDto Page { get; } = new([], 1, 25, 0, null);
        public VehicleListQuery? LastQuery { get; private set; }
        public Guid LastDealershipId { get; private set; }

        public Task<VehiclePageDto> ListAsync(
            Guid dealershipId,
            VehicleListQuery query,
            CancellationToken cancellationToken)
        {
            LastDealershipId = dealershipId;
            LastQuery = query;
            return Task.FromResult(Page);
        }

        public Task<IReadOnlyList<MakeOptionDto>> ListMakesAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<MakeOptionDto>>([]);

        public Task<IReadOnlyList<ModelOptionDto>?> ListModelsAsync(Guid makeId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ModelOptionDto>?>([]);
    }

    private sealed class FakeVehicleLifecycleStore : IVehicleLifecycleStore
    {
        private readonly Dealership _dealership = new()
        {
            Id = Guid.NewGuid(),
            Name = "Test dealership",
            TimeZoneId = "UTC",
            CurrencyCode = "USD"
        };

        public Vehicle? SavedVehicle { get; private set; }
        public bool VinAlreadyExists { get; init; }
        public int SaveCalls { get; private set; }
        public int ResolveCalls { get; private set; }

        public Task<Dealership?> GetDealershipAsync(Guid dealershipId, CancellationToken cancellationToken)
        {
            _dealership.Id = dealershipId;
            return Task.FromResult<Dealership?>(_dealership);
        }

        public Task<Vehicle?> GetVehicleAsync(Guid dealershipId, Guid vehicleId, CancellationToken cancellationToken)
        {
            var vehicle = SavedVehicle;
            return Task.FromResult(vehicle?.Id == vehicleId && vehicle.DealershipId == dealershipId ? vehicle : null);
        }

        public Task<bool> VinExistsAsync(
            Guid dealershipId,
            string normalizedVin,
            Guid? excludingVehicleId,
            CancellationToken cancellationToken)
        {
            var vehicle = SavedVehicle;
            return Task.FromResult(VinAlreadyExists || (
                vehicle?.DealershipId == dealershipId &&
                vehicle.Vin == normalizedVin &&
                vehicle.Id != excludingVehicleId));
        }

        public Task<Model> ResolveModelAsync(string make, string model, CancellationToken cancellationToken)
        {
            ResolveCalls++;
            return Task.FromResult(Model.Create(Make.Create(make), model));
        }

        public void AddVehicle(Vehicle vehicle) => SavedVehicle = vehicle;

        public Task SaveChangesAsync(CancellationToken cancellationToken)
        {
            SaveCalls++;
            return Task.CompletedTask;
        }
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
