using System.Collections.Immutable;
using MyGardenWorld.Rules.SpecialOrders;

namespace MyGardenWorld.Rules.Tests;

public sealed class SpecialOrderVideoFailureCooldownRulesTests
{
    private static readonly SpecialOrderVideoCooldownKey Satin19 = SpecialOrderVideoFailureCooldownRules.TryCreateKey(19, SpecialOrderKind.Satin, null)!;
    private static readonly SpecialOrderVideoCooldownKey Decorate19 = SpecialOrderVideoFailureCooldownRules.TryCreateKey(19, SpecialOrderKind.Decorate, null)!;
    private static ImmutableDictionary<SpecialOrderVideoCooldownKey, long> Failed(long at = 1000) => SpecialOrderVideoFailureCooldownRules.RecordExplicitFailure(ImmutableDictionary<SpecialOrderVideoCooldownKey, long>.Empty, Satin19, at).Failures!;

    [Fact]
    public void Key_matches_legacy_share_box_else_kind_and_rejects_invalid_inputs()
    {
        Assert.True(SpecialOrderVideoFailureCooldownRules.IsValid(Satin19)); Assert.Equal(19, Satin19.ShareId); Assert.Equal(SpecialOrderVideoCooldownScope.Kind, Satin19.Scope); Assert.Equal(7, Satin19.ScopeId); Assert.Equal(8, Decorate19.ScopeId);
        var boxSatin = SpecialOrderVideoFailureCooldownRules.TryCreateKey(19, SpecialOrderKind.Satin, 101); var boxDecorate = SpecialOrderVideoFailureCooldownRules.TryCreateKey(19, SpecialOrderKind.Decorate, 101); Assert.NotNull(boxSatin); Assert.Equal(boxSatin, boxDecorate); Assert.Equal(SpecialOrderVideoCooldownScope.Box, boxSatin!.Scope); Assert.Equal(101, boxSatin.ScopeId); Assert.NotEqual(boxSatin, Satin19); Assert.NotEqual(Decorate19, Satin19);
        foreach (var share in new long[] { 0, -1 }) { Assert.Null(SpecialOrderVideoFailureCooldownRules.TryCreateKey(share, SpecialOrderKind.Satin, null)); Assert.Null(SpecialOrderVideoFailureCooldownRules.TryCreateKey(share, SpecialOrderKind.Satin, 101)); }
        foreach (var kind in new[] { (SpecialOrderKind)9, (SpecialOrderKind)0 }) { Assert.Null(SpecialOrderVideoFailureCooldownRules.TryCreateKey(19, kind, null)); Assert.Null(SpecialOrderVideoFailureCooldownRules.TryCreateKey(19, kind, 101)); }
        Assert.Null(SpecialOrderVideoFailureCooldownRules.TryCreateKey(19, SpecialOrderKind.Satin, 0)); Assert.Null(SpecialOrderVideoFailureCooldownRules.TryCreateKey(19, SpecialOrderKind.Satin, -1));
        Assert.False(SpecialOrderVideoFailureCooldownRules.IsValid(null)); Assert.False(SpecialOrderVideoFailureCooldownRules.IsValid(new(19, SpecialOrderVideoCooldownScope.Kind, 9))); Assert.False(SpecialOrderVideoFailureCooldownRules.IsValid(new(19, SpecialOrderVideoCooldownScope.Box, 0))); Assert.False(SpecialOrderVideoFailureCooldownRules.IsValid(new(0, SpecialOrderVideoCooldownScope.Box, 101)));
    }

    [Fact]
    public void Explicit_failure_blocks_only_matching_key_for_exactly_five_minutes_and_remains_immutable()
    {
        var empty = ImmutableDictionary<SpecialOrderVideoCooldownKey, long>.Empty; var update = SpecialOrderVideoFailureCooldownRules.RecordExplicitFailure(empty, Satin19, 1000); Assert.True(update.Applied); Assert.Equal("video-cooldown-failure-recorded", update.Reason); Assert.Empty(empty); Assert.Equal(301000, update.Failures![Satin19]);
        foreach (var now in new long[] { 1000, 300999, 301000 - 1 }) { var d = SpecialOrderVideoFailureCooldownRules.Evaluate(update.Failures, Satin19, now); Assert.True(d.CoolingDown); Assert.Equal(301000, d.UntilMs); Assert.Equal("video-cooldown-active", d.Reason); }
        var atUntil = SpecialOrderVideoFailureCooldownRules.Evaluate(update.Failures, Satin19, 301000); Assert.False(atUntil.CoolingDown); Assert.Equal(301000, atUntil.UntilMs); Assert.Equal("video-cooldown-expired", atUntil.Reason); Assert.False(SpecialOrderVideoFailureCooldownRules.Evaluate(update.Failures, Satin19, 301001).CoolingDown);
        Assert.False(SpecialOrderVideoFailureCooldownRules.Evaluate(update.Failures, Decorate19, 1000).CoolingDown); Assert.False(SpecialOrderVideoFailureCooldownRules.Evaluate(update.Failures, SpecialOrderVideoFailureCooldownRules.TryCreateKey(19, SpecialOrderKind.Satin, 101)!, 1000).CoolingDown); Assert.False(SpecialOrderVideoFailureCooldownRules.Evaluate(update.Failures, SpecialOrderVideoFailureCooldownRules.TryCreateKey(34, SpecialOrderKind.Satin, null)!, 1000).CoolingDown);
        var box = SpecialOrderVideoFailureCooldownRules.TryCreateKey(19, SpecialOrderKind.Satin, 101)!; var boxed = SpecialOrderVideoFailureCooldownRules.RecordExplicitFailure(update.Failures, box, 2000); Assert.True(boxed.Applied); Assert.True(boxed.Failures!.ContainsKey(SpecialOrderVideoFailureCooldownRules.TryCreateKey(19, SpecialOrderKind.Decorate, 101)!)); Assert.True(SpecialOrderVideoFailureCooldownRules.Evaluate(boxed.Failures, box, 301999).CoolingDown); Assert.False(SpecialOrderVideoFailureCooldownRules.Evaluate(boxed.Failures, box, 302000).CoolingDown); Assert.True(SpecialOrderVideoFailureCooldownRules.Evaluate(boxed.Failures, Satin19, 300000).CoolingDown);
        var refreshed = SpecialOrderVideoFailureCooldownRules.RecordExplicitFailure(update.Failures, Satin19, 250000); Assert.Equal(550000, refreshed.Failures![Satin19]); Assert.Equal(301000, update.Failures[Satin19]); Assert.True(SpecialOrderVideoFailureCooldownRules.Evaluate(refreshed.Failures, Satin19, 301000).CoolingDown);
    }

