using InventoryDashboard.Application.Actions;
using InventoryDashboard.Application.Abstractions;
using InventoryDashboard.Application.Features.Actions.Contracts;
using InventoryDashboard.Domain.Actions;
using InventoryDashboard.Domain.Inventory;

namespace InventoryDashboard.ApplicationTests.Actions;

public sealed class ActionServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 4, 3, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Append_records_action_with_manager_scope_and_idempotency_key()
    {
        var operations = new FakeActionHistoryOperations();
        var lifecycle = new FakeVehicleLifecycleStore();
        var service = CreateService(operations, lifecycle);
        var request = ValidRequest();

        var result = await service.AppendAsync(
            lifecycle.DealershipId,
            lifecycle.VehicleId,
            "manager-1",
            " retry-1 ",
            request,
            CancellationToken.None);

        Assert.Same(operations.SavedResult, result);
        Assert.Equal("manager-1", operations.SavedEntry!.CreatedBy);
        Assert.Equal("retry-1", operations.SavedEntry.IdempotencyKey);
        Assert.Equal("Price review", operations.SavedEntry.ActionText);
        Assert.Equal(Now.UtcDateTime, operations.SavedEntry.RecordedAtUtc);
    }

    [Fact]
    public async Task Append_returns_existing_idempotent_result_without_loading_vehicle()
    {
        var operations = new FakeActionHistoryOperations { ExistingResult = new(17, "Existing", "Planned", null, null, "manager-1", Now.UtcDateTime) };
        var lifecycle = new FakeVehicleLifecycleStore { MissingVehicle = true };
        var service = CreateService(operations, lifecycle);

        var result = await service.AppendAsync(
            lifecycle.DealershipId,
            lifecycle.VehicleId,
            "manager-1",
            "retry-1",
            ValidRequest(),
            CancellationToken.None);

        Assert.Same(operations.ExistingResult, result);
        Assert.Equal(0, lifecycle.VehicleReadCalls);
        Assert.Equal(0, operations.SaveCalls);
    }

    [Fact]
    public async Task Append_rejects_non_aging_stock_before_persisting()
    {
        var operations = new FakeActionHistoryOperations();
        var lifecycle = new FakeVehicleLifecycleStore { ArrivalDate = DateOnly.FromDateTime(Now.UtcDateTime).AddDays(-90) };
        var service = CreateService(operations, lifecycle);

        var failure = await Assert.ThrowsAsync<ApplicationFailure>(() =>
            service.AppendAsync(
                lifecycle.DealershipId,
                lifecycle.VehicleId,
                "manager-1",
                null,
                ValidRequest(),
                CancellationToken.None));

        Assert.Equal(ApplicationFailureKind.Conflict, failure.Kind);
        Assert.Equal("action_not_eligible", failure.Code);
        Assert.Equal(0, operations.SaveCalls);
    }

    [Fact]
    public async Task Append_validates_request_before_idempotent_lookup()
    {
        var operations = new FakeActionHistoryOperations();
        var lifecycle = new FakeVehicleLifecycleStore();
        var service = CreateService(operations, lifecycle);

        var failure = await Assert.ThrowsAsync<ApplicationFailure>(() =>
            service.AppendAsync(
                lifecycle.DealershipId,
                lifecycle.VehicleId,
                "manager-1",
                "x".PadRight(129, 'x'),
                new ActionWriteRequest { ActionText = "", Status = "unknown" },
                CancellationToken.None));

        Assert.Equal(ApplicationFailureKind.Validation, failure.Kind);
        Assert.Equal(0, operations.IdempotencyLookups);
        Assert.Equal(0, operations.SaveCalls);
    }

    [Fact]
    public async Task GetHistory_preserves_the_chronological_order_returned_by_the_query_port()
    {
        var earlier = new ActionHistoryEntryDto(1, "First", "Planned", null, null, "manager-1", Now.AddDays(-1).UtcDateTime);
        var later = new ActionHistoryEntryDto(2, "Second", "Completed", null, null, "manager-1", Now.UtcDateTime);
        var operations = new FakeActionHistoryOperations { History = [earlier, later] };
        var lifecycle = new FakeVehicleLifecycleStore();
        var service = CreateService(operations, lifecycle);

        var result = await service.GetHistoryAsync(lifecycle.DealershipId, lifecycle.VehicleId, CancellationToken.None);

        Assert.Equal([earlier, later], result);
        Assert.Equal(lifecycle.DealershipId, operations.LastDealershipId);
        Assert.Equal(lifecycle.VehicleId, operations.LastVehicleId);
    }

    private static ActionService CreateService(
        FakeActionHistoryOperations operations,
        FakeVehicleLifecycleStore lifecycle) =>
        new(operations, lifecycle, new FixedTimeProvider(Now));

    private static ActionWriteRequest ValidRequest() => new()
    {
        ActionText = "Price review",
        Status = "Planned",
        Note = "Review market comps."
    };

    private sealed class FakeActionHistoryOperations : IActionHistoryOperations
    {
        public ActionHistoryEntryDto SavedResult { get; private set; } =
            new(1, "Price review", "Planned", null, null, "manager-1", Now.UtcDateTime);
        public ActionHistoryEntryDto? ExistingResult { get; init; }
        public ActionHistoryEntry? SavedEntry { get; private set; }
        public IReadOnlyList<ActionHistoryEntryDto> History { get; init; } = [];
        public Guid LastDealershipId { get; private set; }
        public Guid LastVehicleId { get; private set; }
        public int SaveCalls { get; private set; }
        public int IdempotencyLookups { get; private set; }

        public Task<IReadOnlyList<ActionHistoryEntryDto>> GetHistoryAsync(
            Guid dealershipId,
            Guid vehicleId,
            CancellationToken cancellationToken)
        {
            LastDealershipId = dealershipId;
            LastVehicleId = vehicleId;
            return Task.FromResult(History);
        }

        public Task<ActionHistoryEntryDto?> FindByIdempotencyKeyAsync(
            Guid dealershipId,
            Guid vehicleId,
            string idempotencyKey,
            CancellationToken cancellationToken)
        {
            IdempotencyLookups++;
            return Task.FromResult(ExistingResult);
        }

        public Task<ActionHistoryEntryDto> SaveActionAsync(
            Guid dealershipId,
            Guid vehicleId,
            ActionHistoryEntry entry,
            CancellationToken cancellationToken)
        {
            SaveCalls++;
            SavedEntry = entry;
            SavedResult = new(
                entry.Id,
                entry.ActionText,
                entry.Status.ToString(),
                entry.Note,
                entry.TargetDate,
                entry.CreatedBy,
                entry.RecordedAtUtc);
            return Task.FromResult(SavedResult);
        }
    }

    private sealed class FakeVehicleLifecycleStore : IVehicleLifecycleStore
    {
        private readonly Make _make = Make.Create("Honda");
        private readonly Dealership _dealership = new()
        {
            Id = Guid.NewGuid(),
            Name = "Test dealership",
            TimeZoneId = "UTC",
            CurrencyCode = "USD"
        };

        public Guid DealershipId => _dealership.Id;
        public Guid VehicleId { get; } = Guid.NewGuid();
        public DateOnly ArrivalDate { get; init; } = DateOnly.FromDateTime(Now.UtcDateTime).AddDays(-91);
        public bool MissingVehicle { get; init; }
        public int VehicleReadCalls { get; private set; }

        public Task<Dealership?> GetDealershipAsync(Guid dealershipId, CancellationToken cancellationToken) =>
            Task.FromResult<Dealership?>(_dealership);

        public Task<Vehicle?> GetVehicleAsync(Guid dealershipId, Guid vehicleId, CancellationToken cancellationToken)
        {
            VehicleReadCalls++;
            if (MissingVehicle || dealershipId != _dealership.Id || vehicleId != VehicleId)
            {
                return Task.FromResult<Vehicle?>(null);
            }

            var vehicle = Vehicle.Create(
                dealershipId,
                "1HGCM82633A004352",
                null,
                Model.Create(_make, "Civic"),
                VehicleType.Sedan,
                2024,
                ArrivalDate,
                2_000_000,
                DateOnly.FromDateTime(Now.UtcDateTime),
                Now.UtcDateTime,
                VehicleId);
            return Task.FromResult<Vehicle?>(vehicle);
        }

        public Task<bool> VinExistsAsync(
            Guid dealershipId,
            string normalizedVin,
            Guid? excludingVehicleId,
            CancellationToken cancellationToken) =>
            Task.FromResult(false);

        public Task<Model> ResolveModelAsync(string make, string model, CancellationToken cancellationToken) =>
            Task.FromResult(Model.Create(_make, model));

        public void AddVehicle(Vehicle vehicle)
        {
        }

        public Task SaveChangesAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
