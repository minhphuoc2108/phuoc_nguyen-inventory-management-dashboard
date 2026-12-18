using InventoryDashboard.Domain.Inventory;

namespace InventoryDashboard.Domain.Actions;

public sealed class ActionHistoryEntry
{
    public long Id { get; set; }
    public Guid VehicleId { get; set; }
    public Vehicle? Vehicle { get; set; }
    public required string ActionText { get; set; }
    public ActionStatus Status { get; set; }
    public string? Note { get; set; }
    public DateOnly? TargetDate { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public DateTime RecordedAtUtc { get; set; }
    public string? IdempotencyKey { get; set; }

    public static ActionHistoryEntry Create(
        Guid vehicleId,
        string actionText,
        ActionStatus status,
        string? note,
        DateOnly? targetDate,
        string createdBy,
        string? idempotencyKey,
        DateTime recordedAtUtc)
    {
        var normalizedAction = actionText.Trim();
        var normalizedCreator = createdBy.Trim();
        var normalizedNote = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        var normalizedKey = string.IsNullOrWhiteSpace(idempotencyKey) ? null : idempotencyKey.Trim();
        if (normalizedAction.Length is < 1 or > 250)
        {
            throw new ArgumentOutOfRangeException(nameof(actionText));
        }

        if (!Enum.IsDefined(status))
        {
            throw new ArgumentOutOfRangeException(nameof(status));
        }

        if (normalizedCreator.Length is < 1 or > 120)
        {
            throw new ArgumentOutOfRangeException(nameof(createdBy));
        }

        if (normalizedNote?.Length > 1000)
        {
            throw new ArgumentOutOfRangeException(nameof(note));
        }

        if (normalizedKey?.Length > 128)
        {
            throw new ArgumentOutOfRangeException(nameof(idempotencyKey));
        }

        return new ActionHistoryEntry
        {
            VehicleId = vehicleId,
            ActionText = normalizedAction,
            Status = status,
            Note = normalizedNote,
            TargetDate = targetDate,
            CreatedBy = normalizedCreator,
            IdempotencyKey = normalizedKey,
            RecordedAtUtc = recordedAtUtc
        };
    }
}