    [Fact]
    public void Unknown_corrupt_or_overflowing_state_fails_closed_and_clear_removes_only_one_valid_key()
    {
        var failed = Failed(); var box = SpecialOrderVideoFailureCooldownRules.TryCreateKey(19, SpecialOrderKind.Decorate, 101)!; var both = SpecialOrderVideoFailureCooldownRules.RecordExplicitFailure(failed, box, 2000).Failures!;
        Assert.Equal("video-cooldown-state-missing-conservative", SpecialOrderVideoFailureCooldownRules.Evaluate(null, Satin19, 1000).Reason); Assert.True(SpecialOrderVideoFailureCooldownRules.Evaluate(null, Satin19, 1000).CoolingDown); Assert.Equal("video-cooldown-key-invalid-conservative", SpecialOrderVideoFailureCooldownRules.Evaluate(failed, null, 1000).Reason); Assert.Equal("video-cooldown-time-invalid-conservative", SpecialOrderVideoFailureCooldownRules.Evaluate(failed, Satin19, -1).Reason);
        var badKey = ImmutableDictionary<SpecialOrderVideoCooldownKey, long>.Empty.Add(new(19, SpecialOrderVideoCooldownScope.Kind, 99), 301000); var badValue = ImmutableDictionary<SpecialOrderVideoCooldownKey, long>.Empty.Add(Satin19, 299999); Assert.True(SpecialOrderVideoFailureCooldownRules.Evaluate(badKey, Satin19, 1000).CoolingDown); Assert.Equal("video-cooldown-state-invalid-conservative", SpecialOrderVideoFailureCooldownRules.Evaluate(badValue, Satin19, 1000).Reason); Assert.True(SpecialOrderVideoFailureCooldownRules.RecordExplicitFailure(badValue, Satin19, 1000).Failures!.ContainsKey(Satin19)); Assert.False(SpecialOrderVideoFailureCooldownRules.RecordExplicitFailure(badValue, Satin19, 1000).Applied);
        var absent = SpecialOrderVideoFailureCooldownRules.Evaluate(failed, Decorate19, 1000); Assert.False(absent.CoolingDown); Assert.Null(absent.UntilMs); Assert.Equal("video-cooldown-no-failure-entry", absent.Reason);
        Assert.Equal("video-cooldown-key-invalid", SpecialOrderVideoFailureCooldownRules.RecordExplicitFailure(failed, null, 1000).Reason); Assert.False(SpecialOrderVideoFailureCooldownRules.RecordExplicitFailure(ImmutableDictionary<SpecialOrderVideoCooldownKey, long>.Empty, Satin19, -1).Applied); Assert.Equal("video-cooldown-time-invalid", SpecialOrderVideoFailureCooldownRules.RecordExplicitFailure(ImmutableDictionary<SpecialOrderVideoCooldownKey, long>.Empty, Satin19, long.MaxValue).Reason);
        var maximum = SpecialOrderVideoFailureCooldownRules.RecordExplicitFailure(ImmutableDictionary<SpecialOrderVideoCooldownKey, long>.Empty, Satin19, long.MaxValue - 300000); Assert.True(maximum.Applied); Assert.Equal(long.MaxValue, maximum.Failures![Satin19]); Assert.True(SpecialOrderVideoFailureCooldownRules.Evaluate(maximum.Failures, Satin19, long.MaxValue - 1).CoolingDown); Assert.False(SpecialOrderVideoFailureCooldownRules.Evaluate(maximum.Failures, Satin19, long.MaxValue).CoolingDown);
        var cleared = SpecialOrderVideoFailureCooldownRules.ClearAfterExplicitConfirmedSuccess(both, Satin19); Assert.True(cleared.Applied); Assert.False(cleared.Failures!.ContainsKey(Satin19)); Assert.True(cleared.Failures.ContainsKey(box)); Assert.True(both.ContainsKey(Satin19)); Assert.Equal("video-cooldown-confirmed-success-cleared", cleared.Reason); Assert.False(SpecialOrderVideoFailureCooldownRules.ClearAfterExplicitConfirmedSuccess(null, Satin19).Applied); Assert.False(SpecialOrderVideoFailureCooldownRules.ClearAfterExplicitConfirmedSuccess(badValue, Satin19).Failures!.ContainsKey(box)); Assert.False(SpecialOrderVideoFailureCooldownRules.ClearAfterExplicitConfirmedSuccess(both, null).Applied);
    }
}
