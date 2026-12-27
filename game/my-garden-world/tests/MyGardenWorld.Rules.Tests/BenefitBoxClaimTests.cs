using System.Text.Json.Nodes;
using MyGardenWorld.Rules.BenefitBox;

namespace MyGardenWorld.Rules.Tests;

public sealed class BenefitBoxClaimTests
{
    private const long ResetMs = 1_700_000_000_000L;
    private static readonly long NowMs = ResetMs + 150_000L;

    private static BenefitBoxConfig Config() => BenefitBoxConfigReader.Create([
        new JsonObject { ["id"] = -1, ["$boxMax"] = 4, ["$boxCd"] = 60, ["$rwdType"] = new JsonArray(1, 2) },
    ]);

    private static JsonObject Sync(long drawCnt, long? resetMs = ResetMs) => new()
    {
        ["benefitBoxTot"] = new JsonObject
        {
            ["benefitBox"] = new JsonObject { ["drawCnt"] = drawCnt, ["resetCntTime"] = resetMs },
        },
    };

    [Fact]
    public void Default_disabled_never_proposes_draws_even_when_boxes_are_known_available()
    {
        var plan = BenefitBoxClaimPlanner.Plan(Sync(1), Config(), NowMs, null);
        Assert.Equal(BenefitBoxClaimPlanner.PhaseBlocked, plan.Phase);
        Assert.Equal(BenefitBoxClaimPlanner.ReasonDisabled, plan.Reason);
        Assert.Null(plan.Status);
        Assert.Empty(plan.ProposedDraws);
        Assert.True(plan.PreflightOnly);
        Assert.False(plan.WritesSupported);
        Assert.False(plan.DurableIntentSupported);

        Assert.Equal(8, new BenefitBoxClaimPolicy(false).EffectiveMaxActionsPerCycle);
        Assert.Equal(8, new BenefitBoxClaimPolicy(true, 0).EffectiveMaxActionsPerCycle);
        Assert.Equal(8, new BenefitBoxClaimPolicy(true, 99).EffectiveMaxActionsPerCycle);
        Assert.Equal(2, new BenefitBoxClaimPolicy(true, 2).EffectiveMaxActionsPerCycle);
    }

    [Fact]
    public void Enabled_preflight_proposes_empty_draws_bounded_by_available_and_policy_max_eight()
    {
        var two = BenefitBoxClaimPlanner.Plan(Sync(1), Config(), NowMs, new BenefitBoxClaimPolicy(true, 2));
        Assert.Equal(BenefitBoxClaimPlanner.PhaseReady, two.Phase);
        Assert.Null(two.Reason);
        Assert.Equal(2, two.ProposedDraws.Count);
        Assert.All(two.ProposedDraws, static draw => Assert.Equal("gs.benefitBox.draw", draw.Interface));
        Assert.Equal(3, two.Status!.AvailableCount);
        Assert.False(two.WritesSupported);
        Assert.False(two.DurableIntentSupported);

        var availableBounded = BenefitBoxClaimPlanner.Plan(Sync(1), Config(), NowMs, new BenefitBoxClaimPolicy(true, 99));
        Assert.Equal(8, availableBounded.EffectiveMaxActionsPerCycle);
        Assert.Equal(3, availableBounded.ProposedDraws.Count);

        var full = BenefitBoxClaimPlanner.Plan(Sync(10), Config(), NowMs, new BenefitBoxClaimPolicy(true, 8));
        Assert.Equal(4, full.Status!.AvailableCount);
        Assert.True(full.Status.CappedAtMax);
        Assert.Equal(4, full.ProposedDraws.Count);
    }

    [Fact]
    public void Unknown_status_active_cooldown_and_no_available_boxes_yield_zero_proposals()
    {
        var policy = new BenefitBoxClaimPolicy(true);
        var unknown = BenefitBoxClaimPlanner.Plan(new JsonObject(), Config(), NowMs, policy);
        Assert.Equal(BenefitBoxClaimPlanner.PhaseBlocked, unknown.Phase);
        Assert.Equal(BenefitBoxStatusReader.ReasonLedgerMissing, unknown.Reason);
        Assert.Empty(unknown.ProposedDraws);

        var cooling = BenefitBoxClaimPlanner.Plan(Sync(1), Config(), NowMs, policy, NowMs + 1);
        Assert.Equal(BenefitBoxClaimPlanner.PhaseBlocked, cooling.Phase);
        Assert.Equal(BenefitBoxClaimPlanner.ReasonSubmittingCooldown, cooling.Reason);
        Assert.Empty(cooling.ProposedDraws);

        var elapsed = BenefitBoxClaimPlanner.Plan(Sync(1), Config(), NowMs, policy, NowMs);
        Assert.Equal(BenefitBoxClaimPlanner.PhaseReady, elapsed.Phase);

        var idle = BenefitBoxClaimPlanner.Plan(Sync(0, NowMs), Config(), NowMs, policy);
        Assert.Equal(BenefitBoxClaimPlanner.PhaseIdle, idle.Phase);
        Assert.Null(idle.Reason);
        Assert.Empty(idle.ProposedDraws);
        Assert.Equal(0, idle.Status!.AvailableCount);
        Assert.Equal(NowMs + 60_000L, idle.Status.NextBoxAtUnixMs);
    }
}
