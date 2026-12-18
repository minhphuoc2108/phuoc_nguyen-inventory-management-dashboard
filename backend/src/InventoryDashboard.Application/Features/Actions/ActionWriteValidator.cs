using InventoryDashboard.Application.Features.Actions.Contracts;
using InventoryDashboard.Domain.Actions;

namespace InventoryDashboard.Application.Features.Actions;

public static class ActionWriteValidator
{
    public static Dictionary<string, string[]> Validate(ActionWriteRequest request)
    {
        var errors = new Dictionary<string, string[]>();
        var text = request.ActionText?.Trim() ?? string.Empty;
        if (text.Length is < 1 or > 250)
        {
            errors["actionText"] = ["Action text is required and must be at most 250 characters."];
        }

        var status = request.Status?.Trim() ?? string.Empty;
        if (!Enum.TryParse<ActionStatus>(status, ignoreCase: false, out var parsed) ||
            !Enum.IsDefined(parsed))
        {
            errors["status"] = ["Status must be Planned, InProgress, OnHold, or Completed."];
        }

        if (request.Note?.Trim().Length > 1000)
        {
            errors["note"] = ["Note must be at most 1,000 characters."];
        }

        return errors;
    }

    public static ActionStatus ParseStatus(string status) => Enum.Parse<ActionStatus>(status.Trim(), ignoreCase: false);
}
