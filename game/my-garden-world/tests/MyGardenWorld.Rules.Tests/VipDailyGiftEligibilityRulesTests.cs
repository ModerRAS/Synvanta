using MyGardenWorld.Rules.VipTiming;

namespace MyGardenWorld.Rules.Tests;

public sealed class VipDailyGiftEligibilityRulesTests
{
    private static readonly DateOnly Today = new(2026, 12, 27);
    private static VipDailyGiftEvidence Ready() => new(Today, VipFactState.Yes, VipGiftClaimHistory.ClaimedOnDate, Today.AddDays(-1), false);

    [Fact]
    public void Default_disabled_and_authoritative_active_required_before_claim_history_checks()
    {
        Assert.False(new VipDailyGiftPolicy().Enabled);
        Assert.Equal("vip-gift-disabled", VipDailyGiftEligibilityRules.Evaluate(new VipDailyGiftPolicy(), Ready()).Reason);
        Assert.Equal("vip-gift-disabled", VipDailyGiftEligibilityRules.Evaluate(null, Ready()).Reason);
        var enabled = new VipDailyGiftPolicy(true);
        Assert.Equal("vip-gift-evidence-missing", VipDailyGiftEligibilityRules.Evaluate(enabled, null).Reason);
        Assert.Equal("vip-gift-not-active", VipDailyGiftEligibilityRules.Evaluate(enabled, Ready() with { AuthoritativeVipActive = VipFactState.No }).Reason);
        Assert.Equal("vip-gift-active-state-unknown", VipDailyGiftEligibilityRules.Evaluate(enabled, Ready() with { AuthoritativeVipActive = VipFactState.Unknown }).Reason);
        Assert.Equal("vip-gift-active-state-unknown", VipDailyGiftEligibilityRules.Evaluate(enabled, Ready() with { AuthoritativeVipActive = (VipFactState)99 }).Reason);
    }

    [Fact]
    public void Known_never_claimed_or_previous_local_day_allows_candidate_but_today_or_bad_history_does_not()
    {
        var enabled = new VipDailyGiftPolicy(true);
        var never = VipDailyGiftEligibilityRules.Evaluate(enabled, Ready() with { ClaimHistory = VipGiftClaimHistory.NeverClaimed, ReceivedLocalDate = null }); Assert.True(never.Eligible); Assert.Equal("vip-gift-further-checks-candidate", never.Reason);
        var previous = VipDailyGiftEligibilityRules.Evaluate(enabled, Ready()); Assert.True(previous.Eligible);
        Assert.Equal("vip-gift-active-state-unknown", VipDailyGiftEligibilityRules.Evaluate(enabled, Ready() with { AuthoritativeVipActive = VipFactState.Unknown }).Reason);
        Assert.Equal("vip-gift-already-claimed-today", VipDailyGiftEligibilityRules.Evaluate(enabled, Ready() with { ReceivedLocalDate = Today }).Reason);
        Assert.Equal("vip-gift-receive-date-unknown", VipDailyGiftEligibilityRules.Evaluate(enabled, Ready() with { ReceivedLocalDate = null }).Reason);
        Assert.Equal("vip-gift-receive-date-invalid", VipDailyGiftEligibilityRules.Evaluate(enabled, Ready() with { ReceivedLocalDate = Today.AddDays(1) }).Reason);
        Assert.Equal("vip-gift-claim-history-unknown", VipDailyGiftEligibilityRules.Evaluate(enabled, Ready() with { ClaimHistory = VipGiftClaimHistory.Unknown }).Reason);
        Assert.Equal("vip-gift-claim-history-invalid", VipDailyGiftEligibilityRules.Evaluate(enabled, Ready() with { ClaimHistory = VipGiftClaimHistory.NeverClaimed, ReceivedLocalDate = Today }).Reason);
        Assert.Equal("vip-gift-claim-history-invalid", VipDailyGiftEligibilityRules.Evaluate(enabled, Ready() with { ClaimHistory = (VipGiftClaimHistory)99 }).Reason);
    }

    [Fact]
    public void Pending_or_cooldown_blocks_even_when_active_and_unclaimed_and_eligibility_is_not_a_request()
    {
        var blocked = VipDailyGiftEligibilityRules.Evaluate(new VipDailyGiftPolicy(true), Ready() with { PendingOrCooldownBlocks = true });
        Assert.False(blocked.Eligible); Assert.Equal("vip-gift-pending-or-cooldown", blocked.Reason);
        var todayDistantFuture = new DateOnly(9999, 12, 31); var candidate = VipDailyGiftEligibilityRules.Evaluate(new VipDailyGiftPolicy(true), new(todayDistantFuture, VipFactState.Yes, VipGiftClaimHistory.ClaimedOnDate, new DateOnly(9999, 12, 30), false)); Assert.True(candidate.Eligible);
    }
}
