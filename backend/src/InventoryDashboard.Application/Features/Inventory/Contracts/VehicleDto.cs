using InventoryDashboard.Application.Features.Actions.Contracts;

namespace InventoryDashboard.Application.Features.Inventory.Contracts;

public sealed record VehicleDto(
    Guid Id,
    string Vin,
    string? StockNumber,
    string Make,
    string Model,
    string VehicleType,
    int ModelYear,
    DateOnly? ArrivalDate,
    int? AgeInDays,
    long AskingPriceMinorUnits,
    string CurrencyCode,
    bool IsActive,
    bool IsAging,
    ActionHistoryEntryDto? CurrentAction);
