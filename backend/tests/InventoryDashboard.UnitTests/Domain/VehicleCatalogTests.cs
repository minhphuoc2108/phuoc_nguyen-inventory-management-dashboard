using InventoryDashboard.Domain.Inventory;

namespace InventoryDashboard.UnitTests.Domain;

public sealed class VehicleCatalogTests
{
    [Fact]
    public void Make_trims_and_normalizes_case_without_normalizing_punctuation()
    {
        var make = Make.Create("  aCme-Motors!  ");

        Assert.Equal("aCme-Motors!", make.Name);
        Assert.Equal("ACME-MOTORS!", make.NormalizedName);
        Assert.NotEqual(Make.Create("Acme Motors!").NormalizedName, make.NormalizedName);
    }

    [Fact]
    public void Make_enforces_trimmed_length_limit()
    {
        Assert.Equal(new string('M', 80), Make.Create($" {new string('M', 80)} ").Name);
        Assert.Throws<ArgumentOutOfRangeException>(() => Make.Create(new string('M', 81)));
        Assert.Throws<ArgumentOutOfRangeException>(() => Make.Create("   "));
    }

    [Fact]
    public void Model_normalizes_case_and_same_name_models_are_distinct_by_make()
    {
        var firstMake = Make.Create("Acme");
        var otherMake = Make.Create("Other");
        var first = Model.Create(firstMake, "  Roadster GT  ");
        var second = Model.Create(otherMake, "ROADSTER GT");

        Assert.Equal("Roadster GT", first.Name);
        Assert.Equal("ROADSTER GT", first.NormalizedName);
        Assert.Equal(first.NormalizedName, second.NormalizedName);
        Assert.NotEqual(first.MakeId, second.MakeId);
        Assert.NotEqual("ROADSTER-GT", first.NormalizedName);
    }

    [Fact]
    public void Model_enforces_trimmed_length_limit()
    {
        var make = Make.Create("Acme");
        Assert.Equal(new string('M', 100), Model.Create(make, $" {new string('M', 100)} ").Name);
        Assert.Throws<ArgumentOutOfRangeException>(() => Model.Create(make, new string('M', 101)));
        Assert.Throws<ArgumentOutOfRangeException>(() => Model.Create(make, " "));
    }
}
