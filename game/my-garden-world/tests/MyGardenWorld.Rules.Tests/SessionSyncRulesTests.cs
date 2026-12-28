using MyGardenWorld.Rules.Session;

namespace MyGardenWorld.Rules.Tests;

public sealed class SessionSyncRulesTests
{
    private static readonly int[] Servers = [730, 731];
    private static readonly LazySyncEntry[] EmptyEntries = [];
    private static readonly string[] ExpectedApplied = ["usr.water"];
    private static readonly string[] ExpectedSkipped = ["usr.newField", "usr.deleted"];

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(-1)]
    public void server_index_missing_or_non_positive_rejected(int? index)
    {
        var d = SessionServerIndexRules.Evaluate(index, Servers);
        Assert.False(d.Allowed);
    }

    [Fact]
    public void server_index_not_in_list_rejected()
    {
        Assert.Equal(SessionServerIndexRules.ReasonNotListed, SessionServerIndexRules.Evaluate(999, Servers).Reason);
    }

    [Fact]
    public void server_index_unknown_list_rejected()
    {
        Assert.Equal(SessionServerIndexRules.ReasonListUnknown, SessionServerIndexRules.Evaluate(730, null).Reason);
        Assert.Equal(SessionServerIndexRules.ReasonListUnknown, SessionServerIndexRules.Evaluate(730, Array.Empty<int>()).Reason);
    }

    [Fact]
    public void server_index_listed_allowed()
    {
        Assert.True(SessionServerIndexRules.Evaluate(730, Servers).Allowed);
    }

    [Theory]
    [InlineData(SessionStartupPhase.NotStarted)]
    [InlineData(SessionStartupPhase.GatewayLoggedIn)]
    [InlineData(SessionStartupPhase.GameLoggedIn)]
    public void business_write_before_full_sync_blocked(SessionStartupPhase phase)
    {
        Assert.False(SessionStartupRules.CanSendBusinessRequest(phase).Allowed);
    }

    [Fact]
    public void business_write_after_full_sync_allowed()
    {
        Assert.True(SessionStartupRules.CanSendBusinessRequest(SessionStartupPhase.FullSyncDone).Allowed);
    }

    [Fact]
    public void snapshot_binding_mismatch_discards()
    {
        Assert.False(SessionStartupRules.IsSnapshotUsable("a", 730, 1, "b", 730, 1).Allowed);
        Assert.False(SessionStartupRules.IsSnapshotUsable("a", 730, 1, "a", 731, 1).Allowed);
        Assert.False(SessionStartupRules.IsSnapshotUsable("a", 730, 1, "a", 730, 2).Allowed);
        Assert.True(SessionStartupRules.IsSnapshotUsable("a", 730, 1, "a", 730, 1).Allowed);
    }

    [Fact]
    public void send_outcome_classification()
    {
        Assert.Equal(SessionSendOutcome.NotSent, SessionSendOutcomeRules.Classify(false, false, false));
        Assert.Equal(SessionSendOutcome.Unknown, SessionSendOutcomeRules.Classify(true, false, false));
        Assert.Equal(SessionSendOutcome.Unknown, SessionSendOutcomeRules.Classify(true, true, false));
        Assert.Equal(SessionSendOutcome.ConfirmedPersisted, SessionSendOutcomeRules.Classify(true, true, true));
        Assert.True(SessionSendOutcomeRules.CanRetryEstablish(SessionSendOutcome.NotSent));
        Assert.False(SessionSendOutcomeRules.CanRetryEstablish(SessionSendOutcome.Unknown));
        Assert.False(SessionSendOutcomeRules.CanRetryEstablish(SessionSendOutcome.ConfirmedPersisted));
    }

    [Fact]
    public void unknown_inflight_blocks_only_dependent_writes()
    {
        Assert.False(SessionSendOutcomeRules.CanSendDependentWrite(true, true).Allowed);
        Assert.True(SessionSendOutcomeRules.CanSendDependentWrite(true, false).Allowed);
        Assert.True(SessionSendOutcomeRules.CanSendDependentWrite(false, true).Allowed);
    }

    [Fact]
    public void lazy_sync_identity_mismatch_discards_batch()
    {
        var a = LazySyncMergeRules.Audit(1, 2, false, true, EmptyEntries);
        Assert.False(a.ApplyBatch);
        Assert.Equal(LazySyncMergeRules.ReasonIdentityMismatch, a.Reason);
        Assert.False(LazySyncMergeRules.Audit(1, 2, true, false, EmptyEntries).ApplyBatch);
    }

    [Fact]
    public void lazy_sync_stale_epoch_discards_batch()
    {
        var a = LazySyncMergeRules.Audit(5, 4, true, true, EmptyEntries);
        Assert.False(a.ApplyBatch);
        Assert.Equal(LazySyncMergeRules.ReasonStaleEpoch, a.Reason);
    }

    [Fact]
    public void lazy_sync_applies_known_non_null_skips_unknown_and_null()
    {
        var entries = new[]
        {
            new LazySyncEntry("usr.water", true, true),
            new LazySyncEntry("usr.newField", false, true),
            new LazySyncEntry("usr.deleted", true, false),
            new LazySyncEntry("usr.water", true, true),
        };
        var a = LazySyncMergeRules.Audit(1, 1, true, true, entries);
        Assert.True(a.ApplyBatch);
        Assert.Equal(ExpectedApplied, a.AppliedPaths);
        Assert.Equal(ExpectedSkipped, a.SkippedPaths);
        Assert.Equal(3, a.Warnings.Count);
    }

    [Fact]
    public void lazy_sync_null_batch_invalid()
    {
        var a = LazySyncMergeRules.Audit(1, 1, true, true, null);
        Assert.False(a.ApplyBatch);
        Assert.Equal(LazySyncMergeRules.ReasonInvalidBatch, a.Reason);
    }
}