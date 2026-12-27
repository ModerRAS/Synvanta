using MyGardenWorld.Rules.CyclicStory;

namespace MyGardenWorld.Game.CyclicStory;

public enum CyclicStoryAttemptCoordinatorStatus
{
    Applied = 0,
    Rejected = 1,
    Unavailable = 2,
    PersistenceFailed = 3,
    PersistenceUnverified = 4,
    Observed = 5,
}

public sealed record CyclicStoryAttemptCoordinatorResult(
    CyclicStoryAttemptCoordinatorStatus Status,
    string Reason,
    CyclicStoryAttemptLedger? Ledger);

public sealed record CyclicStoryInFlightEligibilityReview(bool Eligible, string Reason, CyclicStoryAttemptLedger? Ledger);

public sealed record CyclicStoryInFlightContinuationReview(bool Eligible, string Reason, CyclicStoryAttemptLedger? Ledger);

/// <summary>
/// Explicit cooperative local transitions over one cyclic-story attempt ledger file. Only caller-supplied facts
/// are recorded; it never calls enter, marks an attempt in flight by itself, observes rewards, consumes stock,
/// enters another period, or sends recvOrderRwd. Lease, write and structural readback protect local state only.
/// </summary>
public sealed class CyclicStoryAttemptCoordinator
{
    private readonly CyclicStoryAttemptFileStore _store;

    public CyclicStoryAttemptCoordinator(CyclicStoryAttemptFileStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
    }

    public CyclicStoryAttemptCoordinatorResult Inspect()
    {
        using var lease = _store.TryAcquireExclusiveLease(out var leaseError);
        if (lease is null) return Unavailable(leaseError ?? "cyclic-story-attempt-file-lock-unavailable");
        var read = ReadState();
        return read.Ledger is null ? Unavailable(read.Error!) : new(CyclicStoryAttemptCoordinatorStatus.Observed, "cyclic-story-attempt-state-observed", read.Ledger);
    }

    /// <summary>
    /// Under one cooperative ledger lease re-reads the ledger, applies the default-off pure admission against
    /// that exact snapshot and, only for an eligible plan, reserves its first proposed candidate as Pending.
    /// The caller must supply AlreadyAttemptedThisCycle derived from trustworthy state; admission never promotes
    /// past a conflicting proposed target. This persists a local intent only: no stock, period authority or RPC.
    /// </summary>
    public CyclicStoryAttemptCoordinatorResult AdmitAndReserveFirst(
        long attemptId,
        CyclicStoryOrderPolicy? policy,
        CyclicStoryOrderReadModel? model,
        string? periodKey)
    {
        using var lease = _store.TryAcquireExclusiveLease(out var leaseError);
        if (lease is null) return Unavailable(leaseError ?? "cyclic-story-attempt-file-lock-unavailable");
        var read = ReadState();
        if (read.Ledger is null) return Unavailable(read.Error!);
        var current = read.Ledger;
        var admission = CyclicStoryOrderAdmissionRules.Evaluate(policy, model, current, periodKey);
        if (!admission.Eligible) return new(CyclicStoryAttemptCoordinatorStatus.Rejected, admission.Reason, current);
        var chosen = admission.Candidates[0];
        var key = new CyclicStoryAttemptKey(model!.BatchId!.Value, periodKey!, chosen.OrderIdx);
        var change = CyclicStoryAttemptRules.Reserve(current, attemptId, key);
        if (!change.Accepted) return new(CyclicStoryAttemptCoordinatorStatus.Rejected, change.Reason, current);
        return Persist(current, change);
    }

