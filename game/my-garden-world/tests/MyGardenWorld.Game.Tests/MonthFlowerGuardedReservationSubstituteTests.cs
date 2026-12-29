using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Game.VipTiming;
using MyGardenWorld.Rules.VipTiming;

namespace MyGardenWorld.Game.Tests;

/// <summary>Substitute-driven tests for <see cref="MonthFlowerGuardedReservation"/>: the guarded
/// reservation depends only on <see cref="IMonthFlowerAttemptStore"/>, so an in-memory store can
/// drive the busy / invalid-read / write-failure / verify-mismatch mappings without files.</summary>
public sealed class MonthFlowerGuardedReservationSubstituteTests
{
    private static MonthFlowerPurchaseEvidence Ready() => new(true, 401, 168, VipFactState.Yes, VipFactState.Yes, 0, VipFactState.Yes, 168, 0, MonthFlowerLedgerStatus.Clean);

    private sealed class SubstituteLease : ILedgerLease
    {
        public void Dispose() { }
    }

    private sealed class SubstituteMonthFlowerAttemptStore : IMonthFlowerAttemptStore
    {
        private MonthFlowerAttemptState? _state;

        public bool Busy { get; set; }
        public bool InvalidRead { get; set; }
        public bool FailWrites { get; set; }
        public bool NoPersist { get; set; }

        public MonthFlowerAttemptFileRead Read()
        {
            if (InvalidRead) return new(MonthFlowerAttemptFileStatus.Invalid, null, "month-flower-attempt-file-invalid");
            return _state is null ? new(MonthFlowerAttemptFileStatus.Missing, null, null) : new(MonthFlowerAttemptFileStatus.Valid, _state, null);
        }

        public void Write(MonthFlowerAttemptState state)
        {
            if (FailWrites) throw new IOException("Substitute write failed.");
            if (!NoPersist) _state = state;
        }

        public ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage)
        {
            if (Busy)
            {
                errorMessage = "month-flower-attempt-lock-busy";
                return null;
            }
            errorMessage = null;
            return new SubstituteLease();
        }
    }

    [Fact]
    public void Substitute_reserves_one_pending_attempt_and_reads_it_back()
    {
        var store = new SubstituteMonthFlowerAttemptStore();
        var result = MonthFlowerGuardedReservation.Reserve(new(true, 168, 401), Ready(), store);
        Assert.Equal(MonthFlowerReservationStatus.Reserved, result.Status);
        Assert.Equal("month-flower-attempt-reserved-in-memory", result.Reason);
        Assert.Equal(1, result.State!.AttemptsThisCycle);
        Assert.Equal(401, result.State.PendingFlowerId);
        Assert.Equal(MonthFlowerPendingPhase.Pending, result.State.PendingPhase);
        Assert.Equal(result.State, store.Read().State);
    }

    [Fact]
    public void Substitute_busy_lease_is_unavailable_with_lock_busy_reason()
    {
        var store = new SubstituteMonthFlowerAttemptStore { Busy = true };
        var result = MonthFlowerGuardedReservation.Reserve(new(true, 168, 401), Ready(), store);
        Assert.Equal(MonthFlowerReservationStatus.Unavailable, result.Status);
        Assert.Equal("month-flower-attempt-lock-busy", result.Reason);
        Assert.Null(result.State);
        Assert.Equal(MonthFlowerAttemptFileStatus.Missing, store.Read().Status);
    }

    [Fact]
    public void Substitute_invalid_read_is_unavailable_and_does_not_write()
    {
        var store = new SubstituteMonthFlowerAttemptStore { InvalidRead = true };
        var result = MonthFlowerGuardedReservation.Reserve(new(true, 168, 401), Ready(), store);
        Assert.Equal(MonthFlowerReservationStatus.Unavailable, result.Status);
        Assert.Equal("month-flower-attempt-file-invalid", result.Reason);
        Assert.Null(result.State);
    }

    [Fact]
    public void Substitute_write_failure_is_persistence_failed()
    {
        var store = new SubstituteMonthFlowerAttemptStore { FailWrites = true };
        var result = MonthFlowerGuardedReservation.Reserve(new(true, 168, 401), Ready(), store);
        Assert.Equal(MonthFlowerReservationStatus.PersistenceFailed, result.Status);
        Assert.Equal("month-flower-attempt-persist-failed", result.Reason);
    }

    [Fact]
    public void Substitute_unverified_write_is_persistence_unverified()
    {
        var store = new SubstituteMonthFlowerAttemptStore { NoPersist = true };
        var result = MonthFlowerGuardedReservation.Reserve(new(true, 168, 401), Ready(), store);
        Assert.Equal(MonthFlowerReservationStatus.PersistenceUnverified, result.Status);
        Assert.Equal("month-flower-attempt-persist-unverified", result.Reason);
    }

    [Fact]
    public void Null_store_is_unavailable_store_missing()
    {
        var result = MonthFlowerGuardedReservation.Reserve(new(true, 168, 401), Ready(), null);
        Assert.Equal(MonthFlowerReservationStatus.Unavailable, result.Status);
        Assert.Equal("month-flower-attempt-store-missing", result.Reason);
    }
}