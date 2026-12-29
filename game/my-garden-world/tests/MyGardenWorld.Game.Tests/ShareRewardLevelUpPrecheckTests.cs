using MyGardenWorld.Game.ShareRewards;
using MyGardenWorld.Rules.ShareRewards;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;

public sealed class ShareRewardLevelUpPrecheckTests
{
    private const string Day = "2026-12-27";
    private static readonly TimeZoneInfo Utc8 = TimeZoneInfo.CreateCustomTimeZone("share-level-precheck-utc8", TimeSpan.FromHours(8), "UTC+8", "UTC+8");
    private static readonly long Now = DateTimeOffset.Parse("2026-12-27T03:30:00Z", System.Globalization.CultureInfo.InvariantCulture).ToUnixTimeMilliseconds();
    private static readonly long NextDay = DateTimeOffset.Parse("2026-12-27T16:00:01Z", System.Globalization.CultureInfo.InvariantCulture).ToUnixTimeMilliseconds();
    private static readonly ShareRewardSettings Enabled = new(LevelUpEnabled: true);

    [Fact]
    public void Disabled_and_missing_ledger_behave_as_pure_observation_gate_without_creating_files()
    {
        var directory = Path.Combine(Path.GetTempPath(), "mygarden-level-precheck-empty-" + Guid.NewGuid().ToString("N")); var path = Path.Combine(directory, "ledger.json");
        try
        {
            var ledger = new ShareRewardAttemptCoordinator(new ShareRewardAttemptFileStore(path, new FileSystemLedgerStorage()));
            Assert.Equal("share-level-disabled", ShareRewardLevelUpPrecheck.Evaluate(ShareRewardSettings.AllDisabled, 5, 6, ledger, Now, Utc8).Reason);
            Assert.Equal("share-level-disabled", ShareRewardLevelUpPrecheck.Evaluate(null, 5, 6, ledger, 0, Utc8).Reason);
            var ok = ShareRewardLevelUpPrecheck.Evaluate(Enabled, 5, 6, ledger, Now, Utc8); Assert.True(ok.Eligible); Assert.Equal(6, ok.CandidateTargetId); Assert.False(File.Exists(path));
            Assert.Equal("share-level-baseline-established", ShareRewardLevelUpPrecheck.Evaluate(Enabled, null, 5, ledger, Now, Utc8).Reason);
            Assert.Equal("share-level-unchanged", ShareRewardLevelUpPrecheck.Evaluate(Enabled, 5, 5, ledger, Now, Utc8).Reason);
            Assert.Equal("share-level-observation-invalid", ShareRewardLevelUpPrecheck.Evaluate(Enabled, 5, 0, ledger, Now, Utc8).Reason);
            Assert.Equal("share-level-clock-invalid", ShareRewardLevelUpPrecheck.Evaluate(Enabled, 5, 6, ledger, 0, Utc8).Reason);
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void Leased_missing_ledger_is_empty_and_busy_ledger_lease_fails_closed()
    {
        var directory = Path.Combine(Path.GetTempPath(), "mygarden-level-precheck-leased-" + Guid.NewGuid().ToString("N")); var path = Path.Combine(directory, "ledger.json");
        try
        {
            var ledger = new ShareRewardAttemptCoordinator(new ShareRewardAttemptFileStore(path, new FileSystemLedgerStorage()));
            var ok = ShareRewardLevelUpPrecheck.EvaluateUnderLease(Enabled, 5, 6, ledger, Now, Utc8);
            Assert.True(ok.Eligible); Assert.Equal(6, ok.CandidateTargetId); Assert.False(File.Exists(path));
            using var held = new ShareRewardAttemptFileStore(path, new FileSystemLedgerStorage()).TryAcquireExclusiveLease(out var holdError);
            Assert.NotNull(held); Assert.Null(holdError);
            Assert.Equal("share-level-ledger-unavailable", ShareRewardLevelUpPrecheck.EvaluateUnderLease(Enabled, 5, 6, ledger, Now, Utc8).Reason);
            held.Dispose();
            Assert.True(ShareRewardLevelUpPrecheck.EvaluateUnderLease(Enabled, 5, 6, ledger, Now, Utc8).Eligible);
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void Persisted_pending_and_confirmed_consumption_feed_real_eligibility_and_daily_limit()
    {
        var directory = Path.Combine(Path.GetTempPath(), "mygarden-level-precheck-flow-" + Guid.NewGuid().ToString("N")); var path = Path.Combine(directory, "ledger.json");
        try
        {
            var coordinator = new ShareRewardAttemptCoordinator(new ShareRewardAttemptFileStore(path, new FileSystemLedgerStorage()));
            Assert.True(coordinator.Reserve(ShareRewardKind.LevelUp, Day, 6).Accepted);
            Assert.Equal("share-level-pending-blocks", ShareRewardLevelUpPrecheck.Evaluate(Enabled, 5, 6, coordinator, Now, Utc8).Reason);
            Assert.True(coordinator.MarkInFlight().Accepted); Assert.True(coordinator.Settle(ShareRewardAttemptPhase.Confirmed).Accepted);
            Assert.Equal("share-level-already-attempted", ShareRewardLevelUpPrecheck.Evaluate(Enabled, 5, 6, new ShareRewardAttemptCoordinator(new ShareRewardAttemptFileStore(path, new FileSystemLedgerStorage())), Now, Utc8).Reason);
            Assert.True(coordinator.Reserve(ShareRewardKind.LevelUp, Day, 7).Accepted); Assert.True(coordinator.MarkInFlight().Accepted); Assert.True(coordinator.Settle(ShareRewardAttemptPhase.Confirmed).Accepted);
            var second = ShareRewardLevelUpPrecheck.Evaluate(Enabled, 6, 8, coordinator, Now, Utc8); Assert.True(second.Eligible); Assert.Equal(8, second.CandidateTargetId);
            Assert.True(coordinator.Reserve(ShareRewardKind.LevelUp, Day, 8).Accepted); Assert.True(coordinator.MarkInFlight().Accepted); Assert.True(coordinator.Settle(ShareRewardAttemptPhase.Confirmed).Accepted);
            var state = coordinator.Read().State!; Assert.Equal(3, state.AttemptsToday); Assert.Equal([6L, 7L, 8L], state.ConsumedTargetIds);
            Assert.Equal("share-level-already-attempted", ShareRewardLevelUpPrecheck.Evaluate(Enabled, 5, 6, coordinator, Now, Utc8).Reason);
            Assert.Equal("share-level-daily-limit", ShareRewardLevelUpPrecheck.Evaluate(Enabled, 8, 9, coordinator, Now, Utc8).Reason);
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void Unknown_stays_blocked_and_rollover_is_explicit_with_stale_wrong_kind_and_corrupt_rejection()
    {
        var directory = Path.Combine(Path.GetTempPath(), "mygarden-level-precheck-days-" + Guid.NewGuid().ToString("N")); var path = Path.Combine(directory, "ledger.json");
        try
        {
            var coordinator = new ShareRewardAttemptCoordinator(new ShareRewardAttemptFileStore(path, new FileSystemLedgerStorage()));
            Assert.True(coordinator.Reserve(ShareRewardKind.LevelUp, Day, 6).Accepted); Assert.True(coordinator.MarkInFlight().Accepted); Assert.True(coordinator.Settle(ShareRewardAttemptPhase.Unknown).Accepted);
            Assert.Equal("share-level-pending-blocks", ShareRewardLevelUpPrecheck.Evaluate(Enabled, 5, 6, coordinator, Now, Utc8).Reason);
            Assert.Equal("share-attempt-pending-blocks-rollover", coordinator.RollToDay("2026-12-28").Reason);
            Assert.Equal("share-level-ledger-stale", ShareRewardLevelUpPrecheck.Evaluate(Enabled, 5, 6, coordinator, NextDay, Utc8).Reason);
            var secondPath = Path.Combine(directory, "confirmed.json"); var confirmed = new ShareRewardAttemptCoordinator(new ShareRewardAttemptFileStore(secondPath, new FileSystemLedgerStorage()));
            Assert.True(confirmed.Reserve(ShareRewardKind.LevelUp, Day, 6).Accepted); Assert.True(confirmed.MarkInFlight().Accepted); Assert.True(confirmed.Settle(ShareRewardAttemptPhase.Confirmed).Accepted);
            Assert.Equal("share-level-ledger-stale", ShareRewardLevelUpPrecheck.Evaluate(Enabled, 6, 7, confirmed, NextDay, Utc8).Reason);
            Assert.True(confirmed.RollToDay("2026-12-28").Accepted);
            Assert.Equal("share-level-already-attempted", ShareRewardLevelUpPrecheck.Evaluate(Enabled, 5, 6, confirmed, NextDay, Utc8).Reason);
            var newLevel = ShareRewardLevelUpPrecheck.Evaluate(Enabled, 6, 7, confirmed, NextDay, Utc8); Assert.True(newLevel.Eligible); Assert.Equal(7, newLevel.CandidateTargetId);
            var wrongPath = Path.Combine(directory, "art.json"); var wrong = new ShareRewardAttemptCoordinator(new ShareRewardAttemptFileStore(wrongPath, new FileSystemLedgerStorage())); Assert.True(wrong.Reserve(ShareRewardKind.FlowerArtFirst, "2026-12-28", 4).Accepted);
            Assert.Equal("share-level-ledger-invalid", ShareRewardLevelUpPrecheck.Evaluate(Enabled, 6, 7, wrong, NextDay, Utc8).Reason);
            var badPath = Path.Combine(directory, "bad.json"); File.WriteAllText(badPath, "{bad");
            Assert.Equal("share-level-ledger-unavailable", ShareRewardLevelUpPrecheck.Evaluate(Enabled, 6, 7, new ShareRewardAttemptCoordinator(new ShareRewardAttemptFileStore(badPath, new FileSystemLedgerStorage())), NextDay, Utc8).Reason);
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
    }
}
