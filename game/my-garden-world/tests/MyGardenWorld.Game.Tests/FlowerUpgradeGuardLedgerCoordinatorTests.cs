using MyGardenWorld.Game.FlowerUpgrade;
using MyGardenWorld.Rules.FlowerUpgrade;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;

public sealed class FlowerUpgradeGuardLedgerCoordinatorTests
{
    private static readonly TimeZoneInfo Utc8 = TimeZoneInfo.CreateCustomTimeZone("coordinator-utc8", TimeSpan.FromHours(8), "UTC+8", "UTC+8");
    private static readonly long T0 = DateTimeOffset.Parse("2026-12-31T03:30:00Z", System.Globalization.CultureInfo.InvariantCulture).ToUnixTimeMilliseconds();
    private static readonly long NextLocalDay = DateTimeOffset.Parse("2026-12-31T16:00:01Z", System.Globalization.CultureInfo.InvariantCulture).ToUnixTimeMilliseconds();
    private static readonly FlowerUpgradeCostRow Cost = new(23001, 1, 80, 22001, 1);
    private static FlowerUpgradeGuardLedgerCoordinator Coordinator(string path) => new(new FlowerUpgradeGuardLedgerFileStore(path, new FileSystemLedgerStorage()));

    [Fact]
    public void Reservation_inflight_and_settlement_survive_new_coordinators_and_block_next_reservation_until_new_local_day()
    {
        var directory = Path.Combine(Path.GetTempPath(), "mygarden-flower-coord-" + Guid.NewGuid().ToString("N")); var path = Path.Combine(directory, "nested", "ledger.json");
        try
        {
            var c1 = Coordinator(path);
            var missing = c1.Read(T0, Utc8); Assert.True(missing.Accepted); Assert.Equal("flower-upgrade-ledger-empty-day", missing.Reason); Assert.Equal(0, missing.State!.AttemptsToday); Assert.False(File.Exists(path));
            var reserved = c1.Reserve(T0, Utc8, Cost); Assert.True(reserved.Accepted); Assert.Equal("flower-upgrade-ledger-attempt-reserved", reserved.Reason); Assert.Equal(1, reserved.State!.AttemptsToday); Assert.Equal(80, reserved.State.GoldSpentToday); Assert.True(File.Exists(path));
            var c2 = Coordinator(path);
            var blocked = c2.Reserve(T0 + 1, Utc8, Cost); Assert.False(blocked.Accepted); Assert.Equal("flower-upgrade-ledger-pending-blocks", blocked.Reason); Assert.Equal(1, blocked.State!.AttemptsToday);
            var flight = c2.MarkInFlight(T0 + 2, Utc8); Assert.True(flight.Accepted); Assert.Equal("flower-upgrade-ledger-in-flight", flight.Reason); Assert.Equal(FlowerUpgradeLedgerPhase.InFlight, flight.State!.Pending!.Phase);
            var c3 = Coordinator(path);
            var unknown = c3.Settle(FlowerUpgradeLedgerPhase.Unknown, T0 + 3, Utc8); Assert.True(unknown.Accepted); Assert.Equal(FlowerUpgradeLedgerPhase.Unknown, unknown.State!.Pending!.Phase);
            Assert.False(Coordinator(path).Reserve(T0 + 4, Utc8, Cost).Accepted);
            var nextDay = Coordinator(path).Reserve(NextLocalDay, Utc8, Cost); Assert.True(nextDay.Accepted); Assert.Equal("flower-upgrade-ledger-attempt-reserved", nextDay.Reason); Assert.Equal("2027-01-01", nextDay.State!.DayKey); Assert.Equal(1, nextDay.State.AttemptsToday); Assert.Equal(80, nextDay.State.GoldSpentToday); Assert.Equal(FlowerUpgradeLedgerPhase.Pending, nextDay.State.Pending!.Phase);
            var nextDayFlight = Coordinator(path).MarkInFlight(NextLocalDay + 1, Utc8); Assert.True(nextDayFlight.Accepted); Assert.Equal(FlowerUpgradeLedgerPhase.InFlight, nextDayFlight.State!.Pending!.Phase);
            Assert.False(Coordinator(path).MarkInFlight(NextLocalDay + 2, Utc8).Accepted);
            var settled = Coordinator(path).Settle(FlowerUpgradeLedgerPhase.Confirmed, NextLocalDay + 3, Utc8); Assert.True(settled.Accepted); Assert.Equal(FlowerUpgradeLedgerPhase.Confirmed, settled.State!.Pending!.Phase);
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void Invalid_file_is_never_overwritten_and_reads_or_lifecycle_operations_report_the_parser_error()
    {
        var directory = Path.Combine(Path.GetTempPath(), "mygarden-flower-coord-bad-" + Guid.NewGuid().ToString("N")); var path = Path.Combine(directory, "ledger.json");
        try
        {
            Directory.CreateDirectory(directory); File.WriteAllText(path, "{broken");
            var c = Coordinator(path);
            var read = c.Read(T0, Utc8); Assert.False(read.Accepted); Assert.Equal("flower-upgrade-ledger-json-invalid", read.Reason); Assert.Null(read.State);
            var reserve = c.Reserve(T0, Utc8, Cost); Assert.False(reserve.Accepted); Assert.Equal("flower-upgrade-ledger-json-invalid", reserve.Reason); Assert.Null(reserve.State);
            var flight = c.MarkInFlight(T0, Utc8); Assert.False(flight.Accepted); Assert.Equal("flower-upgrade-ledger-json-invalid", flight.Reason);
            var settle = c.Settle(FlowerUpgradeLedgerPhase.Confirmed, T0, Utc8); Assert.False(settle.Accepted);
            Assert.Equal("{broken", File.ReadAllText(path));
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void Held_lease_blocks_read_and_reserve_with_lock_busy_and_release_recovers()
    {
        var directory = Path.Combine(Path.GetTempPath(), "mygarden-flower-coord-lease-" + Guid.NewGuid().ToString("N")); var path = Path.Combine(directory, "ledger.json");
        try
        {
            var store = new FlowerUpgradeGuardLedgerFileStore(path, new FileSystemLedgerStorage());
            var held = store.TryAcquireExclusiveLease(out _);
            Assert.NotNull(held);
            var c = new FlowerUpgradeGuardLedgerCoordinator(store);
            var busyRead = c.Read(T0, Utc8); Assert.False(busyRead.Accepted); Assert.Equal("flower-upgrade-ledger-lock-busy", busyRead.Reason); Assert.Null(busyRead.State);
            var busyReserve = c.Reserve(T0, Utc8, Cost); Assert.False(busyReserve.Accepted); Assert.Equal("flower-upgrade-ledger-lock-busy", busyReserve.Reason);
            Assert.False(File.Exists(path));
            held.Dispose();
            Assert.True(c.Read(T0, Utc8).Accepted);
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void Directory_target_is_reported_without_a_durable_state_and_cleans_temporary_file()
    {
        var directory = Path.Combine(Path.GetTempPath(), "mygarden-flower-coord-fail-" + Guid.NewGuid().ToString("N")); var path = Path.Combine(directory, "ledger.json");
        try
        {
            Directory.CreateDirectory(path);
            var result = Coordinator(path).Reserve(T0, Utc8, Cost);
            Assert.False(result.Accepted); Assert.Equal("flower-upgrade-ledger-file-read-failed", result.Reason); Assert.Null(result.State);
            Assert.Empty(Directory.GetFiles(directory, "*.tmp"));
            Assert.True(Directory.Exists(path));
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void in_memory_substitute_runs_read_reserve_lock_busy_and_write_failure_mapping()
    {
        var store = new InMemoryGuardLedgerStore();
        var coordinator = new FlowerUpgradeGuardLedgerCoordinator(store);
        var empty = coordinator.Read(T0, Utc8);
        Assert.True(empty.Accepted);
        Assert.Equal("flower-upgrade-ledger-empty-day", empty.Reason);
        Assert.Equal(0, empty.State!.AttemptsToday);

        var reserved = coordinator.Reserve(T0, Utc8, Cost);
        Assert.True(reserved.Accepted);
        Assert.Equal(1, reserved.State!.AttemptsToday);
        Assert.Equal(80, reserved.State!.GoldSpentToday);

        using var held = store.TryAcquireExclusiveLease(out _);
        Assert.NotNull(held);
        Assert.Equal("in-memory-lock-busy", coordinator.Reserve(T0 + 1, Utc8, Cost).Reason);
        held.Dispose();

        Assert.True(coordinator.MarkInFlight(T0 + 1, Utc8).Accepted);
        Assert.True(coordinator.Settle(FlowerUpgradeLedgerPhase.Confirmed, T0 + 1, Utc8).Accepted);
        store.ThrowOnWrite = true;
        var failed = coordinator.Reserve(T0 + 1, Utc8, Cost);
        Assert.False(failed.Accepted);
        Assert.Equal("flower-upgrade-ledger-write-failed", failed.Reason);
        Assert.Equal(1, coordinator.Read(T0, Utc8).State!.AttemptsToday);
    }

    private sealed class InMemoryGuardLedgerStore : IFlowerUpgradeGuardLedgerStore
    {
        private FlowerUpgradeGuardLedgerState? _state;
        private bool _held;
        public bool ThrowOnWrite { get; set; }
        public FlowerUpgradeLedgerFileRead Read() => _state is null
            ? new(FlowerUpgradeLedgerFileStatus.Missing, null, null)
            : new(FlowerUpgradeLedgerFileStatus.Valid, _state, null);
        public void Write(FlowerUpgradeGuardLedgerState state)
        {
            if (ThrowOnWrite) throw new IOException("in-memory write failed.");
            _state = state;
        }
        public ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage)
        {
            if (_held) { errorMessage = "in-memory-lock-busy"; return null; }
            _held = true; errorMessage = null;
            return new InMemoryLease(() => _held = false);
        }
        private sealed class InMemoryLease : ILedgerLease
        {
            private Action? _release;
            public InMemoryLease(Action release) => _release = release;
            public void Dispose() => Interlocked.Exchange(ref _release, null)?.Invoke();
        }
    }
}
