using MyGardenWorld.Rules.SpecialOrders;

namespace MyGardenWorld.Game.SpecialOrders;

public enum SpecialOrderHandinAttemptCoordinatorStatus
{
    Applied = 0,
    Rejected = 1,
    Unavailable = 2,
    PersistenceFailed = 3,
    PersistenceUnverified = 4,
    Observed = 5,
}

public sealed record SpecialOrderHandinAttemptCoordinatorResult(
    SpecialOrderHandinAttemptCoordinatorStatus Status,
    string Reason,
    SpecialOrderHandinAttemptLedger? Ledger);

/// <summary>
/// Explicit cooperative transitions over one attempt ledger file. It only applies caller-supplied facts
/// (reserve intent, mark in flight, settle, or resolve unknown); it never sends requests, observes receipts,
/// reserves stock or decides that an outcome occurred. Lease, read, write and structural readback guard state.
/// </summary>
public sealed class SpecialOrderHandinAttemptCoordinator
{
    private readonly SpecialOrderHandinAttemptFileStore _store;

    public SpecialOrderHandinAttemptCoordinator(SpecialOrderHandinAttemptFileStore store)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
    }

    public SpecialOrderHandinAttemptCoordinatorResult Inspect()
    {
        using var lease = _store.TryAcquireExclusiveLease(out var leaseError);
        if (lease is null) return Unavailable(leaseError ?? "special-handin-attempt-file-lock-unavailable");
        var read = ReadState();
        return read.Ledger is null ? Unavailable(read.Error!) : new(SpecialOrderHandinAttemptCoordinatorStatus.Observed, "special-handin-attempt-state-observed", read.Ledger);
    }

    public SpecialOrderHandinAttemptCoordinatorResult Reserve(long attemptId, SpecialOrderKind kind, SpecialOrderFingerprint fingerprint) =>
        Execute(state => SpecialOrderHandinAttemptRules.Reserve(state, attemptId, kind, fingerprint));

    /// <summary>
    /// Under one cooperative ledger lease re-reads state, applies admission against that exact ledger and, only
    /// if eligible, reserves a new Pending attempt and persists it with structural readback. Still local intent:
    /// no stock is reserved, nothing is sent and Pending globally blocks further attempts until explicit progress.
    /// </summary>
    public SpecialOrderHandinAttemptCoordinatorResult AdmitAndReserve(
        long attemptId,
        SpecialOrderSubmissionPolicy? policy,
        SpecialOrderSubmissionEvidence? evidence,
        SpecialOrderStockFreeze? freeze,
        SpecialOrderFingerprint? currentFingerprint,
        long? observedMissingInventory,
        SpecialOrderSharedBoardFacts? boardFacts)
    {
        using var lease = _store.TryAcquireExclusiveLease(out var leaseError);
        if (lease is null) return Unavailable(leaseError ?? "special-handin-attempt-file-lock-unavailable");
        var read = ReadState();
        if (read.Ledger is null) return Unavailable(read.Error!);
        var current = read.Ledger;
        var admission = SpecialOrderHandinAdmissionRules.Evaluate(policy, evidence, freeze, currentFingerprint, observedMissingInventory, boardFacts, current);
        if (!admission.Eligible) return new(SpecialOrderHandinAttemptCoordinatorStatus.Rejected, admission.Reason, current);
        var change = SpecialOrderHandinAttemptRules.Reserve(current, attemptId, evidence!.Kind, currentFingerprint);
        if (!change.Accepted) return new(SpecialOrderHandinAttemptCoordinatorStatus.Rejected, change.Reason, current);
        return Persist(current, change);
    }

    public SpecialOrderHandinAttemptCoordinatorResult MarkInFlight(long attemptId) =>
        Execute(state => SpecialOrderHandinAttemptRules.MarkInFlight(state, attemptId));

    public SpecialOrderHandinAttemptCoordinatorResult SettleInFlight(long attemptId, SpecialOrderHandinOutcome outcome) =>
        Execute(state => SpecialOrderHandinAttemptRules.SettleInFlight(state, attemptId, outcome));

    public SpecialOrderHandinAttemptCoordinatorResult ResolveUnknown(long attemptId, SpecialOrderHandinOutcome outcome) =>
        Execute(state => SpecialOrderHandinAttemptRules.ResolveUnknown(state, attemptId, outcome));

    private SpecialOrderHandinAttemptCoordinatorResult Execute(
        Func<SpecialOrderHandinAttemptLedger, SpecialOrderHandinAttemptTransition> transition)
    {
        using var lease = _store.TryAcquireExclusiveLease(out var leaseError);
        if (lease is null) return Unavailable(leaseError ?? "special-handin-attempt-file-lock-unavailable");
        var read = ReadState();
        if (read.Ledger is null) return Unavailable(read.Error!);
        var current = read.Ledger;
        var change = transition(current);
        if (!change.Accepted) return new(SpecialOrderHandinAttemptCoordinatorStatus.Rejected, change.Reason, current);
        return Persist(current, change);
    }

    private SpecialOrderHandinAttemptCoordinatorResult Persist(SpecialOrderHandinAttemptLedger current, SpecialOrderHandinAttemptTransition change)
    {
        var next = change.State;
        if (next.Equals(current)) return new(SpecialOrderHandinAttemptCoordinatorStatus.Applied, change.Reason, current);
        try { _store.Write(next); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        { return new(SpecialOrderHandinAttemptCoordinatorStatus.PersistenceFailed, "special-handin-attempt-persist-failed", null); }
        var verify = _store.Read();
        if (verify.Status != SpecialOrderHandinAttemptFileStatus.Valid || verify.Ledger is null || !verify.Ledger.Equals(next))
            return new(SpecialOrderHandinAttemptCoordinatorStatus.PersistenceUnverified, "special-handin-attempt-persist-unverified", null);
        return new(SpecialOrderHandinAttemptCoordinatorStatus.Applied, change.Reason, next);
    }

    private (SpecialOrderHandinAttemptLedger? Ledger, string? Error) ReadState()
    {
        var read = _store.Read();
        if (read.Status == SpecialOrderHandinAttemptFileStatus.Invalid) return (null, read.Error ?? "special-handin-attempt-file-invalid");
        var ledger = read.Status == SpecialOrderHandinAttemptFileStatus.Missing ? SpecialOrderHandinAttemptLedger.Empty : read.Ledger;
        if (!SpecialOrderHandinAttemptRules.IsValid(ledger)) return (null, "special-handin-attempt-state-invalid");
        return (ledger, null);
    }

    private static SpecialOrderHandinAttemptCoordinatorResult Unavailable(string reason) =>
        new(SpecialOrderHandinAttemptCoordinatorStatus.Unavailable, reason, null);
}
