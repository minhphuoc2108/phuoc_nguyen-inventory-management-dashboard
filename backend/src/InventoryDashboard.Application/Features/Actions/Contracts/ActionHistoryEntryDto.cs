namespace InventoryDashboard.Application.Features.Actions.Contracts;

public sealed record ActionHistoryEntryDto(
    long Id,
    string ActionText,
    string Status,
    string? Note,
    DateOnly? TargetDate,
    string CreatedBy,
    DateTime RecordedAtUtc);
