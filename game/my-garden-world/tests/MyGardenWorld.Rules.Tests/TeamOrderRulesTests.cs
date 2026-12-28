using MyGardenWorld.Rules.TeamOrders;
using Xunit;

namespace MyGardenWorld.Rules.Tests;

public sealed class TeamOrderRulesTests
{
    [Fact]
    public void guard_protection_on_blocks_even_with_history_and_space()
    {
        var r = TeamOrderTriggerGuardRules.Evaluate(true, 10000, 50, 80, 100, false, 2.0);
        Assert.True(r.Blocked); Assert.Equal(TeamOrderTriggerGuardRules.ReasonProtectionEnabled, r.Reason);
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(-5L)]
    public void guard_non_positive_history_blocks(long? history)
    {
        var r = TeamOrderTriggerGuardRules.Evaluate(false, 10000, 50, 80, history, false, 2.0);
        Assert.True(r.Blocked); Assert.Equal(TeamOrderTriggerGuardRules.ReasonHistoryInvalid, r.Reason);
    }

    [Fact]
    public void guard_missing_history_blocks()
    {
        var r = TeamOrderTriggerGuardRules.Evaluate(false, 10000, 50, 80, null, false, 2.0);
        Assert.True(r.Blocked); Assert.Equal(TeamOrderTriggerGuardRules.ReasonHistoryInvalid, r.Reason);
    }

    [Fact]
    public void guard_corrupt_history_blocks()
    {
        var r = TeamOrderTriggerGuardRules.Evaluate(false, 10000, 50, 80, 100, true, 2.0);
        Assert.True(r.Blocked); Assert.Equal(TeamOrderTriggerGuardRules.ReasonHistoryInvalid, r.Reason);
    }

    [Fact]
    public void guard_space_equality_blocks_and_one_more_passes()
    {
        // history 100 x 2 = 200 guard; required = 50 + 80 + 200 = 330
        var at330 = TeamOrderTriggerGuardRules.Evaluate(false, 330, 50, 80, 100, false, 2.0);
        Assert.True(at330.Blocked); Assert.Equal(330m, at330.RequiredSpace); Assert.Equal(200m, at330.GuardExperience);
        var at331 = TeamOrderTriggerGuardRules.Evaluate(false, 331, 50, 80, 100, false, 2.0);
        Assert.False(at331.Blocked);
    }

