using MyGardenWorld.Rules.ResidentOrders;
using Xunit;

namespace MyGardenWorld.Rules.Tests;

public sealed class ResidentOrderBoardRulesTests
{
    [Theory]
    [InlineData(0, ResidentOrderBoardRules.ReasonTargetClosed)]
    [InlineData(-1, ResidentOrderBoardRules.ReasonTargetInvalid)]
    [InlineData(1001, ResidentOrderBoardRules.ReasonTargetInvalid)]
    public void daily_target_invalid_or_closed(int target, string reason)
    {
        var r = ResidentOrderBoardRules.EvaluateDailyTarget(true, 0, target);
        Assert.False(r.CanSubmitOrdinary); Assert.Equal(reason, r.Reason);
    }

    [Fact]
    public void daily_target_disabled_unknown_and_reached()
    {
        Assert.Equal(ResidentOrderBoardRules.ReasonDisabled, ResidentOrderBoardRules.EvaluateDailyTarget(false, 0, 200).Reason);
        Assert.Equal(ResidentOrderBoardRules.ReasonCountUnknown, ResidentOrderBoardRules.EvaluateDailyTarget(true, null, 200).Reason);
        Assert.Equal(ResidentOrderBoardRules.ReasonCountUnknown, ResidentOrderBoardRules.EvaluateDailyTarget(true, -1, 200).Reason);
        Assert.Equal(ResidentOrderBoardRules.ReasonTargetReached, ResidentOrderBoardRules.EvaluateDailyTarget(true, 200, 200).Reason);
        var ok = ResidentOrderBoardRules.EvaluateDailyTarget(true, 199, 200);
        Assert.True(ok.CanSubmitOrdinary); Assert.Equal(ResidentOrderBoardRules.ReasonOk, ok.Reason);
        Assert.Equal(200, ResidentOrderBoardRules.DefaultDailyTarget);
        Assert.Equal(1000, ResidentOrderBoardRules.MaxDailyTarget);
    }

    [Fact]
    public void stop_points_block_only_advancing_actions()
    {
        Assert.True(ResidentOrderBoardRules.IsStopPoint(49));
        Assert.True(ResidentOrderBoardRules.IsStopPoint(99));
        Assert.False(ResidentOrderBoardRules.IsStopPoint(50));
        Assert.Equal((false, ResidentOrderBoardRules.ReasonStopPoint), ResidentOrderBoardRules.EvaluateStopPoint(49, true));
        Assert.Equal((true, ResidentOrderBoardRules.ReasonBoardOk), ResidentOrderBoardRules.EvaluateStopPoint(49, false));
        Assert.Equal((true, ResidentOrderBoardRules.ReasonBoardOk), ResidentOrderBoardRules.EvaluateStopPoint(50, true));
        Assert.Equal((false, ResidentOrderBoardRules.ReasonCountUnknown), ResidentOrderBoardRules.EvaluateStopPoint(null, true));
    }
}