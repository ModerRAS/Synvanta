using MyGardenWorld.Game.PalaceOrders;
using MyGardenWorld.Game.Pearl;
using MyGardenWorld.Game.WeeklyRewards;
using MyGardenWorld.Rules.PalaceOrders;
using MyGardenWorld.Rules.Pearl;
using MyGardenWorld.Rules.WeeklyRewards;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;

/// <summary>In-memory interface stubs proving the coordinators/preflight depend only on the narrow
/// store ports (no file, path or concrete FileStore involved).</summary>
public sealed class PalaceOrdersStoreStubTests
{
    private sealed class StubLease : ILedgerLease
    {
        private Action? _release;
        public StubLease(Action release) => _release = release;
        public void Dispose() => Interlocked.Exchange(ref _release, null)?.Invoke();
    }

    private sealed class ReservationStub : IPalaceOrderReservationStore
    {
        private PalaceInventoryReservation? _reservation;
        private bool _leaseHeld;
        public bool FailWrites { get; set; }
        public PalaceOrderReservationFileRead Read() => _reservation is null
            ? new(PalaceOrderReservationFileStatus.Missing, null, null)
            : new(PalaceOrderReservationFileStatus.Valid, _reservation, null);
        public void Write(PalaceInventoryReservation? reservation)
        {
            if (FailWrites) throw new IOException("stub write failed.");
            _reservation = reservation;
        }
        public ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage)
        {
            if (_leaseHeld) { errorMessage = "stub-lock-busy"; return null; }
            _leaseHeld = true; errorMessage = null;
            return new StubLease(() => _leaseHeld = false);
        }
    }

    private sealed class PearlHireStub : IPearlHireAttemptStore
    {
        private PearlHireAttemptLedger? _ledger;
        private bool _leaseHeld;
        public PearlHireAttemptFileRead Read() => _ledger is null
            ? new(PearlHireAttemptFileStatus.Missing, null, null)
            : new(PearlHireAttemptFileStatus.Valid, _ledger, null);
        public void Write(PearlHireAttemptLedger ledger) => _ledger = ledger;
        public ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage)
        {
            if (_leaseHeld) { errorMessage = "stub-lock-busy"; return null; }
            _leaseHeld = true; errorMessage = null;
            return new StubLease(() => _leaseHeld = false);
        }
    }

    private sealed class BudgetStub : IWeeklyRewardRoundBudgetStore
    {
        private WeeklyRewardRoundState? _state;
        private bool _leaseHeld;
        public WeeklyRewardRoundBudgetFileRead Read() => _state is null
            ? new(WeeklyRewardRoundBudgetFileStatus.Missing, null, null)
            : new(WeeklyRewardRoundBudgetFileStatus.Valid, _state, null);
        public void Write(WeeklyRewardRoundState state) => _state = state;
        public ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage)
        {
            if (_leaseHeld) { errorMessage = "stub-lock-busy"; return null; }
            _leaseHeld = true; errorMessage = null;
            return new StubLease(() => _leaseHeld = false);
        }
    }

    private sealed class CooldownStub : IWeeklyRewardActionCooldownStore
    {
        private WeeklyRewardActionCooldown? _cooldown;
        private bool _leaseHeld;
        public WeeklyRewardActionCooldownFileRead Read() => _cooldown is null
            ? new(WeeklyRewardActionCooldownFileStatus.Missing, null, null)
            : new(WeeklyRewardActionCooldownFileStatus.Valid, _cooldown, null);
        public void Write(WeeklyRewardActionCooldown cooldown) => _cooldown = cooldown;
        public ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage)
        {
            if (_leaseHeld) { errorMessage = "stub-lock-busy"; return null; }
            _leaseHeld = true; errorMessage = null;
            return new StubLease(() => _leaseHeld = false);
        }
    }

    private static WeeklyRewardActionIdentity WeeklyIdentity() => new(WeeklyRewardActionKind.WeeklyActivity, "account-A", WeeklyTaskId: 30260001, BusinessWeekKey: "week-1");
    private static WeeklyActivityRewardEvidence WeeklyEvidence() => new(30260001, 100, 150, WeeklyRewardFact.Yes, WeeklyRewardFact.Yes, WeeklyRewardFact.No, false);

    [Fact]
    public void Reservation_coordinator_runs_through_in_memory_store_only()
    {
        var store = new ReservationStub();
        Assert.Equal(PalaceOrderReservationCoordinator.CoordinatorOutcome.Applied,
            PalaceOrderReservationCoordinator.Reserve(store, 9, 3, 10, 7));
        var evaluation = PalaceOrderReservationCoordinator.Evaluate(store, 9, 3, 10, 7);
        Assert.False(evaluation.StoreUnavailable);
        Assert.True(evaluation.Intact);
        Assert.Equal(7L, evaluation.AvailableForOtherUse);
    }

    [Fact]
    public void Reservation_busy_lease_and_write_failure_map_to_unavailable()
    {
        var store = new ReservationStub();
        using (store.TryAcquireExclusiveLease(out _))
        {
            Assert.Equal(PalaceOrderReservationCoordinator.CoordinatorOutcome.Unavailable,
                PalaceOrderReservationCoordinator.Reserve(store, 9, 3, 10, 7));
            Assert.True(PalaceOrderReservationCoordinator.Evaluate(store, 9, 3, 10, 7).StoreUnavailable);
        }
        store.FailWrites = true;
        Assert.Equal(PalaceOrderReservationCoordinator.CoordinatorOutcome.Unavailable,
            PalaceOrderReservationCoordinator.Reserve(store, 9, 3, 10, 7));
    }

    [Fact]
    public void Pearl_hire_coordinator_runs_through_in_memory_store_only()
    {
        var store = new PearlHireStub();
        Assert.Equal(PearlHireAttemptCoordinator.CoordinatorOutcome.Reserved,
            PearlHireAttemptCoordinator.Reserve(store, 1, 10, 77));
        Assert.Equal(PearlHireAttemptCoordinator.CoordinatorOutcome.AlreadyRecorded,
            PearlHireAttemptCoordinator.Reserve(store, 2, 10, 88));
        Assert.Equal(PearlHireAttemptCoordinator.CoordinatorOutcome.Attempted,
            PearlHireAttemptCoordinator.MarkAttempted(store, 1));
        using (store.TryAcquireExclusiveLease(out _))
            Assert.Equal(PearlHireAttemptCoordinator.CoordinatorOutcome.Unavailable,
                PearlHireAttemptCoordinator.Reserve(store, 3, 10, 99));
    }

    [Fact]
    public void Weekly_preflight_reads_missing_state_through_read_only_stubs()
    {
        var budget = new BudgetStub();
        var cooldown = new CooldownStub();
        var result = WeeklyRewardAdmissionFilePreflight.EvaluateWeeklyActivity(
            new(true), WeeklyEvidence(), WeeklyIdentity(), 1000, budget, cooldown);
        Assert.True(result.Evaluated);
        Assert.Null(result.Error);
        Assert.True(result.Admission!.Admissible);
    }

    [Fact]
    public void Weekly_preflight_under_lease_works_and_busy_budget_lease_fails_closed()
    {
        var budget = new BudgetStub();
        var cooldown = new CooldownStub();
        var ok = WeeklyRewardAdmissionFilePreflight.EvaluateWeeklyActivityUnderLease(
            new(true), WeeklyEvidence(), WeeklyIdentity(), 1000, budget, cooldown);
        Assert.True(ok.Evaluated);
        Assert.True(ok.Admission!.Admissible);
        using (budget.TryAcquireExclusiveLease(out _))
        {
            var busy = WeeklyRewardAdmissionFilePreflight.EvaluateWeeklyActivityUnderLease(
                new(true), WeeklyEvidence(), WeeklyIdentity(), 1000, budget, cooldown);
            Assert.False(busy.Evaluated);
            Assert.Equal("stub-lock-busy", busy.Error);
        }
    }
}