    [Theory]
    [InlineData(0.0, "0")]
    [InlineData(0.5, "0.5")]
    [InlineData(2.0, "2")]
    [InlineData(10.0, "10")]
    [InlineData(-1.0, "2")]
    [InlineData(10.01, "2")]
    [InlineData(1e30, "2")]
    [InlineData(double.MaxValue, "2")]
    [InlineData(double.MinValue, "2")]
    [InlineData(2.005, "2")]
    public void multiplier_normalization(double input, string expected)
    {
        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), TeamOrderTriggerGuardRules.NormalizeMultiplier(input));
    }

    [Fact]
    public void multiplier_nan_and_infinity_fall_back()
    {
        Assert.Equal(2m, TeamOrderTriggerGuardRules.NormalizeMultiplier(double.NaN));
        Assert.Equal(2m, TeamOrderTriggerGuardRules.NormalizeMultiplier(double.PositiveInfinity));
        Assert.Equal(2m, TeamOrderTriggerGuardRules.NormalizeMultiplier(double.NegativeInfinity));
        Assert.Equal(2m, TeamOrderTriggerGuardRules.NormalizeMultiplier(null));
    }

    [Fact]
    public void cold_start_requires_all_conditions()
    {
        Assert.True(TeamOrderColdStartRules.IsAuthorizedColdStart(false, false, false, true, "r-1", true, 49, 50));
        Assert.True(TeamOrderColdStartRules.IsAuthorizedColdStart(false, false, false, true, "r-1", true, 99, 100));
        Assert.False(TeamOrderColdStartRules.IsAuthorizedColdStart(true, false, false, true, "r-1", true, 49, 50));
        Assert.False(TeamOrderColdStartRules.IsAuthorizedColdStart(false, true, false, true, "r-1", true, 49, 50));
        Assert.False(TeamOrderColdStartRules.IsAuthorizedColdStart(false, false, true, true, "r-1", true, 49, 50));
        Assert.False(TeamOrderColdStartRules.IsAuthorizedColdStart(false, false, false, false, "r-1", true, 49, 50));
        Assert.False(TeamOrderColdStartRules.IsAuthorizedColdStart(false, false, false, true, " ", true, 49, 50));
        Assert.False(TeamOrderColdStartRules.IsAuthorizedColdStart(false, false, false, true, "r-1", false, 49, 50));
        Assert.False(TeamOrderColdStartRules.IsAuthorizedColdStart(false, false, false, true, "r-1", true, 48, 49));
        Assert.False(TeamOrderColdStartRules.IsAuthorizedColdStart(false, false, false, true, "r-1", true, 49, 51));
    }

    [Fact]
    public void renew_protection_and_each_block_reason()
    {
        Assert.Equal(TeamOrderPaidRenewRules.ReasonProtectionEnabled, TeamOrderPaidRenewRules.EvaluateEligibility(true, false, false, false, 1, 10, 100).Reason);
        Assert.Equal(TeamOrderPaidRenewRules.ReasonGuardBlocked, TeamOrderPaidRenewRules.EvaluateEligibility(false, true, false, false, 1, 10, 100).Reason);
        Assert.Equal(TeamOrderPaidRenewRules.ReasonAlreadyAttempted, TeamOrderPaidRenewRules.EvaluateEligibility(false, false, true, false, 1, 10, 100).Reason);
        Assert.Equal(TeamOrderPaidRenewRules.ReasonExternalStop, TeamOrderPaidRenewRules.EvaluateEligibility(false, false, false, true, 1, 10, 100).Reason);
        Assert.Equal(TeamOrderPaidRenewRules.ReasonNoRemaining, TeamOrderPaidRenewRules.EvaluateEligibility(false, false, false, false, 0, 10, 100).Reason);
        Assert.Equal(TeamOrderPaidRenewRules.ReasonInvalidCost, TeamOrderPaidRenewRules.EvaluateEligibility(false, false, false, false, 1, 0, 100).Reason);
        Assert.Equal(TeamOrderPaidRenewRules.ReasonInsufficientBalance, TeamOrderPaidRenewRules.EvaluateEligibility(false, false, false, false, 1, 10, 9).Reason);
        Assert.True(TeamOrderPaidRenewRules.EvaluateEligibility(false, false, false, false, 1, 10, 10).CanAttempt);
    }

    [Fact]
    public void renew_confirmation_needs_status_and_one_evidence()
    {
        Assert.Equal(TeamOrderRenewConfirmation.Confirmed, TeamOrderPaidRenewRules.EvaluateConfirmation(false, 2, 3, 2, 100, 100, 10));
        Assert.Equal(TeamOrderRenewConfirmation.Confirmed, TeamOrderPaidRenewRules.EvaluateConfirmation(false, 3, 3, 3, 100, 90, 10));
        Assert.Equal(TeamOrderRenewConfirmation.Indeterminate, TeamOrderPaidRenewRules.EvaluateConfirmation(false, 1, 3, 2, 100, 100, 10));
        Assert.Equal(TeamOrderRenewConfirmation.Indeterminate, TeamOrderPaidRenewRules.EvaluateConfirmation(false, 2, 3, 3, 100, 95, 10));
        Assert.Equal(TeamOrderRenewConfirmation.Failed, TeamOrderPaidRenewRules.EvaluateConfirmation(true, 2, 3, 2, 100, 100, 10));
        Assert.Equal("locked-unconfirmed", TeamOrderPaidRenewRules.AttemptState(true, false, true));
        Assert.Equal("confirmed-reset", TeamOrderPaidRenewRules.AttemptState(true, true, false));
    }

    [Fact]
    public void renew_confirmation_rejects_negative_or_wrapping_evidence()
    {
        // Remaining count falling below zero is not a valid decrease.
        Assert.Equal(TeamOrderRenewConfirmation.Indeterminate, TeamOrderPaidRenewRules.EvaluateConfirmation(false, 2, 0, -1, null, null, 10));
        Assert.Equal(TeamOrderRenewConfirmation.Indeterminate, TeamOrderPaidRenewRules.EvaluateConfirmation(false, 2, -1, -2, 100, 100, 10));
        // A negative observation invalidates even otherwise-valid evidence.
        Assert.Equal(TeamOrderRenewConfirmation.Indeterminate, TeamOrderPaidRenewRules.EvaluateConfirmation(false, 2, 0, -1, 100, 90, 10));
        Assert.Equal(TeamOrderRenewConfirmation.Indeterminate, TeamOrderPaidRenewRules.EvaluateConfirmation(false, 2, 3, 2, 100, -5, 10));
        // Spending from an empty balance would go negative.
        Assert.Equal(TeamOrderRenewConfirmation.Indeterminate, TeamOrderPaidRenewRules.EvaluateConfirmation(false, 2, 3, 3, 0, -10, 10));
        // Unchecked subtraction would wrap MinValue -> MaxValue into an apparent cost of 1.
        Assert.Equal(TeamOrderRenewConfirmation.Indeterminate, TeamOrderPaidRenewRules.EvaluateConfirmation(false, 2, 3, 3, long.MinValue, long.MaxValue, 1));
        Assert.Equal(TeamOrderRenewConfirmation.Indeterminate, TeamOrderPaidRenewRules.EvaluateConfirmation(false, 2, 3, 3, -10, -20, 10));
    }

    [Fact]
    public void renew_confirmation_exact_deduction_boundaries()
    {
        // Normal deduction, including spending the balance down to zero.
        Assert.Equal(TeamOrderRenewConfirmation.Confirmed, TeamOrderPaidRenewRules.EvaluateConfirmation(false, 2, 1, 0, 10, 0, 10));
        Assert.Equal(TeamOrderRenewConfirmation.Confirmed, TeamOrderPaidRenewRules.EvaluateConfirmation(false, 3, 2, 2, 10, 0, 10));
        // Missing evidence on one channel does not block the other channel.
        Assert.Equal(TeamOrderRenewConfirmation.Confirmed, TeamOrderPaidRenewRules.EvaluateConfirmation(false, 2, null, null, 100, 90, 10));
        Assert.Equal(TeamOrderRenewConfirmation.Confirmed, TeamOrderPaidRenewRules.EvaluateConfirmation(false, 2, 3, 2, null, null, 10));
        // Zero or negative cost can never confirm, even with a count decrease.
        Assert.Equal(TeamOrderRenewConfirmation.Indeterminate, TeamOrderPaidRenewRules.EvaluateConfirmation(false, 2, 3, 2, 100, 100, 0));
        Assert.Equal(TeamOrderRenewConfirmation.Indeterminate, TeamOrderPaidRenewRules.EvaluateConfirmation(false, 2, 3, 3, 100, 100, 0));
        Assert.Equal(TeamOrderRenewConfirmation.Indeterminate, TeamOrderPaidRenewRules.EvaluateConfirmation(false, 2, 3, 2, 100, 100, -1));
    }

    [Fact]
    public void submit_gate_refresh_only_and_stock()
    {
        Assert.Equal(TeamOrderSubmitGateRules.ReasonRefreshOnly, TeamOrderSubmitGateRules.EvaluateSubmit(true, "曼珠沙华", 10, 3).Reason);
        Assert.Equal(TeamOrderSubmitGateRules.ReasonRefreshOnly, TeamOrderSubmitGateRules.EvaluateSubmit(true, "伯利恒之星", 10, 3).Reason);
        Assert.Equal(TeamOrderSubmitGateRules.ReasonInsufficientStock, TeamOrderSubmitGateRules.EvaluateSubmit(true, "普通花", 2, 3).Reason);
        Assert.Equal(TeamOrderSubmitGateRules.ReasonStockUnknown, TeamOrderSubmitGateRules.EvaluateSubmit(true, "普通花", null, 3).Reason);
        Assert.True(TeamOrderSubmitGateRules.EvaluateSubmit(true, "普通花", 3, 3).CanSubmit);
    }

    [Fact]
    public void run_limits_stop_at_caps()
    {
        Assert.Equal(TeamOrderSubmitGateRules.ReasonRequestLimit, TeamOrderSubmitGateRules.EvaluateRunLimit(400, 0).Reason);
        Assert.Equal(TeamOrderSubmitGateRules.ReasonUnknownLimit, TeamOrderSubmitGateRules.EvaluateRunLimit(10, 8).Reason);
        Assert.True(TeamOrderSubmitGateRules.EvaluateRunLimit(399, 7).CanContinue);
    }
}
