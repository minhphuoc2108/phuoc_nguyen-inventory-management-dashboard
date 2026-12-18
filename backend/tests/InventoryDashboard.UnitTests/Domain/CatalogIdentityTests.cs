using InventoryDashboard.Domain.Inventory;

namespace InventoryDashboard.UnitTests.Domain;

public sealed class CatalogIdentityTests
{
    [Fact]
    public void Make_and_model_identity_is_trimmed_and_case_insensitive()
    {
        var make = Make.Create("  Honda ");
        var model = Model.Create(make, " Accord ");

        Assert.Equal("Honda", make.Name);
        Assert.Equal("HONDA", make.NormalizedName);
        Assert.Equal("Accord", model.Name);
        Assert.Equal("ACCORD", model.NormalizedName);
    }

    [Fact]
    public void Model_identity_is_scoped_to_make()
    {
        var honda = Model.Create(Make.Create("Honda"), "Accord");
        var ford = Model.Create(Make.Create("Ford"), "Accord");

        Assert.Equal(honda.NormalizedName, ford.NormalizedName);
        Assert.NotEqual(honda.MakeId, ford.MakeId);
    }
}
