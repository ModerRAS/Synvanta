using MyGardenWorld.Game.FlowerUpgrade;
using MyGardenWorld.Rules.FlowerUpgrade;
using Synvanta.Automation.Contracts.Actions;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;

public sealed class FlowerUpgradeGuardCooldownFileStoreTests
{
    private const long T0 = 1_800_000_000_000;

    [Fact]
    public void Missing_is_known_empty_and_rejection_persists_monotonic_max_until_explicit_success_clear()
    {
        var directory = Path.Combine(Path.GetTempPath(), "mygarden-flower-cooldown-" + Guid.NewGuid().ToString("N")); var path = Path.Combine(directory, "nested", "cooldown.json");
        try
        {
            var store = new FlowerUpgradeGuardCooldownFileStore(path, new FileSystemLedgerStorage());
            Assert.Equal(FlowerUpgradeCooldownFileStatus.Missing, store.Read().Status); Assert.Null(store.AsReader().Read().BlockedUntilUnixMs); Assert.False(File.Exists(path));
            var first = store.RecordBusinessRejection(T0, 300_000); Assert.True(first.Accepted); Assert.Equal(T0 + 300_000, first.Cooldown!.BlockedUntilUnixMs);
            var reopened = new FlowerUpgradeGuardCooldownFileStore(path, new FileSystemLedgerStorage());
            Assert.Equal(FlowerUpgradeCooldownFileStatus.Valid, reopened.Read().Status); Assert.Equal(T0 + 300_000, reopened.AsReader().Read().BlockedUntilUnixMs);
            Assert.True(reopened.AsReader().Read().IsBlocked(T0 + 1)); Assert.False(reopened.AsReader().Read().IsBlocked(T0 + 300_000));
            var second = reopened.RecordBusinessRejection(T0 + 1_000, 100_000); Assert.True(second.Accepted); Assert.Equal(T0 + 300_000, second.Cooldown!.BlockedUntilUnixMs);
            var zero = reopened.RecordBusinessRejection(T0 + 2_000, 0); Assert.True(zero.Accepted); Assert.Equal("flower-upgrade-cooldown-unchanged", zero.Reason); Assert.Equal(T0 + 300_000, zero.Cooldown!.BlockedUntilUnixMs);
            var cleared = new FlowerUpgradeGuardCooldownFileStore(path, new FileSystemLedgerStorage()).RecordAuthoritativeSuccess(); Assert.True(cleared.Accepted); Assert.Equal("flower-upgrade-cooldown-cleared", cleared.Reason); Assert.Null(cleared.Cooldown!.BlockedUntilUnixMs);
            Assert.Null(new FlowerUpgradeGuardCooldownFileStore(path, new FileSystemLedgerStorage()).AsReader().Read().BlockedUntilUnixMs);
            Assert.True(new FlowerUpgradeGuardCooldownFileStore(path, new FileSystemLedgerStorage()).RecordAuthoritativeSuccess().Reason == "flower-upgrade-cooldown-unchanged");
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void Strict_json_reader_rejects_corruption_and_invalid_writes_do_not_touch_files()
    {
        var directory = Path.Combine(Path.GetTempPath(), "mygarden-flower-cooldown-bad-" + Guid.NewGuid().ToString("N")); var path = Path.Combine(directory, "cooldown.json");
        try
        {
            Directory.CreateDirectory(directory); File.WriteAllText(path, "{\"version\":1,\"blockedUntilUnixMs\":true}");
            var store = new FlowerUpgradeGuardCooldownFileStore(path, new FileSystemLedgerStorage());
            Assert.Equal(FlowerUpgradeCooldownFileStatus.Invalid, store.Read().Status); Assert.Throws<InvalidOperationException>(() => store.AsReader().Read());
            Assert.False(store.RecordBusinessRejection(T0, 300_000).Accepted); Assert.False(store.RecordAuthoritativeSuccess().Accepted); Assert.Equal("{\"version\":1,\"blockedUntilUnixMs\":true}", File.ReadAllText(path));
            Assert.Throws<ArgumentException>(() => store.Write(new FlowerUpgradeRejectionCooldown(0))); Assert.Throws<ArgumentException>(() => store.Write(new FlowerUpgradeRejectionCooldown(-1)));
            Assert.Equal("{\"version\":1,\"blockedUntilUnixMs\":true}", File.ReadAllText(path));
            var missingDir = Path.Combine(directory, "new"); var fresh = new FlowerUpgradeGuardCooldownFileStore(Path.Combine(missingDir, "cooldown.json"), new FileSystemLedgerStorage());
            Assert.Throws<ArgumentException>(() => fresh.Write(new FlowerUpgradeRejectionCooldown(-5))); Assert.False(Directory.Exists(missingDir));
            Assert.False(fresh.RecordBusinessRejection(0, 100).Accepted); Assert.False(fresh.RecordBusinessRejection(T0, -1).Accepted); Assert.False(File.Exists(fresh.FullPath));
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void Directory_target_is_invalid_never_empty_and_updates_do_not_report_success()
    {
        var directory = Path.Combine(Path.GetTempPath(), "mygarden-flower-cooldown-dir-" + Guid.NewGuid().ToString("N")); var path = Path.Combine(directory, "cooldown.json");
        try
        {
            Directory.CreateDirectory(path);
            var store = new FlowerUpgradeGuardCooldownFileStore(path, new FileSystemLedgerStorage());
            var read = store.Read();
            Assert.Equal(FlowerUpgradeCooldownFileStatus.Invalid, read.Status); Assert.Equal("flower-upgrade-cooldown-read-failed", read.Error); Assert.Null(read.Cooldown);
            Assert.Throws<InvalidOperationException>(() => store.AsReader().Read());
            var recorded = store.RecordBusinessRejection(T0, 300_000);
            Assert.False(recorded.Accepted); Assert.Equal("flower-upgrade-cooldown-read-failed", recorded.Reason); Assert.Null(recorded.Cooldown);
            Assert.False(store.RecordAuthoritativeSuccess().Accepted);
            Assert.True(Directory.Exists(path));
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void Write_to_directory_target_throws_and_recorded_write_is_verified_on_disk()
    {
        var directory = Path.Combine(Path.GetTempPath(), "mygarden-flower-cooldown-write-" + Guid.NewGuid().ToString("N")); var path = Path.Combine(directory, "cooldown.json");
        try
        {
            Directory.CreateDirectory(path);
            var store = new FlowerUpgradeGuardCooldownFileStore(path, new FileSystemLedgerStorage());
            Assert.Throws<IOException>(() => store.Write(new FlowerUpgradeRejectionCooldown(T0 + 300_000)));
            Directory.Delete(path);
            var recorded = store.RecordBusinessRejection(T0, 300_000);
            Assert.True(recorded.Accepted); Assert.Equal(T0 + 300_000, recorded.Cooldown!.BlockedUntilUnixMs);
            var reopened = new FlowerUpgradeGuardCooldownFileStore(path, new FileSystemLedgerStorage());
            Assert.Equal(FlowerUpgradeCooldownFileStatus.Valid, reopened.Read().Status);
            Assert.Equal(T0 + 300_000, reopened.Read().Cooldown!.BlockedUntilUnixMs);
            Assert.Equal("{" + "\"version\":1,\"blockedUntilUnixMs\":" + (T0 + 300_000) + "}", File.ReadAllText(path));
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void Held_os_lease_makes_cooldown_reader_throw_then_release_allows_read()
    {
        var directory = Path.Combine(Path.GetTempPath(), "mygarden-flower-cooldown-read-lock-" + Guid.NewGuid().ToString("N")); var path = Path.Combine(directory, "cooldown.json");
        try
        {
            Directory.CreateDirectory(directory);
            Assert.True(new FlowerUpgradeGuardCooldownFileStore(path, new FileSystemLedgerStorage()).RecordBusinessRejection(T0, 300_000).Accepted);
            using (var held = new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose))
            {
                var ex = Assert.Throws<InvalidOperationException>(() => new FlowerUpgradeGuardCooldownFileStore(path, new FileSystemLedgerStorage()).AsReader().Read());
                Assert.Equal("flower-upgrade-cooldown-lock-busy", ex.Message);
            }
            Assert.Equal(T0 + 300_000, new FlowerUpgradeGuardCooldownFileStore(path, new FileSystemLedgerStorage()).AsReader().Read().BlockedUntilUnixMs);
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void Held_os_lease_makes_explicit_cooldown_recording_fail_without_touching_or_creating_target()
    {
        var directory = Path.Combine(Path.GetTempPath(), "mygarden-flower-cooldown-lock-" + Guid.NewGuid().ToString("N")); var path = Path.Combine(directory, "cooldown.json");
        try
        {
            Directory.CreateDirectory(directory);
            using (var held = new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose))
            {
                var result = new FlowerUpgradeGuardCooldownFileStore(path, new FileSystemLedgerStorage()).RecordBusinessRejection(T0, 300_000);
                Assert.False(result.Accepted); Assert.Equal("flower-upgrade-cooldown-lock-busy", result.Reason); Assert.Null(result.Cooldown); Assert.False(File.Exists(path));
            }
            Assert.True(new FlowerUpgradeGuardCooldownFileStore(path, new FileSystemLedgerStorage()).RecordBusinessRejection(T0, 300_000).Accepted); Assert.True(File.Exists(path));
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void Unreadable_existing_file_is_invalid_and_failed_updates_leave_bytes_unchanged()
    {
        var directory = Path.Combine(Path.GetTempPath(), "mygarden-flower-cooldown-unreadable-" + Guid.NewGuid().ToString("N")); var path = Path.Combine(directory, "cooldown.json");
        try
        {
            var store = new FlowerUpgradeGuardCooldownFileStore(path, new FileSystemLedgerStorage());
            Assert.True(store.RecordBusinessRejection(T0, 300_000).Accepted);
            var bytes = File.ReadAllBytes(path);
            using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                Assert.Equal(FlowerUpgradeCooldownFileStatus.Invalid, store.Read().Status);
                Assert.False(store.RecordBusinessRejection(T0 + 1, 100).Accepted);
                Assert.False(store.RecordAuthoritativeSuccess().Accepted);
            }
            Assert.Equal(bytes, File.ReadAllBytes(path));
            Assert.Equal(T0 + 300_000, store.Read().Cooldown!.BlockedUntilUnixMs);
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
    }
}
