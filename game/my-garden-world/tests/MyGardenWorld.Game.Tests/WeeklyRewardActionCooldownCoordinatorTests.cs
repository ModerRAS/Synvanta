using MyGardenWorld.Game.WeeklyRewards;
using MyGardenWorld.Rules.WeeklyRewards;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;

public sealed class WeeklyRewardActionCooldownCoordinatorTests
{
    private static string TempDir() => Path.Combine(Path.GetTempPath(), "mygarden-weekly-cooldown-coordinator-" + Guid.NewGuid().ToString("N"));
    private static WeeklyRewardActionIdentity A(long task = 1) => new(WeeklyRewardActionKind.WeeklyActivity, "account-A", WeeklyTaskId: task, BusinessWeekKey: "week-1");

    [Fact]
    public void Explicit_business_rejection_persists_ten_minutes_and_only_explicit_success_clears_after_expiry()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "cooldown.json");
        try
        {
            var store = new WeeklyRewardActionCooldownFileStore(path, new FileSystemLedgerStorage()); var coord = new WeeklyRewardActionCooldownCoordinator(store, A());
            var rejected = coord.RecordBusinessRejection(2000); Assert.Equal(WeeklyRewardCooldownCoordinatorStatus.Applied, rejected.Status); Assert.Equal("weekly-reward-business-rejection-recorded", rejected.Reason); Assert.Equal(602_000, rejected.Cooldown!.BlockedUntilUnixMs); Assert.Equal(A(), rejected.Cooldown.Identity);
            var restarted = new WeeklyRewardActionCooldownCoordinator(new WeeklyRewardActionCooldownFileStore(path, new FileSystemLedgerStorage()), A()); var extended = restarted.RecordBusinessRejection(3000); Assert.Equal(603_000, extended.Cooldown!.BlockedUntilUnixMs); var earlier = restarted.RecordBusinessRejection(50); Assert.Equal(extended.Cooldown, earlier.Cooldown);
            Assert.False(WeeklyRewardActionCooldownRules.IsBlocked(extended.Cooldown, 603_000)); Assert.Equal(603_000, new WeeklyRewardActionCooldownFileStore(path, new FileSystemLedgerStorage()).Read().Cooldown!.BlockedUntilUnixMs);
            var cleared = restarted.RecordAuthoritativeSuccess(); Assert.Equal(WeeklyRewardCooldownCoordinatorStatus.Applied, cleared.Status); Assert.Equal("weekly-reward-cooldown-cleared", cleared.Reason); Assert.Null(cleared.Cooldown!.BlockedUntilUnixMs); Assert.Equal(A(), cleared.Cooldown.Identity); Assert.Equal(cleared.Cooldown, new WeeklyRewardActionCooldownFileStore(path, new FileSystemLedgerStorage()).Read().Cooldown); Assert.True(PersistentLockReleasedProbe.IsReleased(path)); Assert.Empty(Directory.GetFiles(dir, "*.tmp"));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Bad_clock_identity_mismatch_missing_success_and_idempotence_do_not_write_unexpected_data()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "cooldown.json");
        try
        {
            var store = new WeeklyRewardActionCooldownFileStore(path, new FileSystemLedgerStorage()); var coord = new WeeklyRewardActionCooldownCoordinator(store, A());
            var badClock = coord.RecordBusinessRejection(0); Assert.Equal(WeeklyRewardCooldownCoordinatorStatus.Rejected, badClock.Status); Assert.Equal("weekly-reward-cooldown-clock-invalid", badClock.Reason); Assert.Equal(A(), badClock.Cooldown!.Identity); Assert.False(File.Exists(path));
            var emptySuccess = coord.RecordAuthoritativeSuccess(); Assert.Equal(WeeklyRewardCooldownCoordinatorStatus.Applied, emptySuccess.Status); Assert.Null(emptySuccess.Cooldown!.BlockedUntilUnixMs); Assert.False(File.Exists(path));
            Assert.Equal(WeeklyRewardCooldownCoordinatorStatus.Applied, coord.RecordBusinessRejection(1000).Status); var mismatchCoord = new WeeklyRewardActionCooldownCoordinator(store, A(2)); var mismatch = mismatchCoord.RecordBusinessRejection(2000); Assert.Equal(WeeklyRewardCooldownCoordinatorStatus.Unavailable, mismatch.Status); Assert.Equal("weekly-cooldown-identity-mismatch", mismatch.Reason); Assert.Null(mismatch.Cooldown); Assert.Equal(601_000, new WeeklyRewardActionCooldownFileStore(path, new FileSystemLedgerStorage()).Read().Cooldown!.BlockedUntilUnixMs);
            Assert.Throws<ArgumentNullException>(() => new WeeklyRewardActionCooldownCoordinator(null!, A())); Assert.Throws<ArgumentException>(() => new WeeklyRewardActionCooldownCoordinator(store, null!)); Assert.Throws<ArgumentException>(() => new WeeklyRewardActionCooldownCoordinator(store, A(0))); Assert.True(PersistentLockReleasedProbe.IsReleased(path));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Corrupt_file_or_busy_lease_is_unavailable_without_overwrite_and_success_works_after_release()
    {
        var dir = TempDir(); var path = Path.Combine(dir, "cooldown.json");
        try
        {
            Directory.CreateDirectory(dir); var corrupt = "{\"version\":1}"; File.WriteAllText(path, corrupt);
            var store = new WeeklyRewardActionCooldownFileStore(path, new FileSystemLedgerStorage()); var coord = new WeeklyRewardActionCooldownCoordinator(store, A());
            foreach (var r in new[] { coord.RecordBusinessRejection(1000), coord.RecordAuthoritativeSuccess() }) { Assert.Equal(WeeklyRewardCooldownCoordinatorStatus.Unavailable, r.Status); Assert.Equal("weekly-cooldown-schema-invalid", r.Reason); Assert.Null(r.Cooldown); }
            Assert.Equal(corrupt, File.ReadAllText(path)); File.Delete(path);
            using (var held = store.TryAcquireExclusiveLease(out _)) { var busy = new WeeklyRewardActionCooldownCoordinator(new WeeklyRewardActionCooldownFileStore(path, new FileSystemLedgerStorage()), A()).RecordBusinessRejection(1000); Assert.Equal(WeeklyRewardCooldownCoordinatorStatus.Unavailable, busy.Status); Assert.Equal("weekly-cooldown-file-lock-busy", busy.Reason); Assert.Null(busy.Cooldown); Assert.False(File.Exists(path)); }
            var applied = coord.RecordBusinessRejection(1000); Assert.Equal(WeeklyRewardCooldownCoordinatorStatus.Applied, applied.Status); Assert.Equal(601_000, new WeeklyRewardActionCooldownFileStore(path, new FileSystemLedgerStorage()).Read().Cooldown!.BlockedUntilUnixMs); Assert.Equal(WeeklyRewardCooldownCoordinatorStatus.Applied, coord.RecordAuthoritativeSuccess().Status); Assert.True(PersistentLockReleasedProbe.IsReleased(path));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }
}
