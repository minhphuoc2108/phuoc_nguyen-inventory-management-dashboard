namespace InventoryDashboard.Domain.Inventory;

using InventoryDashboard.Domain.Actions;

public sealed class Vehicle
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid DealershipId { get; private set; }
    public Dealership? Dealership { get; private set; }
    public string Vin { get; private set; } = string.Empty;
    public string? StockNumber { get; private set; }
    public Guid ModelId { get; private set; }
    public Model Model { get; set; } = null!;
    public VehicleType VehicleType { get; private set; }
    public int ModelYear { get; private set; }
    public DateOnly? ArrivalDate { get; private set; }
    public long AskingPriceMinorUnits { get; private set; }
    public bool IsActive { get; private set; } = true;
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime UpdatedAtUtc { get; private set; }
    public ICollection<ActionHistoryEntry> ActionHistory { get; } = [];

    public static Vehicle Create(
        Guid dealershipId,
        string vin,
        string? stockNumber,
        Model model,
        VehicleType vehicleType,
        int modelYear,
        DateOnly? arrivalDate,
        long askingPriceMinorUnits,
        DateOnly dealershipLocalToday,
        DateTime nowUtc,
        Guid? id = null)
    {
        Validate(vin, stockNumber, vehicleType, modelYear, arrivalDate, askingPriceMinorUnits, dealershipLocalToday);
        ArgumentNullException.ThrowIfNull(model);

        var normalizedVin = vin.Trim().ToUpperInvariant();
        return new Vehicle
        {
            Id = id ?? Guid.NewGuid(),
            DealershipId = dealershipId,
            Vin = normalizedVin,
            StockNumber = NormalizeOptional(stockNumber),
            Model = model,
            ModelId = model.Id,
            VehicleType = vehicleType,
            ModelYear = modelYear,
            ArrivalDate = arrivalDate,
            AskingPriceMinorUnits = askingPriceMinorUnits,
            CreatedAtUtc = nowUtc,
            UpdatedAtUtc = nowUtc
        };
    }

    public void Update(
        string vin,
        string? stockNumber,
        Model model,
        VehicleType vehicleType,
        int modelYear,
        DateOnly? arrivalDate,
        long askingPriceMinorUnits,
        DateOnly dealershipLocalToday,
        DateTime updatedAtUtc)
    {
        Validate(vin, stockNumber, vehicleType, modelYear, arrivalDate, askingPriceMinorUnits, dealershipLocalToday);
        ArgumentNullException.ThrowIfNull(model);

        Vin = vin.Trim().ToUpperInvariant();
        StockNumber = NormalizeOptional(stockNumber);
        Model = model;
        ModelId = model.Id;
        VehicleType = vehicleType;
        ModelYear = modelYear;
        ArrivalDate = arrivalDate;
        AskingPriceMinorUnits = askingPriceMinorUnits;
        UpdatedAtUtc = updatedAtUtc;
    }

    public void Deactivate(DateTime updatedAtUtc)
    {
        if (IsActive)
        {
            IsActive = false;
            UpdatedAtUtc = updatedAtUtc;
        }
    }

    public ActionHistoryEntry RecordAction(
        string actionText,
        ActionStatus status,
        string? note,
        DateOnly? targetDate,
        string createdBy,
        string? idempotencyKey,
        DateTime recordedAtUtc,
        DateOnly dealershipLocalToday)
    {
        if (!InventoryAgeCalculator.IsAging(ArrivalDate, IsActive, dealershipLocalToday))
        {
            throw new InvalidOperationException("Actions can only be recorded for active stock older than 90 days.");
        }

        var entry = ActionHistoryEntry.Create(
            Id,
            actionText,
            status,
            note,
            targetDate,
            createdBy,
            idempotencyKey,
            recordedAtUtc);
        ActionHistory.Add(entry);
        return entry;
    }

    private static void Validate(
        string vin,
        string? stockNumber,
        VehicleType vehicleType,
        int modelYear,
        DateOnly? arrivalDate,
        long askingPriceMinorUnits,
        DateOnly dealershipLocalToday)
    {
        ArgumentNullException.ThrowIfNull(vin);
        var normalizedVin = vin.Trim();
        if (normalizedVin.Length != 17 ||
            normalizedVin.Any(character =>
                !char.IsAsciiLetterOrDigit(character) ||
                "IOQ".Contains(char.ToUpperInvariant(character))))
        {
            throw new ArgumentException("VIN must be exactly 17 letters or digits and cannot contain I, O, or Q.", nameof(vin));
        }

        if (stockNumber?.Trim().Length > 40)
        {
            throw new ArgumentException("Stock number must be at most 40 characters.", nameof(stockNumber));
        }

        if (!Enum.IsDefined(vehicleType))
        {
            throw new ArgumentOutOfRangeException(nameof(vehicleType));
        }

        if (modelYear is < 1886 || modelYear > dealershipLocalToday.Year + 1)
        {
            throw new ArgumentOutOfRangeException(nameof(modelYear));
        }

        if (arrivalDate > dealershipLocalToday)
        {
            throw new ArgumentOutOfRangeException(nameof(arrivalDate), "Arrival date cannot be in the future.");
        }

        if (askingPriceMinorUnits <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(askingPriceMinorUnits), "Asking price must be greater than zero.");
        }
    }

    private static string? NormalizeOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
