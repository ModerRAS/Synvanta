using MyGardenWorld.Rules.ResidentOrders;
using Xunit;

namespace MyGardenWorld.Rules.Tests;

public sealed class ResidentOrderRefillRulesTests
{
    private static readonly ResidentOrderRefillCandidate[] Mixed =
        [new(11, 900), new(12, 1_001), new(13, null), new(14, 1_000)];

    [Fact]
    public void disabled_and_invalid_input_block()
    {
        Assert.Equal(ResidentOrderRefillRules.ReasonDisabled, ResidentOrderRefillRules.Evaluate(false, Mixed, 1_000).GlobalReason);
        Assert.Equal(ResidentOrderRefillRules.ReasonInputInvalid, ResidentOrderRefillRules.Evaluate(true, null, 1_000).GlobalReason);
        Assert.Equal(ResidentOrderRefillRules.ReasonInputInvalid, ResidentOrderRefillRules.Evaluate(true, Mixed, -1).GlobalReason);
        Assert.Equal(ResidentOrderRefillRules.ReasonInputInvalid,
            ResidentOrderRefillRules.Evaluate(true, [new(11, 1), new(11, 2)], 1_000).GlobalReason);
        Assert.Equal(ResidentOrderRefillRules.ReasonInputInvalid,
            ResidentOrderRefillRules.Evaluate(true, [new(0, 1)], 1_000).GlobalReason);
    }

    [Fact]
    public void cd_time_boundary_and_unknown_block()
    {
        var r = ResidentOrderRefillRules.Evaluate(true, Mixed, 1_000);
        Assert.True(r.CanSelectAny);
        Assert.Equal(new long[] { 11, 14 }, r.EligibleBoxIds);
        Assert.Equal(ResidentOrderRefillRules.ReasonInRefill, r.BlockedReasons[12]);
        Assert.Equal(ResidentOrderRefillRules.ReasonCdUnknown, r.BlockedReasons[13]);
    }

    [Fact]
    public void all_in_refill_plans_nothing()
    {
        var r = ResidentOrderRefillRules.Evaluate(true, [new(21, 2_000)], 1_000);
        Assert.False(r.CanSelectAny);
        Assert.Empty(r.EligibleBoxIds);
        Assert.Equal(ResidentOrderRefillRules.ReasonInRefill, r.GlobalReason);
    }
}