    /// <summary>
    /// Guarded Pending-to-InFlight transition under one ledger lease. Re-evaluates the fresh default-off story plan
    /// against the actual ledger with only this pending entry projected as absent, then requires this entry to
    /// still be one of the proposed candidate orders with the exact model batch and opaque period key. All checks
    /// are local and read-only; a rejected gate never writes. Success records intent only, not dispatch or reward.
    /// </summary>
    public CyclicStoryAttemptCoordinatorResult MarkInFlightIfStillEligible(
        long attemptId,
        CyclicStoryOrderPolicy? policy,
        CyclicStoryOrderReadModel? model,
        string? periodKey)
    {
        using var lease = _store.TryAcquireExclusiveLease(out var leaseError);
        if (lease is null) return Unavailable(leaseError ?? "cyclic-story-attempt-file-lock-unavailable");
        var read = ReadState();
        if (read.Ledger is null) return Unavailable(read.Error!);
        var current = read.Ledger;
        var gate = InFlightEligibilityGate(current, attemptId, policy, model, periodKey);
        if (!gate.Eligible) return new(CyclicStoryAttemptCoordinatorStatus.Rejected, gate.Reason, current);
        var change = CyclicStoryAttemptRules.MarkInFlight(current, attemptId);
        if (!change.Accepted) return new(CyclicStoryAttemptCoordinatorStatus.Rejected, change.Reason, current);
        return Persist(current, change);
    }

    /// <summary>
    /// Read-only cooperative-lease review of the exact same guarded Pending-to-InFlight gate. It returns Eligible
    /// only for the actual ledger entry and fresh caller-supplied facts; no write, phase change, dispatch or reward.
    /// Unavailable has null Ledger; otherwise the review carries the actual ledger snapshot even when not eligible.
    /// </summary>
    public CyclicStoryInFlightEligibilityReview ReviewInFlightEligibility(
        long attemptId,
        CyclicStoryOrderPolicy? policy,
        CyclicStoryOrderReadModel? model,
        string? periodKey)
    {
        using var lease = _store.TryAcquireExclusiveLease(out var leaseError);
        if (lease is null) return new(false, leaseError ?? "cyclic-story-attempt-file-lock-unavailable", null);
        var read = ReadState();
        if (read.Ledger is null) return new(false, read.Error!, null);
        var current = read.Ledger;
        var gate = InFlightEligibilityGate(current, attemptId, policy, model, periodKey);
        return new(gate.Eligible, gate.Reason, current);
    }

    private static (bool Eligible, string Reason) InFlightEligibilityGate(
        CyclicStoryAttemptLedger current,
        long attemptId,
        CyclicStoryOrderPolicy? policy,
        CyclicStoryOrderReadModel? model,
        string? periodKey)
    {
        var change = CyclicStoryAttemptRules.MarkInFlight(current, attemptId);
        if (!change.Accepted) return (false, change.Reason);
        var entry = current.Entries.Single(e => e.AttemptId == attemptId);
        var selection = CyclicStoryOrderCandidateRules.Evaluate(policy, model);
        if (selection.Candidates.IsEmpty) return (false, selection.Reason);
        if (!selection.Candidates.Any(c => c.OrderIdx == entry.Key.OrderIdx))
            return (false, "cyclic-story-attempt-target-not-current-candidate");
        if (model is null || model.BatchId != entry.Key.BatchId || !string.Equals(periodKey, entry.Key.PeriodKey, StringComparison.Ordinal))
            return (false, "cyclic-story-attempt-key-not-current");
        var projected = current with { Entries = current.Entries.Remove(entry) };
        var admission = CyclicStoryOrderAdmissionRules.Evaluate(policy, model, projected, periodKey);
        return admission.Eligible ? (true, "cyclic-story-attempt-inflight") : (false, admission.Reason);
    }

    /// <summary>
    /// Fresh-gated variant of the inert reward argument view for an actual local InFlight entry. Reuses candidate
    /// selection and admission over the actual ledger with this entry projected out, requiring the same target,
    /// model batch and opaque period. It never writes, signs, sends, settles or treats eligibility as authority.
    /// </summary>
    public CyclicStoryRewardClaimArgumentResult PrepareRewardClaimArgument(
        long attemptId,
        CyclicStoryOrderPolicy? policy,
        CyclicStoryOrderReadModel? model,
        string? periodKey)
    {
        using var lease = _store.TryAcquireExclusiveLease(out var leaseError);
        if (lease is null) return new(CyclicStoryRewardClaimArgumentStatus.Unavailable,
            leaseError ?? "cyclic-story-attempt-file-lock-unavailable", null, null);
        var read = ReadState();
        if (read.Ledger is null) return new(CyclicStoryRewardClaimArgumentStatus.Unavailable, read.Error!, null, null);
        var current = read.Ledger;
        var review = EvaluateInFlightContinuation(current, attemptId, policy, model, periodKey);
        if (!review.Eligible) return new(CyclicStoryRewardClaimArgumentStatus.Rejected, review.Reason, null, current);
        var entry = current.Entries.Single(e => e.AttemptId == attemptId);
        return new(CyclicStoryRewardClaimArgumentStatus.Ready, "cyclic-story-reward-claim-argument-ready",
            new CyclicStoryRewardClaimArgument(entry.Key.BatchId, entry.Key.OrderIdx), current);
    }

