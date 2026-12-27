using MyGardenWorld.Rules.CyclicStory;

namespace MyGardenWorld.Game.CyclicStory;

public enum CyclicNoteAttemptCoordinatorStatus
{
    Applied = 0,
    Rejected = 1,
    Unavailable = 2,
    PersistenceFailed = 3,
    PersistenceUnverified = 4,
    Observed = 5,
}

public sealed record CyclicNoteAttemptCoordinatorResult(
    CyclicNoteAttemptCoordinatorStatus Status,
    string Reason,
    CyclicNoteAttemptLedger? Ledger);

/// <summary>
/// Explicit local cooperative transitions over one cyclic-note attempt ledger file. Caller supplies all facts;
/// this never calls enter/recvTaskRwd, performs natural completion, observes recvMap or rewards, changes periods
/// or sends. Lease, write and structural readback verify local state only.
/// </summary>
public sealed class CyclicNoteAttemptCoordinator
{
    private readonly CyclicNoteAttemptFileStore _store;

    public CyclicNoteAttemptCoordinator(CyclicNoteAttemptFileStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
    }

    public CyclicNoteAttemptCoordinatorResult Inspect()
    {
        using var lease = _store.TryAcquireExclusiveLease(out var leaseError);
        if (lease is null) return Unavailable(leaseError ?? "cyclic-note-attempt-file-lock-unavailable");
        var read = ReadState();
        return read.Ledger is null ? Unavailable(read.Error!) : new(CyclicNoteAttemptCoordinatorStatus.Observed, "cyclic-note-attempt-state-observed", read.Ledger);
    }

    public CyclicNoteAttemptCoordinatorResult Reserve(long attemptId, CyclicNoteAttemptKey? key) =>
        Execute(state => CyclicNoteAttemptRules.Reserve(state, attemptId, key));

    public CyclicNoteAttemptCoordinatorResult MarkInFlight(long attemptId) =>
        Execute(state => CyclicNoteAttemptRules.MarkInFlight(state, attemptId));

    public CyclicNoteAttemptCoordinatorResult SettleInFlight(long attemptId, CyclicNoteAttemptOutcome outcome) =>
        Execute(state => CyclicNoteAttemptRules.SettleInFlight(state, attemptId, outcome));

    public CyclicNoteAttemptCoordinatorResult ResolveUnknown(long attemptId, CyclicNoteAttemptOutcome outcome) =>
        Execute(state => CyclicNoteAttemptRules.ResolveUnknown(state, attemptId, outcome));

    private CyclicNoteAttemptCoordinatorResult Execute(Func<CyclicNoteAttemptLedger, CyclicNoteAttemptTransition> transition)
    {
        using var lease = _store.TryAcquireExclusiveLease(out var leaseError);
        if (lease is null) return Unavailable(leaseError ?? "cyclic-note-attempt-file-lock-unavailable");
        var read = ReadState();
        if (read.Ledger is null) return Unavailable(read.Error!);
        var current = read.Ledger;
        var change = transition(current);
        if (!change.Accepted) return new(CyclicNoteAttemptCoordinatorStatus.Rejected, change.Reason, current);
        var next = change.State;
        if (next.Equals(current)) return new(CyclicNoteAttemptCoordinatorStatus.Applied, change.Reason, current);
        try { _store.Write(next); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { return new(CyclicNoteAttemptCoordinatorStatus.PersistenceFailed, "cyclic-note-attempt-persist-failed", null); }
        var verify = _store.Read();
        if (verify.Status != CyclicNoteAttemptFileStatus.Valid || verify.Ledger is null || !verify.Ledger.Equals(next))
            return new(CyclicNoteAttemptCoordinatorStatus.PersistenceUnverified, "cyclic-note-attempt-persist-unverified", null);
        return new(CyclicNoteAttemptCoordinatorStatus.Applied, change.Reason, next);
    }

    private (CyclicNoteAttemptLedger? Ledger, string? Error) ReadState()
    {
        var read = _store.Read();
        if (read.Status == CyclicNoteAttemptFileStatus.Invalid) return (null, read.Error ?? "cyclic-note-attempt-file-invalid");
        var ledger = read.Status == CyclicNoteAttemptFileStatus.Missing ? CyclicNoteAttemptLedger.Empty : read.Ledger;
        if (!CyclicNoteAttemptRules.IsValid(ledger)) return (null, "cyclic-note-attempt-state-invalid");
        return (ledger, null);
    }

    private static CyclicNoteAttemptCoordinatorResult Unavailable(string reason) =>
        new(CyclicNoteAttemptCoordinatorStatus.Unavailable, reason, null);
}
