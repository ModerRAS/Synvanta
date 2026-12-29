using MyGardenWorld.Game.ShareRewards;
using MyGardenWorld.Rules.ShareRewards;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;

public sealed class ShareRewardFlowerArtPrecheckTests
{
    private const string Day = "2026-12-27";
    private static readonly TimeZoneInfo Utc8 = TimeZoneInfo.CreateCustomTimeZone("share-art-precheck-utc8", TimeSpan.FromHours(8), "UTC+8", "UTC+8");
    private static readonly long Now = DateTimeOffset.Parse("2026-12-27T03:30:00Z", System.Globalization.CultureInfo.InvariantCulture).ToUnixTimeMilliseconds();
    private static readonly long NextDay = DateTimeOffset.Parse("2026-12-27T16:00:01Z", System.Globalization.CultureInfo.InvariantCulture).ToUnixTimeMilliseconds();
    private static readonly ShareRewardSettings Enabled = new(FlowerArtFirstEnabled: true);
    private static readonly long[] Made = [9, 4, 7]; private static readonly long[] Received = [7];

    [Fact]
    public void Disabled_makes_no_reads_and_missing_ledger_is_empty_then_caller_sets_choose_lowest_eligible()
    {
        var directory = Path.Combine(Path.GetTempPath(), "mygarden-art-precheck-empty-" + Guid.NewGuid().ToString("N")); var path = Path.Combine(directory, "ledger.json");
        try
        {
            var ledger = new ShareRewardAttemptCoordinator(new ShareRewardAttemptFileStore(path, new FileSystemLedgerStorage()));
            Assert.Equal("share-art-disabled", ShareRewardFlowerArtPrecheck.Evaluate(ShareRewardSettings.AllDisabled, Made, Received, 0, ledger, Now, Utc8).Reason);
            Assert.Equal("share-art-disabled", ShareRewardFlowerArtPrecheck.Evaluate(null, null, null, 1, ledger, 0, Utc8).Reason);
            var ok = ShareRewardFlowerArtPrecheck.Evaluate(Enabled, Made, Received, 0, ledger, Now, Utc8); Assert.True(ok.Eligible); Assert.Equal(4, ok.CandidateTargetId); Assert.False(File.Exists(path));
            Assert.Equal("share-art-received-unknown", ShareRewardFlowerArtPrecheck.Evaluate(Enabled, Made, null, 0, ledger, Now, Utc8).Reason);
            Assert.Equal("share-art-made-invalid", ShareRewardFlowerArtPrecheck.Evaluate(Enabled, [4, 4], Received, 0, ledger, Now, Utc8).Reason);
            Assert.Equal("share-art-attempt-count-invalid", ShareRewardFlowerArtPrecheck.Evaluate(Enabled, Made, Received, -1, ledger, Now, Utc8).Reason);
            Assert.Equal("share-art-clock-invalid", ShareRewardFlowerArtPrecheck.Evaluate(Enabled, Made, Received, 0, ledger, 0, Utc8).Reason);
            Assert.Equal("share-art-run-count-inconsistent", ShareRewardFlowerArtPrecheck.Evaluate(Enabled, Made, Received, 1, ledger, Now, Utc8).Reason);
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void Leased_missing_ledger_is_empty_and_busy_ledger_lease_fails_closed()
    {
        var directory = Path.Combine(Path.GetTempPath(), "mygarden-art-precheck-leased-" + Guid.NewGuid().ToString("N")); var path = Path.Combine(directory, "ledger.json");
        try
        {
            var ledger = new ShareRewardAttemptCoordinator(new ShareRewardAttemptFileStore(path, new FileSystemLedgerStorage()));
            var ok = ShareRewardFlowerArtPrecheck.EvaluateUnderLease(Enabled, Made, Received, 0, ledger, Now, Utc8);
            Assert.True(ok.Eligible); Assert.Equal(4, ok.CandidateTargetId); Assert.False(File.Exists(path));
            using var held = new ShareRewardAttemptFileStore(path, new FileSystemLedgerStorage()).TryAcquireExclusiveLease(out var holdError);
            Assert.NotNull(held); Assert.Null(holdError);
            Assert.Equal("share-art-ledger-unavailable", ShareRewardFlowerArtPrecheck.EvaluateUnderLease(Enabled, Made, Received, 0, ledger, Now, Utc8).Reason);
            held.Dispose();
            Assert.True(ShareRewardFlowerArtPrecheck.EvaluateUnderLease(Enabled, Made, Received, 0, ledger, Now, Utc8).Eligible);
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void Pending_blocks_and_business_rejected_attempt_stays_consumed_across_new_run_reads()
    {
        var directory = Path.Combine(Path.GetTempPath(), "mygarden-art-precheck-flow-" + Guid.NewGuid().ToString("N")); var path = Path.Combine(directory, "ledger.json");
        try
        {
            var coordinator = new ShareRewardAttemptCoordinator(new ShareRewardAttemptFileStore(path, new FileSystemLedgerStorage()));
            Assert.True(coordinator.Reserve(ShareRewardKind.FlowerArtFirst, Day, 4).Accepted);
            Assert.Equal("share-art-pending-blocks", ShareRewardFlowerArtPrecheck.Evaluate(Enabled, Made, Received, 0, coordinator, Now, Utc8).Reason);
            Assert.True(coordinator.MarkInFlight().Accepted); Assert.True(coordinator.Settle(ShareRewardAttemptPhase.BusinessRejected).Accepted);
            Assert.Equal("share-art-run-limit", ShareRewardFlowerArtPrecheck.Evaluate(Enabled, Made, Received, 1, coordinator, Now, Utc8).Reason);
            var reopened = new ShareRewardAttemptCoordinator(new ShareRewardAttemptFileStore(path, new FileSystemLedgerStorage()));
            var nextRun = ShareRewardFlowerArtPrecheck.Evaluate(Enabled, Made, Received, 0, reopened, Now, Utc8); Assert.True(nextRun.Eligible); Assert.Equal(9, nextRun.CandidateTargetId);
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void Day_rollover_is_explicit_and_corrupt_or_wrong_kind_ledger_blocks_without_writing()
    {
        var directory = Path.Combine(Path.GetTempPath(), "mygarden-art-precheck-days-" + Guid.NewGuid().ToString("N")); var path = Path.Combine(directory, "ledger.json");
        try
        {
            var coordinator = new ShareRewardAttemptCoordinator(new ShareRewardAttemptFileStore(path, new FileSystemLedgerStorage()));
            Assert.True(coordinator.Reserve(ShareRewardKind.FlowerArtFirst, Day, 4).Accepted); Assert.True(coordinator.MarkInFlight().Accepted); Assert.True(coordinator.Settle(ShareRewardAttemptPhase.Confirmed).Accepted);
            var sameDay = ShareRewardFlowerArtPrecheck.Evaluate(Enabled, Made, Received, 0, new ShareRewardAttemptCoordinator(new ShareRewardAttemptFileStore(path, new FileSystemLedgerStorage())), Now, Utc8); Assert.Equal(9, sameDay.CandidateTargetId); Assert.True(sameDay.Eligible);
            var beforeBytes = File.ReadAllBytes(path);
            Assert.Equal("share-art-ledger-stale", ShareRewardFlowerArtPrecheck.Evaluate(Enabled, Made, Received, 0, coordinator, NextDay, Utc8).Reason); Assert.Equal(beforeBytes, File.ReadAllBytes(path));
            Assert.True(coordinator.RollToDay("2026-12-28").Accepted);
            var rolled = ShareRewardFlowerArtPrecheck.Evaluate(Enabled, Made, Received, 0, coordinator, NextDay, Utc8); Assert.True(rolled.Eligible); Assert.Equal(9, rolled.CandidateTargetId);
            Assert.Equal("share-art-ledger-stale", ShareRewardFlowerArtPrecheck.Evaluate(Enabled, Made, Received, 0, coordinator, Now, Utc8).Reason);
            var wrongPath = Path.Combine(directory, "cultivation.json"); var wrong = new ShareRewardAttemptCoordinator(new ShareRewardAttemptFileStore(wrongPath, new FileSystemLedgerStorage())); Assert.True(wrong.Reserve(ShareRewardKind.Cultivation, "2026-12-28", 23001).Accepted);
            Assert.Equal("share-art-ledger-invalid", ShareRewardFlowerArtPrecheck.Evaluate(Enabled, Made, Received, 0, wrong, NextDay, Utc8).Reason);
            var badPath = Path.Combine(directory, "bad.json"); File.WriteAllText(badPath, "{bad");
            Assert.Equal("share-art-ledger-unavailable", ShareRewardFlowerArtPrecheck.Evaluate(Enabled, Made, Received, 0, new ShareRewardAttemptCoordinator(new ShareRewardAttemptFileStore(badPath, new FileSystemLedgerStorage())), NextDay, Utc8).Reason);
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
    }
}