    /// <summary>
    /// Read-only cross-check that strict documented argument JSON exactly names one actual local InFlight entry.
    /// Parsing only proves the local two-field shape; Ready never proves server acceptance, signature or authority.
    /// </summary>
    public CyclicStoryRewardClaimArgumentResult ReviewDocumentedArgumentJson(long attemptId, string? json)
    {
        using var lease = _store.TryAcquireExclusiveLease(out var leaseError);
        if (lease is null) return new(CyclicStoryRewardClaimArgumentStatus.Unavailable,
            leaseError ?? "cyclic-story-attempt-file-lock-unavailable", null, null);
        var read = ReadState();
        if (read.Ledger is null) return new(CyclicStoryRewardClaimArgumentStatus.Unavailable, read.Error!, null, null);
        var current = read.Ledger;
        if (attemptId <= 0) return new(CyclicStoryRewardClaimArgumentStatus.Rejected, "cyclic-story-attempt-id-invalid", null, current);
        var entry = current.Entries.FirstOrDefault(e => e.AttemptId == attemptId);
        if (entry is null) return new(CyclicStoryRewardClaimArgumentStatus.Rejected, "cyclic-story-attempt-not-found", null, current);
        if (entry.Phase != CyclicStoryAttemptPhase.InFlight) return new(CyclicStoryRewardClaimArgumentStatus.Rejected, "cyclic-story-attempt-not-inflight", null, current);
        if (!CyclicStoryRewardClaimArgumentCodec.TryParseDocumentedArgumentJson(json, out var argument, out var parseError))
            return new(CyclicStoryRewardClaimArgumentStatus.Rejected, parseError ?? "cyclic-story-argument-json-invalid", null, current);
        if (argument!.BatchId != entry.Key.BatchId || argument.OrderIdx != entry.Key.OrderIdx)
            return new(CyclicStoryRewardClaimArgumentStatus.Rejected, "cyclic-story-reward-claim-argument-mismatch", null, current);
        return new(CyclicStoryRewardClaimArgumentStatus.Ready, "cyclic-story-reward-claim-argument-matched", argument, current);
    }

    /// <summary>
    /// Fresh-gated read-only cross-check of documented argument JSON against one actual local InFlight entry.
    /// Requires strict parse, exact local key fields and the caller-model continuation eligibility gate. Ready is
    /// still only a local structural check and never signs, sends, settles or proves server acceptance.
    /// </summary>
    public CyclicStoryRewardClaimArgumentResult ReviewDocumentedArgumentJson(
        long attemptId, string? json, CyclicStoryOrderPolicy? policy, CyclicStoryOrderReadModel? model, string? periodKey)
    {
        using var lease = _store.TryAcquireExclusiveLease(out var leaseError);
        if (lease is null) return new(CyclicStoryRewardClaimArgumentStatus.Unavailable,
            leaseError ?? "cyclic-story-attempt-file-lock-unavailable", null, null);
        var read = ReadState();
        if (read.Ledger is null) return new(CyclicStoryRewardClaimArgumentStatus.Unavailable, read.Error!, null, null);
        var current = read.Ledger;
        if (attemptId <= 0) return new(CyclicStoryRewardClaimArgumentStatus.Rejected, "cyclic-story-attempt-id-invalid", null, current);
        var entry = current.Entries.FirstOrDefault(e => e.AttemptId == attemptId);
        if (entry is null) return new(CyclicStoryRewardClaimArgumentStatus.Rejected, "cyclic-story-attempt-not-found", null, current);
        if (entry.Phase != CyclicStoryAttemptPhase.InFlight) return new(CyclicStoryRewardClaimArgumentStatus.Rejected, "cyclic-story-attempt-not-inflight", null, current);
        if (!CyclicStoryRewardClaimArgumentCodec.TryParseDocumentedArgumentJson(json, out var argument, out var parseError))
            return new(CyclicStoryRewardClaimArgumentStatus.Rejected, parseError ?? "cyclic-story-argument-json-invalid", null, current);
        if (argument!.BatchId != entry.Key.BatchId || argument.OrderIdx != entry.Key.OrderIdx)
            return new(CyclicStoryRewardClaimArgumentStatus.Rejected, "cyclic-story-reward-claim-argument-mismatch", null, current);
        var gate = InFlightContinuationGate(current, entry, policy, model, periodKey);
        if (!gate.Eligible) return new(CyclicStoryRewardClaimArgumentStatus.Rejected, gate.Reason, null, current);
        return new(CyclicStoryRewardClaimArgumentStatus.Ready, "cyclic-story-reward-claim-argument-matched", argument, current);
    }

