using System.ComponentModel.DataAnnotations;

namespace InventoryDashboard.Application.Features.Actions.Contracts;

public sealed class ActionWriteRequest
{
    [Required]
    [StringLength(250, MinimumLength = 1)]
    public string ActionText { get; init; } = string.Empty;

    [Required]
    [RegularExpression(@"^\s*(Planned|InProgress|OnHold|Completed)\s*$")]
    public string Status { get; init; } = string.Empty;

    [StringLength(1000)]
    public string? Note { get; init; }

    public DateOnly? TargetDate { get; init; }
}
