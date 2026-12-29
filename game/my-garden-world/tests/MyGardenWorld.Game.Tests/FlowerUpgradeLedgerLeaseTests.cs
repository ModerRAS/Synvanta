using MyGardenWorld.Game.FlowerUpgrade;
using MyGardenWorld.Rules.FlowerUpgrade;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;

public sealed class FlowerUpgradeLedgerLeaseTests
{
    private static readonly TimeZoneInfo Utc8 = TimeZoneInfo.CreateCustomTimeZone("lease-utc8", TimeSpan.FromHours(8), "UTC+8", "UTC+8");
    private static readonly long T0 = DateTimeOffset.Parse("2026-12-31T03:30:00Z", System.Globalization.CultureInfo.InvariantCulture).ToUnixTimeMilliseconds();
    private static readonly FlowerUpgradeCostRow Cost = new(23001, 1, 80, 22001, 1);
    private static readonly string[] RejectedReasons = ["flower-upgrade-ledger-lock-busy", "flower-upgrade-ledger-pending-blocks"];

    [Fact]
    public void Held_lease_rejects_other_store_and_coordinator_without_writing_then_release_allows_reservation()
    {
        var directory = Path.Combine(Path.GetTempPath(), "mygarden-flower-lease-" + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(directory, "ledger.json");
        try
        {
            var first = new FlowerUpgradeGuardLedgerFileStore(path, new FileSystemLedgerStorage());
            using (var lease = first.TryAcquireExclusiveLease(out var error))
            {
                Assert.NotNull(lease); Assert.Null(error);
                Assert.Null(first.TryAcquireExclusiveLease(out var sameStoreError)); Assert.Equal("flower-upgrade-ledger-lock-busy", sameStoreError);
                var blocked = new FlowerUpgradeGuardLedgerCoordinator(new FlowerUpgradeGuardLedgerFileStore(path, new FileSystemLedgerStorage())).Reserve(T0, Utc8, Cost);
                Assert.False(blocked.Accepted); Assert.Equal("flower-upgrade-ledger-lock-busy", blocked.Reason); Assert.Null(blocked.State); Assert.False(File.Exists(path));
            }
            Assert.True(PersistentLockReleasedProbe.IsReleased(path));
            var reserved = new FlowerUpgradeGuardLedgerCoordinator(new FlowerUpgradeGuardLedgerFileStore(path, new FileSystemLedgerStorage())).Reserve(T0, Utc8, Cost);
            Assert.True(reserved.Accepted); Assert.Equal(1, reserved.State!.AttemptsToday); Assert.True(File.Exists(path)); Assert.True(PersistentLockReleasedProbe.IsReleased(path));
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void Held_lease_rejects_coordinator_read_then_release_allows_read()
    {
        var directory = Path.Combine(Path.GetTempPath(), "mygarden-flower-lease-read-" + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(directory, "ledger.json");
        try
        {
            var first = new FlowerUpgradeGuardLedgerFileStore(path, new FileSystemLedgerStorage());
            using (var lease = first.TryAcquireExclusiveLease(out var error))
            {
                Assert.NotNull(lease); Assert.Null(error);
                var blocked = new FlowerUpgradeGuardLedgerCoordinator(new FlowerUpgradeGuardLedgerFileStore(path, new FileSystemLedgerStorage())).Read(T0, Utc8);
                Assert.False(blocked.Accepted); Assert.Equal("flower-upgrade-ledger-lock-busy", blocked.Reason); Assert.Null(blocked.State);
            }
            var read = new FlowerUpgradeGuardLedgerCoordinator(new FlowerUpgradeGuardLedgerFileStore(path, new FileSystemLedgerStorage())).Read(T0, Utc8);
            Assert.True(read.Accepted); Assert.Equal("flower-upgrade-ledger-empty-day", read.Reason);
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public async Task Concurrent_coordinators_commit_at_most_one_reservation_and_final_file_agrees()
    {
        var directory = Path.Combine(Path.GetTempPath(), "mygarden-flower-lease-race-" + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(directory, "ledger.json");
        try
        {
            using var start = new ManualResetEventSlim(false);
            var tasks = Enumerable.Range(0, 24).Select(i => Task.Run(() =>
            {
                start.Wait();
                return new FlowerUpgradeGuardLedgerCoordinator(new FlowerUpgradeGuardLedgerFileStore(path, new FileSystemLedgerStorage())).Reserve(T0 + i, Utc8, Cost);
            })).ToArray();
            start.Set();
            var results = await Task.WhenAll(tasks);
            Assert.Single(results, static r => r.Accepted);
            Assert.All(results.Where(static r => !r.Accepted), r => { Assert.Contains(r.Reason, RejectedReasons); if (r.Reason == RejectedReasons[0]) Assert.Null(r.State); else Assert.Equal(1, r.State!.AttemptsToday); });
            var read = new FlowerUpgradeGuardLedgerFileStore(path, new FileSystemLedgerStorage()).Read();
            Assert.Equal(FlowerUpgradeLedgerFileStatus.Valid, read.Status); Assert.Equal(1, read.State!.AttemptsToday); Assert.Equal(80, read.State.GoldSpentToday); Assert.Equal(FlowerUpgradeLedgerPhase.Pending, read.State.Pending!.Phase);
            Assert.True(PersistentLockReleasedProbe.IsReleased(path));
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
    }
}
