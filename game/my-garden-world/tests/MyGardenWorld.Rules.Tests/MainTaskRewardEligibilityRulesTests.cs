using MyGardenWorld.Rules.PalaceOrders;

namespace MyGardenWorld.Rules.Tests;

public sealed class MainTaskRewardEligibilityRulesTests
{
    private static MainTaskRewardEvidence Ready(long type = 1009) => new(501, type, 5, 5, MainTaskRewardFact.Yes, MainTaskRewardFact.Yes, MainTaskRewardFact.No, false);
    private static MainTaskRewardPolicy On(long type = 1009) => new(true, type);

    [Fact]
    public void Default_disabled_and_policy_requires_explicit_supported_resident_type_not_legacy_upgrade()
    {
        Assert.False(new MainTaskRewardPolicy().Enabled); Assert.Null(new MainTaskRewardPolicy().ExplicitVerifiedTypeId); Assert.True(MainTaskRewardEligibilityRules.IsSupportedResidentType(1009)); Assert.True(MainTaskRewardEligibilityRules.IsSupportedResidentType(3006)); Assert.False(MainTaskRewardEligibilityRules.IsSupportedResidentType(2)); Assert.Equal(1009, MainTaskRewardEligibilityRules.ResidentOrderType); Assert.Equal(3006, MainTaskRewardEligibilityRules.ResidentOrderVariantType); Assert.Equal(2, MainTaskRewardEligibilityRules.LegacyUpgradeType);
        Assert.Equal("main-task-policy-missing", MainTaskRewardEligibilityRules.Evaluate(null, Ready()).Reason); Assert.Equal("main-task-reward-disabled", MainTaskRewardEligibilityRules.Evaluate(new(), Ready()).Reason); Assert.Equal("main-task-reward-disabled", MainTaskRewardEligibilityRules.Evaluate(new(false, 3006), Ready()).Reason);
        foreach (var bad in new long?[] { null, 0, -1, 1, 2, 1008, 1009 + 1, 3005, 3007 }) Assert.Equal("main-task-policy-invalid", MainTaskRewardEligibilityRules.Evaluate(new(true, bad), Ready()).Reason);
        foreach (var bad in new long?[] { 0, -1, 1, 2, 3007 }) Assert.Equal("main-task-policy-invalid", MainTaskRewardEligibilityRules.Evaluate(new(false, bad), Ready()).Reason);
        Assert.Equal("main-task-evidence-missing", MainTaskRewardEligibilityRules.Evaluate(On(), null).Reason);
    }

    [Fact]
    public void Explicit_verified_type_both_1009_and_3006_candidates_at_exact_target_and_only_below_target_blocks()
    {
        var start = MainTaskRewardEligibilityRules.Evaluate(On(1009), Ready(1009)); Assert.True(start.Eligible); Assert.Equal("main-task-reward-further-checks-candidate", start.Reason);
        Assert.Equal("main-task-type-not-explicitly-verified", MainTaskRewardEligibilityRules.Evaluate(On(1009), Ready(3006)).Reason); Assert.Equal("main-task-type-not-explicitly-verified", MainTaskRewardEligibilityRules.Evaluate(On(3006), Ready(1009)).Reason);
        Assert.True(MainTaskRewardEligibilityRules.Evaluate(On(3006), Ready(3006)).Eligible); Assert.True(MainTaskRewardEligibilityRules.Evaluate(On(), Ready() with { CurrentProgress = 999 }).Eligible); Assert.Equal("main-task-not-reached", MainTaskRewardEligibilityRules.Evaluate(On(), Ready() with { CurrentProgress = 4 }).Reason); Assert.Equal("main-task-not-reached", MainTaskRewardEligibilityRules.Evaluate(On(), Ready() with { CurrentProgress = 0 }).Reason);
        Assert.Equal("main-task-not-reached", MainTaskRewardEligibilityRules.Evaluate(On(), Ready() with { CurrentProgress = long.MaxValue - 1, TargetValue = long.MaxValue }).Reason); Assert.True(MainTaskRewardEligibilityRules.Evaluate(On(), Ready() with { CurrentProgress = long.MaxValue, TargetValue = long.MaxValue }).Eligible);
    }

    [Fact]
    public void Unknown_or_claimed_or_pending_or_missing_facts_never_become_candidates()
    {
        var on = On(); Assert.Equal("main-task-id-invalid", MainTaskRewardEligibilityRules.Evaluate(on, Ready() with { TaskId = null }).Reason); Assert.Equal("main-task-id-invalid", MainTaskRewardEligibilityRules.Evaluate(on, Ready() with { TaskId = 0 }).Reason); Assert.Equal("main-task-id-invalid", MainTaskRewardEligibilityRules.Evaluate(on, Ready() with { TaskId = -1 }).Reason);
        foreach (var type in new long?[] { null, 0, -1, 2, 1, 3007 }) Assert.Equal("main-task-type-not-supported", MainTaskRewardEligibilityRules.Evaluate(on, Ready() with { TypeId = type }).Reason);
        foreach (var fact in new[] { MainTaskRewardFact.Unknown, MainTaskRewardFact.No, (MainTaskRewardFact)99 }) { Assert.Equal("main-task-config-not-explicit", MainTaskRewardEligibilityRules.Evaluate(on, Ready() with { ConfigKnown = fact }).Reason); Assert.Equal("main-task-ledger-not-explicit", MainTaskRewardEligibilityRules.Evaluate(on, Ready() with { LedgerKnown = fact }).Reason); }
        foreach (var claimed in new[] { MainTaskRewardFact.Unknown, MainTaskRewardFact.Yes, (MainTaskRewardFact)99 }) Assert.Equal("main-task-claimed-or-unknown", MainTaskRewardEligibilityRules.Evaluate(on, Ready() with { AlreadyClaimed = claimed }).Reason);
        Assert.Equal("main-task-pending-blocks", MainTaskRewardEligibilityRules.Evaluate(on, Ready() with { PendingBlocks = true }).Reason); Assert.Equal("main-task-target-invalid", MainTaskRewardEligibilityRules.Evaluate(on, Ready() with { TargetValue = null }).Reason); Assert.Equal("main-task-target-invalid", MainTaskRewardEligibilityRules.Evaluate(on, Ready() with { TargetValue = 0 }).Reason); Assert.Equal("main-task-target-invalid", MainTaskRewardEligibilityRules.Evaluate(on, Ready() with { TargetValue = -1 }).Reason);
        foreach (var progress in new long?[] { null, -1 }) Assert.Equal("main-task-progress-unknown-or-invalid", MainTaskRewardEligibilityRules.Evaluate(on, Ready() with { CurrentProgress = progress }).Reason);
        Assert.True(MainTaskRewardEligibilityRules.Evaluate(On(), Ready() with { TaskId = long.MaxValue, TargetValue = 1, CurrentProgress = 1, PendingBlocks = false }).Eligible);
    }
}
