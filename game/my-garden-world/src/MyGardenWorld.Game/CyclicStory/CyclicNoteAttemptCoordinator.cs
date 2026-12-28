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

    /// <summary>
    /// Under one cooperative lease, reads the actual ledger and evaluates default-off reward-candidate selection and
    /// pure admission against that snapshot. Only an eligible plan reserves its first candidate as a local Pending
    /// intent. A persisted rejection keeps the observed ledger; a write/readback failure never implies an intent was
    /// recorded. This never calls enter/recvTaskRwd, advances a natural or paid refresh, claims a reward or sends.
    /// </summary>
    public CyclicNoteAttemptCoordinatorResult AdmitAndReserveFirst(
        long attemptId,
        CyclicNoteRewardPolicy? policy,
        CyclicNoteRewardReadModel? model,
        string? periodKey)
    {
        using var lease = _store.TryAcquireExclusiveLease(out var leaseError);
        if (lease is null) return Unavailable(leaseError ?? "cyclic-note-attempt-file-lock-unavailable");
        var read = ReadState();
        if (read.Ledger is null) return Unavailable(read.Error!);
        var current = read.Ledger;
        var admission = CyclicNoteRewardAdmissionRules.Evaluate(policy, model, current, periodKey);
        if (!admission.Eligible)
            return new(CyclicNoteAttemptCoordinatorStatus.Rejected, admission.Reason, current);
        var chosen = admission.Candidates[0];
        var key = new CyclicNoteAttemptKey(model!.BatchId!.Value, periodKey!, chosen.TaskId);
        var change = CyclicNoteAttemptRules.Reserve(current, attemptId, key);
        if (!change.Accepted)
            return new(CyclicNoteAttemptCoordinatorStatus.Rejected, change.Reason, current);
        return Persist(current, change);
    }

    /// <summary>
    /// Under one cooperative lease, verifies independent authoritative claim evidence against the actual InFlight
    /// entry in the note ledger. Only a Confirmed evidence decision settles that entry as Confirmed and persists it
    /// with structural readback. Any unproven evidence is rejected without writing and is not a business rejection.
    /// This never confirms Pending/Unknown/terminal entries, resolves Unknown, resends, enters or observes rewards.
    /// </summary>
    public CyclicNoteAttemptCoordinatorResult ConfirmInFlightFromEvidence(
        long attemptId,
        CyclicNoteRewardReadModel? before,
        CyclicNoteRewardReadModel? after,
        bool evidenceIndependentOfClaim,
        bool attributionExclusiveToThisAttempt)
    {
        using var lease = _store.TryAcquireExclusiveLease(out var leaseError);
        if (lease is null) return Unavailable(leaseError ?? "cyclic-note-attempt-file-lock-unavailable");
        var read = ReadState();
        if (read.Ledger is null) return Unavailable(read.Error!);
        var current = read.Ledger;
        var confirmation = CyclicNoteRewardConfirmationRules.Evaluate(current, attemptId, before, after,
            evidenceIndependentOfClaim, attributionExclusiveToThisAttempt);
        if (!confirmation.Confirmed)
            return new(CyclicNoteAttemptCoordinatorStatus.Rejected, confirmation.Reason, current);
        var change = CyclicNoteAttemptRules.SettleInFlight(current, attemptId, CyclicNoteAttemptOutcome.Confirmed);
        if (!change.Accepted) return new(CyclicNoteAttemptCoordinatorStatus.Rejected, change.Reason, current);
        return Persist(current, change);
    }

    /// <summary>
    /// Explicitly settles a real InFlight entry as Confirmed only after the structurally valid evidence bundle is
    /// associated with that actual entry by AttemptId and full key (including opaque period) and meets the unchanged
    /// evidence thresholds. It persists only the ledger; it neither archives the evidence sidecar nor validates its
    /// source authority, sends requests or awards anything.
    /// </summary>
    public CyclicNoteAttemptCoordinatorResult ConfirmInFlightFromEvidence(CyclicNoteRewardClaimEvidence? evidence)
    {
        using var lease = _store.TryAcquireExclusiveLease(out var leaseError);
        if (lease is null) return Unavailable(leaseError ?? "cyclic-note-attempt-file-lock-unavailable");
        var read = ReadState();
        if (read.Ledger is null) return Unavailable(read.Error!);
        var current = read.Ledger;
        var assessment = CyclicNoteRewardClaimEvidenceRules.Evaluate(current, evidence);
        if (!assessment.Confirmed)
            return new(CyclicNoteAttemptCoordinatorStatus.Rejected, assessment.Reason, current);
        var change = CyclicNoteAttemptRules.SettleInFlight(current, evidence!.AttemptId, CyclicNoteAttemptOutcome.Confirmed);
        if (!change.Accepted) return new(CyclicNoteAttemptCoordinatorStatus.Rejected, change.Reason, current);
        return Persist(current, change);
    }

    /// <summary>
    /// Explicitly resolves an actual Unknown entry as Confirmed only when an independent authoritative claim
    /// transition is verified against that persisted entry under the same cooperative lease. Unproven evidence
    /// keeps Unknown and is not a business rejection. It never touches InFlight/Pending/terminal entries, retries,
    /// sends, enters, performs natural progression or awards a reward.
    /// </summary>
    public CyclicNoteAttemptCoordinatorResult ResolveUnknownFromEvidence(
        long attemptId,
        CyclicNoteRewardReadModel? before,
        CyclicNoteRewardReadModel? after,
        bool evidenceIndependentOfClaim,
        bool attributionExclusiveToThisAttempt)
    {
        using var lease = _store.TryAcquireExclusiveLease(out var leaseError);
        if (lease is null) return Unavailable(leaseError ?? "cyclic-note-attempt-file-lock-unavailable");
        var read = ReadState();
        if (read.Ledger is null) return Unavailable(read.Error!);
        var current = read.Ledger;
        var confirmation = CyclicNoteRewardConfirmationRules.EvaluateUnknown(current, attemptId, before, after,
            evidenceIndependentOfClaim, attributionExclusiveToThisAttempt);
        if (!confirmation.Confirmed)
            return new(CyclicNoteAttemptCoordinatorStatus.Rejected, confirmation.Reason, current);
        var change = CyclicNoteAttemptRules.ResolveUnknown(current, attemptId, CyclicNoteAttemptOutcome.Confirmed);
        if (!change.Accepted) return new(CyclicNoteAttemptCoordinatorStatus.Rejected, change.Reason, current);
        return Persist(current, change);
    }

    /// <summary>
    /// Explicit Unknown-only bundle resolution. Under one cooperative lease, the structurally valid evidence must
    /// bind to the actual entry by AttemptId and full key, and meet the unchanged confirmation thresholds. Only then
    /// is Unknown resolved as Confirmed and persisted with readback. It never touches InFlight/terminal entries,
    /// archives the evidence, sends, retries or proves any reward.
    /// </summary>
    public CyclicNoteAttemptCoordinatorResult ResolveUnknownFromEvidence(CyclicNoteRewardClaimEvidence? evidence)
    {
        using var lease = _store.TryAcquireExclusiveLease(out var leaseError);
        if (lease is null) return Unavailable(leaseError ?? "cyclic-note-attempt-file-lock-unavailable");
        var read = ReadState();
        if (read.Ledger is null) return Unavailable(read.Error!);
        var current = read.Ledger;
        var assessment = CyclicNoteRewardClaimEvidenceRules.EvaluateUnknown(current, evidence);
        if (!assessment.Confirmed)
            return new(CyclicNoteAttemptCoordinatorStatus.Rejected, assessment.Reason, current);
        var change = CyclicNoteAttemptRules.ResolveUnknown(current, evidence!.AttemptId, CyclicNoteAttemptOutcome.Confirmed);
        if (!change.Accepted) return new(CyclicNoteAttemptCoordinatorStatus.Rejected, change.Reason, current);
        return Persist(current, change);
    }

    /// <summary>
    /// Guarded local Pending-to-InFlight transition under one cooperative lease. Re-evaluates the actual pending
    /// entry against default-off fresh candidate selection and pure admission in a projection without that entry,
    /// then requires its own batch, opaque period and target to remain eligible. Rejection does not write or send;
    /// success persists InFlight only and does not prove dispatch, task completion, receipt or reward.
    /// </summary>
    public CyclicNoteAttemptCoordinatorResult MarkInFlightIfStillEligible(
        long attemptId,
        CyclicNoteRewardPolicy? policy,
        CyclicNoteRewardReadModel? model,
        string? periodKey)
    {
        using var lease = _store.TryAcquireExclusiveLease(out var leaseError);
        if (lease is null) return Unavailable(leaseError ?? "cyclic-note-attempt-file-lock-unavailable");
        var read = ReadState();
        if (read.Ledger is null) return Unavailable(read.Error!);
        var current = read.Ledger;
        var gate = CyclicNoteRewardDispatchRules.Evaluate(current, attemptId, policy, model, periodKey);
        if (!gate.Ready) return new(CyclicNoteAttemptCoordinatorStatus.Rejected, gate.Reason, current);
        var change = CyclicNoteAttemptRules.MarkInFlight(current, attemptId);
        if (!change.Accepted) return new(CyclicNoteAttemptCoordinatorStatus.Rejected, change.Reason, current);
        return Persist(current, change);
    }

    /// <summary>
    /// Explicitly terminates only an actual Pending intent after the caller confirms it was never dispatched.
    /// Writes Abandoned with structural readback; it never changes other phases, retries, removes the sticky key,
    /// clears an Unknown/InFlight, sends, enters or resolves any reward.
    /// </summary>
    public CyclicNoteAttemptCoordinatorResult AbandonPending(long attemptId, bool neverDispatchedConfirmed) =>
        Execute(state => CyclicNoteAttemptRules.AbandonPending(state, attemptId, neverDispatchedConfirmed));

    /// <summary>
    /// Read-only cooperative-lease view that materializes inert request fields only for an actual InFlight entry
    /// whose fresh policy/model/admission eligibility, batch, original opaque period and target still hold. It never
    /// writes the ledger, changes phase, sends anything or claims that a request was accepted or rewarded.
    /// </summary>
    public CyclicNoteRewardClaimPreparationResult PrepareRewardClaimRequest(
        long attemptId,
        CyclicNoteRewardPolicy? policy,
        CyclicNoteRewardReadModel? model,
        string? periodKey)
    {
        using var lease = _store.TryAcquireExclusiveLease(out var leaseError);
        if (lease is null) return new(CyclicNoteRewardClaimPreparationStatus.Unavailable,
            leaseError ?? "cyclic-note-attempt-file-lock-unavailable", null, null);
        var read = ReadState();
        if (read.Ledger is null) return new(CyclicNoteRewardClaimPreparationStatus.Unavailable,
            read.Error!, null, null);
        var current = read.Ledger;
        var preparation = CyclicNoteRewardClaimPreparationRules.Evaluate(current, attemptId, policy, model, periodKey);
        if (!preparation.Ready) return new(CyclicNoteRewardClaimPreparationStatus.Rejected,
            preparation.Reason, null, current);
        return new(CyclicNoteRewardClaimPreparationStatus.Prepared,
            preparation.Reason, preparation.Request, current);
    }

    /// <summary>
    /// Read-only cooperative-lease projection of the exact documented recvTaskRwd argument for an actual eligible
    /// InFlight entry. It never signs, records an outbox command, sends, changes the ledger or confirms any outcome.
    /// </summary>
    public CyclicNoteRewardClaimArgumentResult PrepareRewardClaimArgument(
        long attemptId,
        CyclicNoteRewardPolicy? policy,
        CyclicNoteRewardReadModel? model,
        string? periodKey)
    {
        using var lease = _store.TryAcquireExclusiveLease(out var leaseError);
        if (lease is null) return new(CyclicNoteRewardClaimWireStatus.Unavailable,
            leaseError ?? "cyclic-note-attempt-file-lock-unavailable", null, null, null, null);
        var read = ReadState();
        if (read.Ledger is null) return new(CyclicNoteRewardClaimWireStatus.Unavailable,
            read.Error!, null, null, null, null);
        var current = read.Ledger;
        var wire = CyclicNoteRewardClaimWireRules.BuildArgument(current, attemptId, policy, model, periodKey);
        if (!wire.Ready) return new(CyclicNoteRewardClaimWireStatus.Rejected,
            wire.Reason, null, null, null, current);
        return new(CyclicNoteRewardClaimWireStatus.Ready,
            wire.Reason, wire.InterfaceName, wire.ArgumentJson, wire.Request, current);
    }

    /// <summary>
    /// Read-only cooperative-lease review of supplied normalized evidence against the actual persisted entry and
    /// its full key including opaque period. It never settles, writes, saves evidence, sends or resolves Unknown.
    /// </summary>
    public CyclicNoteRewardClaimEvidenceReviewResult ReviewRewardClaimEvidence(CyclicNoteRewardClaimEvidence? evidence)
    {
        using var lease = _store.TryAcquireExclusiveLease(out var leaseError);
        if (lease is null) return new(CyclicNoteRewardEvidenceReviewStatus.Unavailable,
            leaseError ?? "cyclic-note-attempt-file-lock-unavailable", null, null);
        var read = ReadState();
        if (read.Ledger is null) return new(CyclicNoteRewardEvidenceReviewStatus.Unavailable,
            read.Error!, null, null);
        var current = read.Ledger;
        var assessment = CyclicNoteRewardClaimEvidenceRules.Evaluate(current, evidence);
        return new(assessment.Confirmed ? CyclicNoteRewardEvidenceReviewStatus.Confirmed : CyclicNoteRewardEvidenceReviewStatus.NotConfirmed,
            assessment.Reason, current, evidence);
    }

    /// <summary>
    /// Sequentially confirms an actual InFlight entry from a key-bound evidence bundle, then archives that exact
    /// bundle to the caller's explicit evidence sidecar under the shared overwrite policy. There is no cross-file
    /// transaction: if the ledger was persisted but the sidecar is protected, fails IO, or fails read-back, returns
    /// ConfirmedArchiveFailed with the Confirmed ledger and the existing sidecar preserved. A later retry is rejected
    /// because the entry is no longer InFlight; recover a protected archive through ArchiveConfirmedEvidence with
    /// explicit consent when applicable. If the sidecar directory already exists, the optional evidence lease is
    /// acquired before the ledger transition and a busy/unavailable lease returns Unavailable with the ledger
    /// unchanged; after a persisted transition, archive failure never rolls it back. It never retries, sends or asserts authority.
    /// </summary>
    public CyclicNoteRewardEvidenceArchiveResult ConfirmInFlightFromEvidenceAndArchive(
        CyclicNoteRewardClaimEvidence? evidence,
        CyclicNoteRewardEvidenceFileStore evidenceStore,
        bool allowOverwriteExistingDifferentEvidence = false)
    {
        ArgumentNullException.ThrowIfNull(evidenceStore);
        var review = ReviewRewardClaimEvidence(evidence);
        var holdsEvidenceLease = review.Status == CyclicNoteRewardEvidenceReviewStatus.Confirmed
            && Directory.Exists(Path.GetDirectoryName(evidenceStore.FullPath));
        var evidenceLeaseError = "cyclic-note-evidence-file-lock-unavailable";
        using var ownedEvidenceLease = holdsEvidenceLease ? evidenceStore.TryAcquireExclusiveLease(out evidenceLeaseError) : null;
        if (holdsEvidenceLease && ownedEvidenceLease is null)
            return new(CyclicNoteRewardEvidenceArchiveStatus.Unavailable, evidenceLeaseError ?? "cyclic-note-evidence-file-lock-unavailable", null, evidence);
        var confirmed = ConfirmInFlightFromEvidence(evidence);
        if (confirmed.Status != CyclicNoteAttemptCoordinatorStatus.Applied)
        {
            var mapped = confirmed.Status switch
            {
                CyclicNoteAttemptCoordinatorStatus.Rejected => CyclicNoteRewardEvidenceArchiveStatus.Rejected,
                CyclicNoteAttemptCoordinatorStatus.Unavailable => CyclicNoteRewardEvidenceArchiveStatus.Unavailable,
                CyclicNoteAttemptCoordinatorStatus.PersistenceFailed => CyclicNoteRewardEvidenceArchiveStatus.PersistenceFailed,
                CyclicNoteAttemptCoordinatorStatus.PersistenceUnverified => CyclicNoteRewardEvidenceArchiveStatus.PersistenceUnverified,
                _ => throw new InvalidOperationException("Unexpected confirmation status before archival."),
            };
            return new(mapped, confirmed.Reason, confirmed.Ledger, evidence);
        }
        return PersistPolicyGuardedArchive(evidence, evidenceStore, confirmed.Ledger!, allowOverwriteExistingDifferentEvidence, holdsEvidenceLease);
    }

    /// <summary>
    /// Sequentially resolves an actual Unknown entry from a key-bound evidence bundle, then archives that exact
    /// bundle to the caller's explicit evidence sidecar under the shared overwrite policy. It never confirms InFlight
    /// via this Unknown-only path or rolls back a persisted resolution on archive failure. Protected, failed or
    /// unverified archive outcomes return ConfirmedArchiveFailed with the preserved sidecar and resolved ledger;
    /// retries are rejected because the entry is no longer Unknown. If the sidecar directory already exists, the
    /// optional evidence lease is acquired before resolution; busy/unavailable returns Unavailable without changing
    /// the ledger. It never retries a claim, rolls back a persisted resolution, sends or asserts authority.
    /// </summary>
    public CyclicNoteRewardEvidenceArchiveResult ResolveUnknownFromEvidenceAndArchive(
        CyclicNoteRewardClaimEvidence? evidence,
        CyclicNoteRewardEvidenceFileStore evidenceStore,
        bool allowOverwriteExistingDifferentEvidence = false)
    {
        ArgumentNullException.ThrowIfNull(evidenceStore);
        var review = ReviewRewardClaimEvidence(evidence);
        var holdsEvidenceLease = review.Status == CyclicNoteRewardEvidenceReviewStatus.Confirmed
            && Directory.Exists(Path.GetDirectoryName(evidenceStore.FullPath));
        var evidenceLeaseError = "cyclic-note-evidence-file-lock-unavailable";
        using var ownedEvidenceLease = holdsEvidenceLease ? evidenceStore.TryAcquireExclusiveLease(out evidenceLeaseError) : null;
        if (holdsEvidenceLease && ownedEvidenceLease is null)
            return new(CyclicNoteRewardEvidenceArchiveStatus.Unavailable, evidenceLeaseError ?? "cyclic-note-evidence-file-lock-unavailable", null, evidence);
        var resolved = ResolveUnknownFromEvidence(evidence);
        if (resolved.Status != CyclicNoteAttemptCoordinatorStatus.Applied)
        {
            var mapped = resolved.Status switch
            {
                CyclicNoteAttemptCoordinatorStatus.Rejected => CyclicNoteRewardEvidenceArchiveStatus.Rejected,
                CyclicNoteAttemptCoordinatorStatus.Unavailable => CyclicNoteRewardEvidenceArchiveStatus.Unavailable,
                CyclicNoteAttemptCoordinatorStatus.PersistenceFailed => CyclicNoteRewardEvidenceArchiveStatus.PersistenceFailed,
                CyclicNoteAttemptCoordinatorStatus.PersistenceUnverified => CyclicNoteRewardEvidenceArchiveStatus.PersistenceUnverified,
                _ => throw new InvalidOperationException("Unexpected resolution status before archival."),
            };
            return new(mapped, resolved.Reason, resolved.Ledger, evidence);
        }
        return PersistPolicyGuardedArchive(evidence, evidenceStore, resolved.Ledger!, allowOverwriteExistingDifferentEvidence, holdsEvidenceLease);
    }

    /// <summary>
    /// Read-only ledger check plus sidecar archive repair for an actual Confirmed entry. The bundle must bind to
    /// that entry by full key and still satisfy all positive evidence thresholds; the check uses an in-memory
    /// projection and never rewinds, confirms or settles anything. It only reads/writes the explicit sidecar:
    /// a vacant or exact target is accepted, a corrupt target is preserved, and a different valid bundle is
    /// overwritten only with explicit consent. Archive failure never changes the already Confirmed ledger.
    /// </summary>
    public CyclicNoteRewardEvidenceArchiveResult ArchiveConfirmedEvidence(
        CyclicNoteRewardClaimEvidence? evidence,
        CyclicNoteRewardEvidenceFileStore evidenceStore,
        bool allowOverwriteExistingDifferentEvidence = false)
    {
        ArgumentNullException.ThrowIfNull(evidenceStore);
        using var lease = _store.TryAcquireExclusiveLease(out var leaseError);
        if (lease is null) return new(CyclicNoteRewardEvidenceArchiveStatus.Unavailable,
            leaseError ?? "cyclic-note-attempt-file-lock-unavailable", null, evidence);
        var read = ReadState();
        if (read.Ledger is null) return new(CyclicNoteRewardEvidenceArchiveStatus.Unavailable, read.Error!, null, evidence);
        var current = read.Ledger;
        var assessment = CyclicNoteRewardClaimEvidenceRules.EvaluateConfirmed(current, evidence);
        if (!assessment.Confirmed) return new(CyclicNoteRewardEvidenceArchiveStatus.Rejected, assessment.Reason, current, evidence);
        return PersistPolicyGuardedArchive(evidence, evidenceStore, current, allowOverwriteExistingDifferentEvidence);
    }

    /// <summary>
    /// Shared sidecar-only persistence tail after the caller has already durably applied its ledger transition.
    /// Re-reads the explicit sidecar and applies the pure overwrite policy before any write. A corrupt existing
    /// bundle is always preserved; a different valid bundle needs explicit consent. Exact content is a no-op success.
    /// This helper never decides truth, mutates a ledger or rolls one back. It holds the evidence store's optional
    /// cooperative sibling lease for the complete policy-read/write/read-back sequence; a busy or unavailable lease
    /// fails without writing. Direct store readers/writers need not honor it and the ledger is not in that lock.
    /// </summary>
    private static CyclicNoteRewardEvidenceArchiveResult PersistPolicyGuardedArchive(
        CyclicNoteRewardClaimEvidence? evidence,
        CyclicNoteRewardEvidenceFileStore evidenceStore,
        CyclicNoteAttemptLedger ledger,
        bool allowOverwriteExistingDifferentEvidence,
        bool evidenceLeaseHeld = false)
    {
        var evidenceLeaseError = "cyclic-note-evidence-file-lock-unavailable";
        using var evidenceLease = evidenceLeaseHeld ? null : evidenceStore.TryAcquireExclusiveLease(out evidenceLeaseError);
        if (!evidenceLeaseHeld && evidenceLease is null)
            return new(CyclicNoteRewardEvidenceArchiveStatus.ConfirmedArchiveFailed,
                evidenceLeaseError ?? "cyclic-note-evidence-file-lock-unavailable", ledger, evidence);
        var policy = CyclicNoteRewardEvidenceArchivePolicy.Evaluate(
            evidence, evidenceStore.Read(), allowOverwriteExistingDifferentEvidence);
        if (!policy.Allowed)
            return new(CyclicNoteRewardEvidenceArchiveStatus.ConfirmedArchiveFailed, policy.Reason, ledger, evidence);
        if (!policy.NeedsWrite)
            return new(CyclicNoteRewardEvidenceArchiveStatus.Archived, "cyclic-note-evidence-archived", ledger, evidence);
        try
        {
            evidenceStore.Write(evidence!);
            var archived = evidenceStore.Read();
            if (archived.Status != CyclicNoteRewardEvidenceFileStatus.Valid || archived.Evidence is null
                || CyclicNoteRewardClaimEvidenceCodec.Serialize(archived.Evidence) != CyclicNoteRewardClaimEvidenceCodec.Serialize(evidence))
                return new(CyclicNoteRewardEvidenceArchiveStatus.ConfirmedArchiveFailed,
                    "cyclic-note-evidence-archive-unverified", ledger, evidence);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            return new(CyclicNoteRewardEvidenceArchiveStatus.ConfirmedArchiveFailed,
                "cyclic-note-evidence-archive-failed", ledger, evidence);
        }
        return new(CyclicNoteRewardEvidenceArchiveStatus.Archived, "cyclic-note-evidence-archived", ledger, evidence);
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
        return Persist(current, change);
    }

    private CyclicNoteAttemptCoordinatorResult Persist(CyclicNoteAttemptLedger current, CyclicNoteAttemptTransition change)
    {
        var next = change.State;
        if (next.Equals(current)) return new(CyclicNoteAttemptCoordinatorStatus.Applied, change.Reason, current);
        try { _store.Write(next); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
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
