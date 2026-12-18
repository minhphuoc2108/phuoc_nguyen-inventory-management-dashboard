using InventoryDashboard.Application.Features.Actions;
using InventoryDashboard.Application.Features.Actions.Contracts;

namespace InventoryDashboard.ApplicationTests.Features.Actions;

public sealed class ActionWriteValidatorTests
{
    [Fact]
    public void Trims_valid_fields_and_accepts_all_supported_statuses()
    {
        foreach (var status in new[] { "Planned", "InProgress", "OnHold", "Completed" })
        {
            var errors = ActionWriteValidator.Validate(new ActionWriteRequest
            {
                ActionText = "  Contact customer  ",
                Status = status,
                Note = "  Follow up  "
            });

            Assert.Empty(errors);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Empty_action_text_is_invalid(string actionText)
    {
        var errors = ActionWriteValidator.Validate(new ActionWriteRequest
        {
            ActionText = actionText,
            Status = "Planned"
        });

        Assert.Contains("actionText", errors.Keys);
    }

    [Fact]
    public void Text_status_and_note_limits_are_enforced()
    {
        var errors = ActionWriteValidator.Validate(new ActionWriteRequest
        {
            ActionText = new string('x', 251),
            Status = "planned",
            Note = new string('n', 1001)
        });

        Assert.Contains("actionText", errors.Keys);
        Assert.Contains("status", errors.Keys);
        Assert.Contains("note", errors.Keys);
    }

    [Fact]
    public void Boundary_lengths_are_accepted()
    {
        var errors = ActionWriteValidator.Validate(new ActionWriteRequest
        {
            ActionText = new string('x', 250),
            Status = "Completed",
            Note = new string('n', 1000)
        });

        Assert.Empty(errors);
    }
}
