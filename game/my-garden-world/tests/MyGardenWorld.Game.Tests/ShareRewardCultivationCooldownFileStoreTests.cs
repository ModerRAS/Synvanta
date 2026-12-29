using MyGardenWorld.Game.ShareRewards;
using MyGardenWorld.Rules.ShareRewards;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;

public sealed class ShareRewardCultivationCooldownFileStoreTests
{
    private const long Now = 1_800_000_000_000;

    [Fact]
    public void Explicit_rejection_persists_thirty_minute_max_deadline_and_success_clears_across_new_stores()
    {
        var directory = Path.Combine(Path.GetTempPath(), "mygarden-share-cd-" + Guid.NewGuid().ToString("N")); var path = Path.Combine(directory, "nested", "cooldown.json");
        try
        {
            var store = new ShareRewardCultivationCooldownFileStore(path, new FileSystemLedgerStorage());
            Assert.Equal(ShareRewardCooldownFileStatus.Missing, store.Read().Status); Assert.False(File.Exists(path));
            var first = store.RecordBusinessRejection(Now); Assert.True(first.Accepted); Assert.Equal("share-cooldown-recorded", first.Reason); Assert.Equal(Now + 1_800_000, first.Cooldown!.BlockedUntilUnixMs); Assert.True(File.Exists(path));
            var reopened = new ShareRewardCultivationCooldownFileStore(path, new FileSystemLedgerStorage());
            Assert.Equal(ShareRewardCooldownFileStatus.Valid, reopened.Read().Status); Assert.Equal(Now + 1_800_000, reopened.Read().Cooldown!.BlockedUntilUnixMs);
            var later = reopened.RecordBusinessRejection(Now + 1_000); Assert.True(later.Accepted); Assert.Equal(Now + 1_801_000, later.Cooldown!.BlockedUntilUnixMs);
            var earlier = reopened.RecordBusinessRejection(Now + 500); Assert.True(earlier.Accepted); Assert.Equal("share-cooldown-unchanged", earlier.Reason); Assert.Equal(Now + 1_801_000, earlier.Cooldown!.BlockedUntilUnixMs);
            Assert.Equal(Now + 1_801_000, new ShareRewardCultivationCooldownFileStore(path, new FileSystemLedgerStorage()).Read().Cooldown!.BlockedUntilUnixMs);
            var cleared = new ShareRewardCultivationCooldownFileStore(path, new FileSystemLedgerStorage()).RecordAuthoritativeSuccess(); Assert.True(cleared.Accepted); Assert.Equal("share-cooldown-cleared", cleared.Reason); Assert.Null(cleared.Cooldown!.BlockedUntilUnixMs);
            Assert.Null(new ShareRewardCultivationCooldownFileStore(path, new FileSystemLedgerStorage()).Read().Cooldown!.BlockedUntilUnixMs);
            Assert.Equal("share-cooldown-unchanged", new ShareRewardCultivationCooldownFileStore(path, new FileSystemLedgerStorage()).RecordAuthoritativeSuccess().Reason);
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void Corrupt_files_and_invalid_arguments_or_writes_fail_without_modifying_or_creating_targets()
    {
        var directory = Path.Combine(Path.GetTempPath(), "mygarden-share-cd-bad-" + Guid.NewGuid().ToString("N")); var path = Path.Combine(directory, "cooldown.json");
        try
        {
            Directory.CreateDirectory(directory); File.WriteAllText(path, "{\"version\":1,\"blockedUntilUnixMs\":\"later\"}");
            var store = new ShareRewardCultivationCooldownFileStore(path, new FileSystemLedgerStorage());
            Assert.Equal(ShareRewardCooldownFileStatus.Invalid, store.Read().Status); Assert.Equal("share-cooldown-json-invalid", store.Read().Error);
            Assert.False(store.RecordBusinessRejection(Now).Accepted); Assert.False(store.RecordAuthoritativeSuccess().Accepted); Assert.Equal("{\"version\":1,\"blockedUntilUnixMs\":\"later\"}", File.ReadAllText(path));
            var invalidCalls = store.RecordBusinessRejection(Now); Assert.False(invalidCalls.Accepted);
            var newDir = Path.Combine(directory, "new"); var fresh = new ShareRewardCultivationCooldownFileStore(Path.Combine(newDir, "cooldown.json"), new FileSystemLedgerStorage());
            Assert.False(fresh.RecordBusinessRejection(0).Accepted); Assert.Equal("share-cooldown-arguments-invalid", fresh.RecordBusinessRejection(0).Reason); Assert.False(fresh.RecordBusinessRejection(-1).Accepted); Assert.False(Directory.Exists(newDir));
            Assert.Throws<ArgumentException>(() => fresh.Write(new ShareRewardCultivationCooldown(0))); Assert.Throws<ArgumentException>(() => fresh.Write(new ShareRewardCultivationCooldown(-1))); Assert.False(Directory.Exists(newDir));
            fresh.Write(ShareRewardCultivationCooldown.Empty); Assert.Equal(ShareRewardCooldownFileStatus.Valid, new ShareRewardCultivationCooldownFileStore(fresh.FullPath, new FileSystemLedgerStorage()).Read().Status);
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void Held_os_lease_rejects_explicit_write_transition_without_target_creation_and_release_recovers()
    {
        var directory = Path.Combine(Path.GetTempPath(), "mygarden-share-cd-lock-" + Guid.NewGuid().ToString("N")); var path = Path.Combine(directory, "cooldown.json");
        try
        {
            Directory.CreateDirectory(directory);
            using (new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose))
            {
                var result = new ShareRewardCultivationCooldownFileStore(path, new FileSystemLedgerStorage()).RecordBusinessRejection(Now);
                Assert.False(result.Accepted); Assert.Equal("share-cooldown-lock-busy", result.Reason); Assert.Null(result.Cooldown); Assert.False(File.Exists(path));
            }
            var recovered = new ShareRewardCultivationCooldownFileStore(path, new FileSystemLedgerStorage()).RecordBusinessRejection(Now); Assert.True(recovered.Accepted); Assert.True(File.Exists(path)); Assert.Null(new ShareRewardCultivationCooldownFileStore(path, new FileSystemLedgerStorage()).Read().Error);
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void Directory_target_is_invalid_never_missing_and_updates_do_not_report_success()
    {
        var directory = Path.Combine(Path.GetTempPath(), "mygarden-share-cd-dir-" + Guid.NewGuid().ToString("N")); var path = Path.Combine(directory, "cooldown.json");
        try
        {
            Directory.CreateDirectory(path);
            var store = new ShareRewardCultivationCooldownFileStore(path, new FileSystemLedgerStorage());
            var read = store.Read();
            Assert.Equal(ShareRewardCooldownFileStatus.Invalid, read.Status); Assert.Equal("share-cooldown-read-failed", read.Error); Assert.Null(read.Cooldown);
            Assert.False(store.RecordBusinessRejection(Now).Accepted);
            Assert.False(store.RecordAuthoritativeSuccess().Accepted);
            Assert.Throws<IOException>(() => store.Write(ShareRewardCultivationCooldown.Empty));
            Assert.True(Directory.Exists(path));
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void Unreadable_existing_file_is_invalid_and_failed_update_leaves_bytes_unchanged()
    {
        var directory = Path.Combine(Path.GetTempPath(), "mygarden-share-cd-locked-" + Guid.NewGuid().ToString("N")); var path = Path.Combine(directory, "cooldown.json");
        try
        {
            var store = new ShareRewardCultivationCooldownFileStore(path, new FileSystemLedgerStorage());
            Assert.True(store.RecordBusinessRejection(Now).Accepted);
            var bytes = File.ReadAllBytes(path);
            using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                Assert.Equal(ShareRewardCooldownFileStatus.Invalid, store.Read().Status);
                Assert.False(store.RecordBusinessRejection(Now + 1).Accepted);
                Assert.False(store.RecordAuthoritativeSuccess().Accepted);
            }
            Assert.Equal(bytes, File.ReadAllBytes(path));
            Assert.Equal(ShareRewardCooldownFileStatus.Valid, store.Read().Status);
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
    }
}
