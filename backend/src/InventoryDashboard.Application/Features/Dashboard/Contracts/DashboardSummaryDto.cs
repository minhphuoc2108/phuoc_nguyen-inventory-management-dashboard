namespace InventoryDashboard.Application.Features.Dashboard.Contracts;

public sealed record DashboardSummaryDto(
    int TotalActive,
    int AgingCount,
    int AgingWithoutActionCount,
    int UnknownAgeCount,
    long AskingPriceTotalMinorUnits,
    string CurrencyCode,
    IReadOnlyList<VehicleAgeBucketDto> AgeDistribution,
    IReadOnlyDictionary<string, int> ActionStatusCounts);

public sealed record VehicleAgeBucketDto(
    string Key,
    string Label,
    int Count,
    long AskingPriceTotalMinorUnits);