    /// <summary>
    /// Read-only cooperative-lease review of whether an actual local InFlight entry still passes the fresh
    /// caller-supplied continuation gate. It does not return arguments, write, sign, send, settle or authorize.
    /// </summary>
    public CyclicStoryInFlightContinuationReview ReviewInFlightContinuation(
        long attemptId,
        CyclicStoryOrderPolicy? policy,
        CyclicStoryOrderReadModel? model,
        string? periodKey)
    {
        using var lease = _store.TryAcquireExclusiveLease(out var leaseError);
        if (lease is null) return new(false, leaseError ?? "cyclic-story-attempt-file-lock-unavailable", null);
        var read = ReadState();
        if (read.Ledger is null) return new(false, read.Error!, null);
        return EvaluateInFlightContinuation(read.Ledger, attemptId, policy, model, periodKey);
    }

    private static CyclicStoryInFlightContinuationReview EvaluateInFlightContinuation(
        CyclicStoryAttemptLedger current, long attemptId, CyclicStoryOrderPolicy? policy,
        CyclicStoryOrderReadModel? model, string? periodKey)
    {
        if (attemptId <= 0) return new(false, "cyclic-story-attempt-id-invalid", current);
        var entry = current.Entries.FirstOrDefault(e => e.AttemptId == attemptId);
        if (entry is null) return new(false, "cyclic-story-attempt-not-found", current);
        if (entry.Phase != CyclicStoryAttemptPhase.InFlight) return new(false, "cyclic-story-attempt-not-inflight", current);
        var gate = InFlightContinuationGate(current, entry, policy, model, periodKey);
        return new(gate.Eligible, gate.Reason, current);
    }

    private static (bool Eligible, string Reason) InFlightContinuationGate(
        CyclicStoryAttemptLedger current,
        CyclicStoryAttemptEntry entry,
        CyclicStoryOrderPolicy? policy,
        CyclicStoryOrderReadModel? model,
        string? periodKey)
    {
        var selection = CyclicStoryOrderCandidateRules.Evaluate(policy, model);
        if (selection.Candidates.IsEmpty) return (false, selection.Reason);
        if (!selection.Candidates.Any(c => c.OrderIdx == entry.Key.OrderIdx))
            return (false, "cyclic-story-attempt-target-not-current-candidate");
        if (model is null || model.BatchId != entry.Key.BatchId || !string.Equals(periodKey, entry.Key.PeriodKey, StringComparison.Ordinal))
            return (false, "cyclic-story-attempt-key-not-current");
        var projected = current with { Entries = current.Entries.Remove(entry) };
        var admission = CyclicStoryOrderAdmissionRules.Evaluate(policy, model, projected, periodKey);
        return admission.Eligible ? (true, "cyclic-story-attempt-inflight-fresh") : (false, admission.Reason);
    }

