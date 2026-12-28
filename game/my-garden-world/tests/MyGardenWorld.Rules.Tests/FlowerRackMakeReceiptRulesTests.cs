using MyGardenWorld.Rules.FlowerRack;
using Xunit;

namespace MyGardenWorld.Rules.Tests;

public sealed class FlowerRackMakeReceiptRulesTests
{
    private static readonly FlowerRackMaterialCost[] Recipe = [new(1, 2), new(2, 1)];

    [Fact]
    public void exact_material_drop_and_art_increase_confirms()
    {
        var r = FlowerRackMakeReceiptRules.Evaluate(Recipe,
            new Dictionary<long, long> { [1] = 5, [2] = 3 }, new Dictionary<long, long> { [1] = 3, [2] = 2 },
            301722, 0, 1);
        Assert.Equal(FlowerRackMakeReceiptVerdict.Confirmed, r.Verdict);
        Assert.Equal(FlowerRackMakeReceiptRules.ReasonConfirmed, r.Reason);
    }

    [Fact]
    public void art_increase_alone_without_material_drop_is_indeterminate()
    {
        var r = FlowerRackMakeReceiptRules.Evaluate(Recipe,
            new Dictionary<long, long> { [1] = 5, [2] = 3 }, new Dictionary<long, long> { [1] = 5, [2] = 3 },
            301722, 0, 1);
        Assert.Equal(FlowerRackMakeReceiptVerdict.Indeterminate, r.Verdict);
    }

    [Fact]
    public void partial_material_drop_is_indeterminate()
    {
        var r = FlowerRackMakeReceiptRules.Evaluate(Recipe,
            new Dictionary<long, long> { [1] = 5, [2] = 3 }, new Dictionary<long, long> { [1] = 4, [2] = 2 },
            301722, 0, 1);
        Assert.Equal(FlowerRackMakeReceiptVerdict.Indeterminate, r.Verdict);
    }

    [Fact]
    public void art_not_increased_is_indeterminate()
    {
        var r = FlowerRackMakeReceiptRules.Evaluate(Recipe,
            new Dictionary<long, long> { [1] = 5, [2] = 3 }, new Dictionary<long, long> { [1] = 3, [2] = 2 },
            301722, 1, 1);
        Assert.Equal(FlowerRackMakeReceiptVerdict.Indeterminate, r.Verdict);
    }

    [Fact]
    public void unknown_art_counts_are_indeterminate()
    {
        var r = FlowerRackMakeReceiptRules.Evaluate(Recipe,
            new Dictionary<long, long> { [1] = 5, [2] = 3 }, new Dictionary<long, long> { [1] = 3, [2] = 2 },
            301722, null, 1);
        Assert.Equal(FlowerRackMakeReceiptVerdict.Indeterminate, r.Verdict);
    }

    [Fact]
    public void empty_recipe_is_indeterminate()
    {
        var r = FlowerRackMakeReceiptRules.Evaluate([], new Dictionary<long, long>(), new Dictionary<long, long>(), 301722, 0, 1);
        Assert.Equal(FlowerRackMakeReceiptVerdict.Indeterminate, r.Verdict);
    }

    [Fact]
    public void explicit_business_failure_is_failed()
    {
        var r = FlowerRackMakeReceiptRules.Failed("flower-rack-make-rejected");
        Assert.Equal(FlowerRackMakeReceiptVerdict.Failed, r.Verdict);
        Assert.Equal("flower-rack-make-rejected", r.Reason);
    }
}