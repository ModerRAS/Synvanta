using MyGardenWorld.Game.FlowerUpgrade;
using MyGardenWorld.Rules.FlowerUpgrade;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;

public sealed class FlowerUpgradeGuardLedgerFileStoreTests
{
    private static string TempDirectory() => Path.Combine(Path.GetTempPath(), "mygarden-flower-ledger-" + Guid.NewGuid().ToString("N"));
    private static readonly TimeZoneInfo Utc8 = TimeZoneInfo.CreateCustomTimeZone("file-ledger-utc8", TimeSpan.FromHours(8), "UTC+8", "UTC+8");
    private static readonly FlowerUpgradeCostRow Cost = new(23001, 1, 80, 22001, 1);

    [Fact]
    public void Missing_is_distinct_from_empty_and_explicit_write_roundtrips_valid_state_without_leftover_temp()
    {
        var directory = TempDirectory(); var path = Path.Combine(directory, "nested", "guard-ledger.json");
        try
        {
            var store = new FlowerUpgradeGuardLedgerFileStore(path, new FileSystemLedgerStorage());
            Assert.Equal(Path.GetFullPath(path), store.FullPath);
            var missing = store.Read(); Assert.Equal(FlowerUpgradeLedgerFileStatus.Missing, missing.Status); Assert.Null(missing.State); Assert.Null(missing.Error);
            var empty = new FlowerUpgradeGuardLedgerState("2026-12-31", 0, 0, null);
            store.Write(empty);
            var loaded = store.Read(); Assert.Equal(FlowerUpgradeLedgerFileStatus.Valid, loaded.Status); Assert.Equal(empty, loaded.State); Assert.Null(loaded.Error);
            Assert.Equal(FlowerUpgradeGuardLedgerCodec.Serialize(empty), File.ReadAllText(path));
            Assert.Equal([path], Directory.GetFileSystemEntries(Path.GetDirectoryName(path)!).Where(f => !f.EndsWith(".lock", StringComparison.Ordinal)).ToArray());
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void Reservation_and_inflight_state_survive_new_store_instance_and_overwrite_from_disk()
    {
        var directory = TempDirectory(); var path = Path.Combine(directory, "ledger.json");
        try
        {
            var store = new FlowerUpgradeGuardLedgerFileStore(path, new FileSystemLedgerStorage());
            var t0 = DateTimeOffset.Parse("2026-12-31T03:30:00Z", System.Globalization.CultureInfo.InvariantCulture).ToUnixTimeMilliseconds();
            var reserved = FlowerUpgradeGuardLedgerRules.Prepare(null, t0, Utc8, Cost).State!;
            store.Write(reserved);
            var reread = new FlowerUpgradeGuardLedgerFileStore(path, new FileSystemLedgerStorage()).Read(); Assert.Equal(FlowerUpgradeLedgerFileStatus.Valid, reread.Status); Assert.Equal(reserved, reread.State);
            var flight = FlowerUpgradeGuardLedgerRules.MarkInFlight(reread.State); Assert.True(flight.Accepted); store.Write(flight.State!);
            var rereadFlight = new FlowerUpgradeGuardLedgerFileStore(path, new FileSystemLedgerStorage()).Read(); Assert.Equal(FlowerUpgradeLedgerPhase.InFlight, rereadFlight.State!.Pending!.Phase);
            var blocked = FlowerUpgradeGuardLedgerRules.Prepare(rereadFlight.State, t0, Utc8, Cost); Assert.False(blocked.Accepted);
            var confirmed = FlowerUpgradeGuardLedgerRules.Settle(rereadFlight.State, FlowerUpgradeLedgerPhase.Confirmed).State!; store.Write(confirmed);
            Assert.Equal(confirmed, new FlowerUpgradeGuardLedgerFileStore(path, new FileSystemLedgerStorage()).Read().State);
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void Corrupt_existing_file_is_reported_unchanged_until_explicit_overwrite_and_invalid_state_write_has_no_effect()
    {
        var directory = TempDirectory(); var path = Path.Combine(directory, "ledger.json");
        try
        {
            Directory.CreateDirectory(directory); File.WriteAllText(path, "{broken");
            var store = new FlowerUpgradeGuardLedgerFileStore(path, new FileSystemLedgerStorage());
            var invalid = store.Read(); Assert.Equal(FlowerUpgradeLedgerFileStatus.Invalid, invalid.Status); Assert.Null(invalid.State); Assert.Equal("flower-upgrade-ledger-json-invalid", invalid.Error);
            Assert.Equal("{broken", File.ReadAllText(path));
            Assert.Throws<ArgumentException>(() => store.Write(new FlowerUpgradeGuardLedgerState("bad", 0, 0, null)));
            Assert.Equal("{broken", File.ReadAllText(path));
            var valid = new FlowerUpgradeGuardLedgerState("2026-12-31", 1, 80, null); store.Write(valid);
            Assert.Equal(valid, store.Read().State);
            Assert.Throws<ArgumentException>(() => new FlowerUpgradeGuardLedgerFileStore("  ", new FileSystemLedgerStorage()));
            var unused = TempDirectory(); var invalidOnly = new FlowerUpgradeGuardLedgerFileStore(Path.Combine(unused, "x.json"), new FileSystemLedgerStorage());
            Assert.Throws<ArgumentException>(() => invalidOnly.Write(new FlowerUpgradeGuardLedgerState("bad", 0, 0, null))); Assert.False(Directory.Exists(unused));
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
    }
}