    /// <summary>
    /// Read-only cooperative-lease projection of the documented gs.actCyclicStory.recvOrderRwd argument fields
    /// {batchId,orderIdx} for one actual local InFlight entry. It never signs, enqueues, sends, enters, settles,
    /// changes the ledger or asserts that the activity is currently in period or that resources/reward exist.
    /// </summary>
    public CyclicStoryRewardClaimArgumentResult PrepareRewardClaimArgument(long attemptId)
    {
        using var lease = _store.TryAcquireExclusiveLease(out var leaseError);
        if (lease is null) return new(CyclicStoryRewardClaimArgumentStatus.Unavailable,
            leaseError ?? "cyclic-story-attempt-file-lock-unavailable", null, null);
        var read = ReadState();
        if (read.Ledger is null) return new(CyclicStoryRewardClaimArgumentStatus.Unavailable, read.Error!, null, null);
        var current = read.Ledger;
        if (attemptId <= 0) return new(CyclicStoryRewardClaimArgumentStatus.Rejected, "cyclic-story-attempt-id-invalid", null, current);
        var entry = current.Entries.FirstOrDefault(e => e.AttemptId == attemptId);
        if (entry is null) return new(CyclicStoryRewardClaimArgumentStatus.Rejected, "cyclic-story-attempt-not-found", null, current);
        if (entry.Phase != CyclicStoryAttemptPhase.InFlight) return new(CyclicStoryRewardClaimArgumentStatus.Rejected, "cyclic-story-attempt-not-inflight", null, current);
        return new(CyclicStoryRewardClaimArgumentStatus.Ready, "cyclic-story-reward-claim-argument-ready",
            new CyclicStoryRewardClaimArgument(entry.Key.BatchId, entry.Key.OrderIdx), current);
    }

    public CyclicStoryAttemptCoordinatorResult Reserve(long attemptId, CyclicStoryAttemptKey? key) =>
        Execute(state => CyclicStoryAttemptRules.Reserve(state, attemptId, key));

    public CyclicStoryAttemptCoordinatorResult MarkInFlight(long attemptId) =>
        Execute(state => CyclicStoryAttemptRules.MarkInFlight(state, attemptId));

    public CyclicStoryAttemptCoordinatorResult SettleInFlight(long attemptId, CyclicStoryAttemptOutcome outcome) =>
        Execute(state => CyclicStoryAttemptRules.SettleInFlight(state, attemptId, outcome));

    public CyclicStoryAttemptCoordinatorResult ResolveUnknown(long attemptId, CyclicStoryAttemptOutcome outcome) =>
        Execute(state => CyclicStoryAttemptRules.ResolveUnknown(state, attemptId, outcome));

    private CyclicStoryAttemptCoordinatorResult Execute(Func<CyclicStoryAttemptLedger, CyclicStoryAttemptTransition> transition)
    {
        using var lease = _store.TryAcquireExclusiveLease(out var leaseError);
        if (lease is null) return Unavailable(leaseError ?? "cyclic-story-attempt-file-lock-unavailable");
        var read = ReadState();
        if (read.Ledger is null) return Unavailable(read.Error!);
        var current = read.Ledger;
        var change = transition(current);
        if (!change.Accepted) return new(CyclicStoryAttemptCoordinatorStatus.Rejected, change.Reason, current);
        return Persist(current, change);
    }

    private CyclicStoryAttemptCoordinatorResult Persist(CyclicStoryAttemptLedger current, CyclicStoryAttemptTransition change)
    {
        var next = change.State;
        if (next.Equals(current)) return new(CyclicStoryAttemptCoordinatorStatus.Applied, change.Reason, current);
        try { _store.Write(next); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { return new(CyclicStoryAttemptCoordinatorStatus.PersistenceFailed, "cyclic-story-attempt-persist-failed", null); }
        var verify = _store.Read();
        if (verify.Status != CyclicStoryAttemptFileStatus.Valid || verify.Ledger is null || !verify.Ledger.Equals(next))
            return new(CyclicStoryAttemptCoordinatorStatus.PersistenceUnverified, "cyclic-story-attempt-persist-unverified", null);
        return new(CyclicStoryAttemptCoordinatorStatus.Applied, change.Reason, next);
    }

    private (CyclicStoryAttemptLedger? Ledger, string? Error) ReadState()
    {
        var read = _store.Read();
        if (read.Status == CyclicStoryAttemptFileStatus.Invalid) return (null, read.Error ?? "cyclic-story-attempt-file-invalid");
        var ledger = read.Status == CyclicStoryAttemptFileStatus.Missing ? CyclicStoryAttemptLedger.Empty : read.Ledger;
        if (!CyclicStoryAttemptRules.IsValid(ledger)) return (null, "cyclic-story-attempt-state-invalid");
        return (ledger, null);
    }

    private static CyclicStoryAttemptCoordinatorResult Unavailable(string reason) =>
        new(CyclicStoryAttemptCoordinatorStatus.Unavailable, reason, null);
}
