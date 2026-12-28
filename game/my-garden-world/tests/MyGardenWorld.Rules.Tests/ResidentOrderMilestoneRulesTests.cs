using MyGardenWorld.Rules.ResidentOrders;
using Xunit;

namespace MyGardenWorld.Rules.Tests;

public sealed class ResidentOrderMilestoneRulesTests
{
    private static readonly ResidentMilestoneTier[] Tiers = [new(1, 15), new(2, 30), new(3, 45), new(4, 60)];
    private static readonly ResidentMilestoneTier[] EmptyTiers = [];
    private static readonly ResidentMilestoneTier[] BadTargetTiers = [new(5, 10)];
    private static readonly ResidentMilestoneTier[] ZeroThresholdTiers = [new(1, 0)];
    private static readonly ResidentMilestoneTier[] DuplicateTiers = [new(1, 10), new(1, 20)];
    private static readonly int[] FirstTarget = [1];
    private static readonly int[] FirstTwoTargets = [1, 2];
    private static readonly int[] LastTwoTargets = [3, 4];

    private static ResidentMilestoneEvaluation Eval(
        bool enabled = true, bool entered = true, ResidentBoardCounts? counts = null,
        IReadOnlyList<ResidentMilestoneTier>? tiers = null, IReadOnlyCollection<int>? recv = null,
        int attempts = 0, long now = 1_000_000, IReadOnlyDictionary<int, long>? cooldowns = null) =>
        ResidentOrderMilestoneRules.Evaluate(enabled, entered, counts ?? new(10, 2, 1),
            tiers ?? Tiers, recv ?? Array.Empty<int>(), attempts, now, cooldowns ?? new Dictionary<int, long>());

    [Fact]
    public void progress_uses_client_mapping()
    {
        Assert.Equal(11, ResidentOrderMilestoneRules.ProgressValue(new(10, 2, 1)));
        Assert.Equal(0, ResidentOrderMilestoneRules.ProgressValue(new(0, 1, 1)));
        Assert.Equal(10, ResidentOrderMilestoneRules.ProgressValue(new(5, 3, 4)));
        Assert.Null(ResidentOrderMilestoneRules.ProgressValue(new(null, 2, 1)));
        Assert.Null(ResidentOrderMilestoneRules.ProgressValue(null));
    }

    [Fact]
    public void disabled_or_panel_not_entered_block()
    {
        Assert.Equal(ResidentOrderMilestoneRules.ReasonDisabled, Eval(enabled: false).GlobalReason);
        Assert.Equal(ResidentOrderMilestoneRules.ReasonPanelNotEntered, Eval(entered: false).GlobalReason);
    }

    [Fact]
    public void unknown_counts_and_bad_config_block()
    {
        Assert.Equal(ResidentOrderMilestoneRules.ReasonCountsUnknown, Eval(counts: new(null, 1, 1)).GlobalReason);
        Assert.Equal(ResidentOrderMilestoneRules.ReasonConfigMissing, Eval(tiers: EmptyTiers).GlobalReason);
        Assert.Equal(ResidentOrderMilestoneRules.ReasonConfigInvalid, Eval(tiers: BadTargetTiers).GlobalReason);
        Assert.Equal(ResidentOrderMilestoneRules.ReasonConfigInvalid, Eval(tiers: ZeroThresholdTiers).GlobalReason);
        Assert.Equal(ResidentOrderMilestoneRules.ReasonConfigInvalid, Eval(tiers: DuplicateTiers).GlobalReason);
    }

    [Fact]
    public void cycle_limit_blocks_and_caps_claimable()
    {
        Assert.Equal(ResidentOrderMilestoneRules.ReasonCycleLimit, Eval(attempts: 4).GlobalReason);
        var capped = Eval(counts: new(70, 1, 1), attempts: 3);
        Assert.Equal(FirstTarget, capped.ClaimableTargets);
    }

    [Fact]
    public void claimable_only_when_progress_meets_config_threshold()
    {
        var r = Eval(counts: new(32, 1, 1));
        Assert.True(r.CanAttemptAny);
        Assert.Equal(FirstTwoTargets, r.ClaimableTargets);
        Assert.Equal(ResidentOrderMilestoneRules.ReasonBelowThreshold, r.BlockedReasons[3]);
    }

    [Fact]
    public void received_and_cooldown_tiers_block_individually()
    {
        var r = Eval(counts: new(70, 1, 1), recv: [1],
            cooldowns: new Dictionary<int, long> { [2] = 1_000_001, [3] = 1_000_000 });
        Assert.Equal(LastTwoTargets, r.ClaimableTargets);
        Assert.Equal(ResidentOrderMilestoneRules.ReasonAlreadyReceived, r.BlockedReasons[1]);
        Assert.Equal(ResidentOrderMilestoneRules.ReasonInCooldown, r.BlockedReasons[2]);
    }
}