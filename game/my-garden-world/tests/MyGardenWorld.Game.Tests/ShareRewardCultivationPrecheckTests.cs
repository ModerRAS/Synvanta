using MyGardenWorld.Game.ShareRewards;
using MyGardenWorld.Rules.ShareRewards;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;

public sealed class ShareRewardCultivationPrecheckTests
{
    private const string Day = "2026-12-27";
    private static readonly TimeZoneInfo Utc8 = TimeZoneInfo.CreateCustomTimeZone("share-precheck-utc8", TimeSpan.FromHours(8), "UTC+8", "UTC+8");
    private static readonly long Now = DateTimeOffset.Parse("2026-12-27T03:30:00Z", System.Globalization.CultureInfo.InvariantCulture).ToUnixTimeMilliseconds();
    private static readonly long NextDay = DateTimeOffset.Parse("2026-12-27T16:00:01Z", System.Globalization.CultureInfo.InvariantCulture).ToUnixTimeMilliseconds();
    private static readonly ShareRewardSettings Enabled = new(CultivationEnabled: true);
    private static readonly CultivationShareObservation[] Rows = [new(30, 2, 0), new(10, 2, 0), new(11, 1, 0), new(12, 2, 1)];

    [Fact]
    public void Missing_ledger_and_cooldown_are_known_empty_and_disabled_short_circuits_without_creating_files()
    {
        var directory = Path.Combine(Path.GetTempPath(), "mygarden-share-precheck-empty-" + Guid.NewGuid().ToString("N")); var ledgerPath = Path.Combine(directory, "ledger.json"); var cooldownPath = Path.Combine(directory, "cooldown.json");
        try
        {
            var ledger = new ShareRewardAttemptCoordinator(new ShareRewardAttemptFileStore(ledgerPath, new FileSystemLedgerStorage())); var cooldown = new ShareRewardCultivationCooldownFileStore(cooldownPath, new FileSystemLedgerStorage());
            var disabled = ShareRewardCultivationPrecheck.Evaluate(ShareRewardSettings.AllDisabled, Rows, 0, ledger, cooldown, Now, Utc8); Assert.False(disabled.Eligible); Assert.Equal("share-cultivation-disabled", disabled.Reason); Assert.Null(disabled.CandidateTargetId);
            Assert.Equal("share-cultivation-disabled", ShareRewardCultivationPrecheck.Evaluate(null, Rows, 0, ledger, cooldown, 0, Utc8).Reason);
            var eligible = ShareRewardCultivationPrecheck.Evaluate(Enabled, Rows, 0, ledger, cooldown, Now, Utc8); Assert.True(eligible.Eligible); Assert.Equal(10, eligible.CandidateTargetId); Assert.False(File.Exists(ledgerPath)); Assert.False(File.Exists(cooldownPath));
            Assert.Equal("share-cultivation-attempt-count-invalid", ShareRewardCultivationPrecheck.Evaluate(Enabled, Rows, -1, ledger, cooldown, Now, Utc8).Reason);
            Assert.Equal("share-cultivation-clock-invalid", ShareRewardCultivationPrecheck.Evaluate(Enabled, Rows, 0, ledger, cooldown, 0, Utc8).Reason);
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void Leased_missing_ledger_and_cooldown_are_known_empty_and_busy_ledger_lease_fails_closed()
    {
        var directory = Path.Combine(Path.GetTempPath(), "mygarden-share-precheck-leased-" + Guid.NewGuid().ToString("N")); var ledgerPath = Path.Combine(directory, "ledger.json"); var cooldownPath = Path.Combine(directory, "cooldown.json");
        try
        {
            var ledger = new ShareRewardAttemptCoordinator(new ShareRewardAttemptFileStore(ledgerPath, new FileSystemLedgerStorage())); var cooldown = new ShareRewardCultivationCooldownFileStore(cooldownPath, new FileSystemLedgerStorage());
            var eligible = ShareRewardCultivationPrecheck.EvaluateUnderLease(Enabled, Rows, 0, ledger, cooldown, Now, Utc8);
            Assert.True(eligible.Eligible); Assert.Equal(10, eligible.CandidateTargetId); Assert.False(File.Exists(ledgerPath)); Assert.False(File.Exists(cooldownPath));
            using var held = new ShareRewardAttemptFileStore(ledgerPath, new FileSystemLedgerStorage()).TryAcquireExclusiveLease(out var holdError);
            Assert.NotNull(held); Assert.Null(holdError);
            Assert.Equal("share-cultivation-ledger-unavailable", ShareRewardCultivationPrecheck.EvaluateUnderLease(Enabled, Rows, 0, ledger, cooldown, Now, Utc8).Reason);
            held.Dispose();
            Assert.True(ShareRewardCultivationPrecheck.EvaluateUnderLease(Enabled, Rows, 0, ledger, cooldown, Now, Utc8).Eligible);
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void Pending_blocks_and_business_rejection_consumes_targets_but_only_explicit_cooldown_file_blocks_until_deadline()
    {
        var directory = Path.Combine(Path.GetTempPath(), "mygarden-share-precheck-flow-" + Guid.NewGuid().ToString("N")); var ledgerPath = Path.Combine(directory, "ledger.json"); var cooldownPath = Path.Combine(directory, "cooldown.json");
        try
        {
            var coordinator = new ShareRewardAttemptCoordinator(new ShareRewardAttemptFileStore(ledgerPath, new FileSystemLedgerStorage())); var cooldown = new ShareRewardCultivationCooldownFileStore(cooldownPath, new FileSystemLedgerStorage());
            Assert.True(coordinator.Reserve(ShareRewardKind.Cultivation, Day, 10).Accepted);
            Assert.Equal("share-cultivation-pending-blocks", ShareRewardCultivationPrecheck.Evaluate(Enabled, Rows, 1, coordinator, cooldown, Now, Utc8).Reason);
            Assert.True(coordinator.MarkInFlight().Accepted); Assert.True(coordinator.Settle(ShareRewardAttemptPhase.BusinessRejected).Accepted);
            Assert.Equal("share-cultivation-run-limit", ShareRewardCultivationPrecheck.Evaluate(Enabled, Rows, 1, coordinator, cooldown, Now, Utc8).Reason);
            var afterReject = ShareRewardCultivationPrecheck.Evaluate(Enabled, Rows, 0, coordinator, cooldown, Now, Utc8); Assert.True(afterReject.Eligible); Assert.Equal(30, afterReject.CandidateTargetId); Assert.False(File.Exists(cooldownPath));
            Assert.True(cooldown.RecordBusinessRejection(Now).Accepted);
            var blocked = ShareRewardCultivationPrecheck.Evaluate(Enabled, Rows, 0, coordinator, cooldown, Now + 1, Utc8); Assert.Equal("share-cultivation-cooldown-blocks", blocked.Reason);
            Assert.Equal("share-cultivation-clock-invalid", ShareRewardCultivationPrecheck.Evaluate(Enabled, Rows, 0, coordinator, cooldown, 0, Utc8).Reason);
            Assert.Equal("share-cultivation-run-count-inconsistent", ShareRewardCultivationPrecheck.Evaluate(Enabled, Rows, 2, coordinator, cooldown, Now + 1, Utc8).Reason);
            var expired = ShareRewardCultivationPrecheck.Evaluate(Enabled, Rows, 0, coordinator, cooldown, Now + 1_800_000, Utc8); Assert.True(expired.Eligible); Assert.Equal(30, expired.CandidateTargetId);
            Assert.Equal(Now + 1_800_000, new ShareRewardCultivationCooldownFileStore(cooldownPath, new FileSystemLedgerStorage()).Read().Cooldown!.BlockedUntilUnixMs);
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void Same_day_confirmation_is_read_from_disk_rollover_is_explicit_and_corrupt_or_wrong_kind_evidence_is_blocked()
    {
        var directory = Path.Combine(Path.GetTempPath(), "mygarden-share-precheck-days-" + Guid.NewGuid().ToString("N")); var ledgerPath = Path.Combine(directory, "ledger.json"); var cooldownPath = Path.Combine(directory, "cooldown.json");
        try
        {
            var coordinator = new ShareRewardAttemptCoordinator(new ShareRewardAttemptFileStore(ledgerPath, new FileSystemLedgerStorage())); var cooldown = new ShareRewardCultivationCooldownFileStore(cooldownPath, new FileSystemLedgerStorage());
            Assert.True(coordinator.Reserve(ShareRewardKind.Cultivation, Day, 30).Accepted); Assert.True(coordinator.MarkInFlight().Accepted); Assert.True(coordinator.Settle(ShareRewardAttemptPhase.Confirmed).Accepted);
            var afterConfirmed = ShareRewardCultivationPrecheck.Evaluate(Enabled, Rows, 0, new ShareRewardAttemptCoordinator(new ShareRewardAttemptFileStore(ledgerPath, new FileSystemLedgerStorage())), cooldown, Now, Utc8); Assert.True(afterConfirmed.Eligible); Assert.Equal(10, afterConfirmed.CandidateTargetId);
            Assert.Equal("share-cultivation-ledger-stale", ShareRewardCultivationPrecheck.Evaluate(Enabled, Rows, 0, coordinator, cooldown, NextDay, Utc8).Reason);
            Assert.True(coordinator.RollToDay("2026-12-28").Accepted);
            var newDay = ShareRewardCultivationPrecheck.Evaluate(Enabled, Rows, 0, coordinator, cooldown, NextDay, Utc8); Assert.True(newDay.Eligible); Assert.Equal(10, newDay.CandidateTargetId);
            Assert.Equal("share-cultivation-ledger-stale", ShareRewardCultivationPrecheck.Evaluate(Enabled, Rows, 0, coordinator, cooldown, Now, Utc8).Reason);
            var wrongKindPath = Path.Combine(directory, "level.json"); var wrongKind = new ShareRewardAttemptCoordinator(new ShareRewardAttemptFileStore(wrongKindPath, new FileSystemLedgerStorage())); Assert.True(wrongKind.Reserve(ShareRewardKind.LevelUp, "2026-12-28", 5).Accepted);
            Assert.Equal("share-cultivation-ledger-invalid", ShareRewardCultivationPrecheck.Evaluate(Enabled, Rows, 0, wrongKind, cooldown, NextDay, Utc8).Reason);
            var badLedgerPath = Path.Combine(directory, "bad-ledger.json"); File.WriteAllText(badLedgerPath, "{bad");
            Assert.Equal("share-cultivation-ledger-unavailable", ShareRewardCultivationPrecheck.Evaluate(Enabled, Rows, 0, new ShareRewardAttemptCoordinator(new ShareRewardAttemptFileStore(badLedgerPath, new FileSystemLedgerStorage())), cooldown, NextDay, Utc8).Reason);
            var badCooldownPath = Path.Combine(directory, "bad-cooldown.json"); File.WriteAllText(badCooldownPath, "{bad");
            Assert.Equal("share-cultivation-cooldown-unknown", ShareRewardCultivationPrecheck.Evaluate(Enabled, Rows, 0, coordinator, new ShareRewardCultivationCooldownFileStore(badCooldownPath, new FileSystemLedgerStorage()), NextDay, Utc8).Reason);
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
    }
}
