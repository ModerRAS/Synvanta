using MyGardenWorld.Game.WeeklyRewards;
using MyGardenWorld.Rules.WeeklyRewards;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;

public sealed class WeeklyRewardActionCooldownFileStoreTests
{
    private static string TempPath() => Path.Combine(Path.GetTempPath(), "mygarden-weekly-action-cooldown-" + Guid.NewGuid().ToString("N"), "nested", "cooldown.json");
    private static WeeklyRewardActionCooldown Empty(long task = 1) => WeeklyRewardActionCooldownRules.Empty(new WeeklyRewardActionIdentity(WeeklyRewardActionKind.WeeklyActivity, "account-A", WeeklyTaskId: task, BusinessWeekKey: "week-1"));

    [Fact]
    public void Missing_empty_rejected_expired_and_cleared_values_roundtrip_without_auto_clearing_missing_file()
    {
        var path = TempPath(); var dir = Path.GetDirectoryName(Path.GetDirectoryName(path))!;
        try
        {
            var store = new WeeklyRewardActionCooldownFileStore(path, new FileSystemLedgerStorage()); var missing = store.Read(); Assert.Equal(WeeklyRewardActionCooldownFileStatus.Missing, missing.Status); Assert.Null(missing.Cooldown); Assert.Null(missing.Error); Assert.False(File.Exists(path));
            var empty = Empty(); store.Write(empty); var reread = new WeeklyRewardActionCooldownFileStore(path, new FileSystemLedgerStorage()).Read(); Assert.Equal(WeeklyRewardActionCooldownFileStatus.Valid, reread.Status); Assert.Null(reread.Error); Assert.Equal(empty, reread.Cooldown);
            var rejected = WeeklyRewardActionCooldownRules.RecordBusinessRejection(reread.Cooldown, 2000).State!; store.Write(rejected); var persisted = new WeeklyRewardActionCooldownFileStore(path, new FileSystemLedgerStorage()).Read().Cooldown!; Assert.Equal(rejected, persisted); Assert.Equal(602_000, persisted.BlockedUntilUnixMs); Assert.False(WeeklyRewardActionCooldownRules.IsBlocked(persisted, 602_000)); Assert.Equal(602_000, new WeeklyRewardActionCooldownFileStore(path, new FileSystemLedgerStorage()).Read().Cooldown!.BlockedUntilUnixMs);
            var cleared = WeeklyRewardActionCooldownRules.RecordAuthoritativeSuccess(persisted).State!; store.Write(cleared); Assert.Equal(empty, new WeeklyRewardActionCooldownFileStore(path, new FileSystemLedgerStorage()).Read().Cooldown); var otherTask = Empty(2); store.Write(otherTask); Assert.Equal(otherTask, new WeeklyRewardActionCooldownFileStore(path, new FileSystemLedgerStorage()).Read().Cooldown);
            Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(path)!, "*.tmp")); Assert.True(PersistentLockReleasedProbe.IsReleased(path));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Invalid_write_preserves_missing_or_corrupt_file_and_optional_lease_is_mutually_exclusive()
    {
        var path = TempPath(); var dir = Path.GetDirectoryName(Path.GetDirectoryName(path))!;
        try
        {
            Assert.Throws<ArgumentException>(() => new WeeklyRewardActionCooldownFileStore(" \t", new FileSystemLedgerStorage())); var store = new WeeklyRewardActionCooldownFileStore(path, new FileSystemLedgerStorage());
            Assert.Throws<ArgumentNullException>(() => store.Write(null!)); Assert.Throws<ArgumentException>(() => store.Write(Empty() with { BlockedUntilUnixMs = 0 })); Assert.Throws<ArgumentException>(() => store.Write(Empty() with { Identity = null! })); Assert.False(Directory.Exists(dir));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!); var corrupt = "{\"version\":1,\"blockedUntilUnixMs\":null,\"activeAction\":null} trailing"; File.WriteAllText(path, corrupt);
            var bad = store.Read(); Assert.Equal(WeeklyRewardActionCooldownFileStatus.Invalid, bad.Status); Assert.Null(bad.Cooldown); Assert.Equal("weekly-cooldown-json-invalid", bad.Error);
            Assert.Throws<ArgumentException>(() => store.Write(Empty() with { BlockedUntilUnixMs = -1 })); Assert.Equal(corrupt, File.ReadAllText(path));
            using (var held = store.TryAcquireExclusiveLease(out var error))
            {
                Assert.NotNull(held); Assert.Null(error); Assert.Null(store.TryAcquireExclusiveLease(out var busy)); Assert.Equal("weekly-cooldown-file-lock-busy", busy); Assert.Null(new WeeklyRewardActionCooldownFileStore(path, new FileSystemLedgerStorage()).TryAcquireExclusiveLease(out var other)); Assert.Equal("weekly-cooldown-file-lock-busy", other);
                var replacement = Empty(2) with { BlockedUntilUnixMs = 999 }; store.Write(replacement); Assert.Equal(replacement, new WeeklyRewardActionCooldownFileStore(path, new FileSystemLedgerStorage()).Read().Cooldown);
            }
            using (var released = new WeeklyRewardActionCooldownFileStore(path, new FileSystemLedgerStorage()).TryAcquireExclusiveLease(out var after)) { Assert.NotNull(released); Assert.Null(after); }
            Assert.True(PersistentLockReleasedProbe.IsReleased(path)); Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(path)!, "*.tmp"));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }
}
