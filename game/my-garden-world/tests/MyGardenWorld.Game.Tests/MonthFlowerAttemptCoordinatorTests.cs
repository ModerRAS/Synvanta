using MyGardenWorld.Game.VipTiming;
using MyGardenWorld.Rules.VipTiming;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;

public sealed class MonthFlowerAttemptCoordinatorTests
{
    private static string TempDir() => Path.Combine(Path.GetTempPath(), "mygarden-monthflower-coordinator-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void Reserve_through_settlement_and_roll_persists_each_step_and_blocks_second_reserve_across_instances()
    {
        var directory = TempDir(); var path = Path.Combine(directory, "attempts.json");
        try
        {
            var coordinator = new MonthFlowerAttemptCoordinator(new MonthFlowerAttemptFileStore(path, new FileSystemLedgerStorage()));
            var reserved = coordinator.Reserve(71); Assert.Equal(MonthFlowerAttemptCoordinatorStatus.Applied, reserved.Status); Assert.Equal("month-flower-attempt-reserved-in-memory", reserved.Reason); Assert.Equal(1, reserved.State!.AttemptsThisCycle); Assert.Equal(71, reserved.State.PendingFlowerId);
            var restarted = new MonthFlowerAttemptCoordinator(new MonthFlowerAttemptFileStore(path, new FileSystemLedgerStorage()));
            var second = restarted.Reserve(72); Assert.Equal(MonthFlowerAttemptCoordinatorStatus.Rejected, second.Status); Assert.Equal("month-flower-attempt-pending-blocks", second.Reason); Assert.Equal(reserved.State, second.State);
            Assert.Equal("month-flower-attempt-pending-prevents-roll", restarted.RollToNextCycle().Reason);
            var flight = restarted.MarkInFlight(); Assert.Equal(MonthFlowerAttemptCoordinatorStatus.Applied, flight.Status); Assert.Equal(MonthFlowerAttemptRules.MarkInFlight(reserved.State).State, flight.State);
            var confirmed = restarted.Settle(MonthFlowerAttemptOutcome.Confirmed); Assert.Equal(MonthFlowerAttemptCoordinatorStatus.Applied, confirmed.Status); Assert.Equal(71, confirmed.State!.ConfirmedFlowerId); Assert.Null(confirmed.State.PendingFlowerId);
            Assert.Equal("month-flower-attempt-cycle-limit", new MonthFlowerAttemptCoordinator(new MonthFlowerAttemptFileStore(path, new FileSystemLedgerStorage())).Reserve(72).Reason);
            var rolled = restarted.RollToNextCycle(); Assert.Equal(MonthFlowerAttemptCoordinatorStatus.Applied, rolled.Status); Assert.Equal(MonthFlowerAttemptRules.Empty, rolled.State);
            Assert.Equal(MonthFlowerAttemptCoordinatorStatus.Applied, restarted.Reserve(72).Status); Assert.True(PersistentLockReleasedProbe.IsReleased(path)); Assert.Empty(Directory.GetFiles(directory, "*.tmp"));
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void Unknown_settlement_stays_blocking_after_restart_until_explicitly_recognized_only_by_external_policy()
    {
        var directory = TempDir(); var path = Path.Combine(directory, "attempts.json");
        try
        {
            var coordinator = new MonthFlowerAttemptCoordinator(new MonthFlowerAttemptFileStore(path, new FileSystemLedgerStorage()));
            Assert.Equal(MonthFlowerAttemptCoordinatorStatus.Applied, coordinator.Reserve(81).Status); Assert.Equal(MonthFlowerAttemptCoordinatorStatus.Applied, coordinator.MarkInFlight().Status);
            var unknown = coordinator.Settle(MonthFlowerAttemptOutcome.Unknown); Assert.Equal(MonthFlowerAttemptCoordinatorStatus.Applied, unknown.Status); Assert.Equal(MonthFlowerPendingPhase.Unknown, unknown.State!.PendingPhase);
            var restarted = new MonthFlowerAttemptCoordinator(new MonthFlowerAttemptFileStore(path, new FileSystemLedgerStorage()));
            foreach (var result in new[] { restarted.Reserve(82), restarted.MarkInFlight(), restarted.Settle(MonthFlowerAttemptOutcome.Confirmed), restarted.Settle(MonthFlowerAttemptOutcome.BusinessRejected), restarted.RollToNextCycle() })
            { Assert.Equal(MonthFlowerAttemptCoordinatorStatus.Rejected, result.Status); Assert.Equal(unknown.State, result.State); }
            var reopened = new MonthFlowerAttemptFileStore(path, new FileSystemLedgerStorage()).Read(); Assert.Equal(MonthFlowerAttemptFileStatus.Valid, reopened.Status); Assert.Equal(unknown.State, reopened.State);
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void Invalid_file_or_busy_lease_is_unavailable_without_overwrite_and_invalid_transition_does_not_break_stored_state()
    {
        var directory = TempDir(); var path = Path.Combine(directory, "attempts.json");
        try
        {
            Directory.CreateDirectory(directory); var unsupported = "{\"version\":2,\"attemptsThisCycle\":0,\"confirmedFlowerId\":null,\"pendingFlowerId\":null,\"pendingPhase\":0}"; File.WriteAllText(path, unsupported);
            var store = new MonthFlowerAttemptFileStore(path, new FileSystemLedgerStorage()); var coordinator = new MonthFlowerAttemptCoordinator(store);
            var broken = coordinator.Reserve(91); Assert.Equal(MonthFlowerAttemptCoordinatorStatus.Unavailable, broken.Status); Assert.Equal("month-flower-attempt-version-unsupported", broken.Reason); Assert.Null(broken.State); Assert.Equal(unsupported, File.ReadAllText(path));
            File.Delete(path); Assert.Equal("month-flower-attempt-flower-invalid", coordinator.Reserve(0).Reason); Assert.Equal(MonthFlowerAttemptFileStatus.Missing, store.Read().Status);
            var invalidOutcome = coordinator.Settle((MonthFlowerAttemptOutcome)99); Assert.Equal(MonthFlowerAttemptCoordinatorStatus.Rejected, invalidOutcome.Status); Assert.Null(invalidOutcome.State!.ConfirmedFlowerId);
            using (var lease = store.TryAcquireExclusiveLease(out _))
            {
                Assert.NotNull(lease); var busy = new MonthFlowerAttemptCoordinator(new MonthFlowerAttemptFileStore(path, new FileSystemLedgerStorage())).Reserve(92); Assert.Equal(MonthFlowerAttemptCoordinatorStatus.Unavailable, busy.Status); Assert.Equal("month-flower-attempt-lock-busy", busy.Reason); Assert.Null(busy.State);
            }
            Assert.Equal(MonthFlowerAttemptCoordinatorStatus.Applied, new MonthFlowerAttemptCoordinator(store).Reserve(93).Status); Assert.True(PersistentLockReleasedProbe.IsReleased(path));
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void Coordinator_uses_substitute_store_port_and_maps_busy_lease_and_write_failure()
    {
        var store = new InMemoryMonthFlowerAttemptStore();
        var coordinator = new MonthFlowerAttemptCoordinator(store);
        var reserved = coordinator.Reserve(71);
        Assert.Equal(MonthFlowerAttemptCoordinatorStatus.Applied, reserved.Status);
        Assert.Equal(71, reserved.State!.PendingFlowerId);
        using (store.TryAcquireExclusiveLease(out _))
        {
            var busy = new MonthFlowerAttemptCoordinator(store).Reserve(72);
            Assert.Equal(MonthFlowerAttemptCoordinatorStatus.Unavailable, busy.Status);
            Assert.Equal("month-flower-attempt-lock-busy", busy.Reason);
        }
        var failing = new InMemoryMonthFlowerAttemptStore { FailWrites = true };
        var failed = new MonthFlowerAttemptCoordinator(failing).Reserve(71);
        Assert.Equal(MonthFlowerAttemptCoordinatorStatus.PersistenceFailed, failed.Status);
        Assert.Equal("month-flower-attempt-persist-failed", failed.Reason);
    }

    private sealed class InMemoryMonthFlowerAttemptStore : IMonthFlowerAttemptStore
    {
        private MonthFlowerAttemptState? _state;
        private bool _leaseHeld;
        public bool FailWrites { get; set; }

        public MonthFlowerAttemptFileRead Read() => _state is null
            ? new(MonthFlowerAttemptFileStatus.Missing, null, null)
            : new(MonthFlowerAttemptFileStatus.Valid, _state, null);

        public void Write(MonthFlowerAttemptState state)
        {
            if (FailWrites) throw new IOException("in-memory substitute write failure");
            _state = state;
        }

        public ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage)
        {
            if (_leaseHeld) { errorMessage = "month-flower-attempt-lock-busy"; return null; }
            _leaseHeld = true; errorMessage = null;
            return new SubstituteLease(() => _leaseHeld = false);
        }

        private sealed class SubstituteLease(Action release) : ILedgerLease
        {
            private Action? _release = release;
            public void Dispose() => Interlocked.Exchange(ref _release, null)?.Invoke();
        }
    }
}
