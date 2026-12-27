using MyGardenWorld.Rules.CyclicStory;

namespace MyGardenWorld.Game.CyclicStory;

public enum CyclicNoteRewardEvidenceArchiveStatus
{
    Archived = 0,
    Rejected = 1,
    Unavailable = 2,
    PersistenceFailed = 3,
    PersistenceUnverified = 4,
    ConfirmedArchiveFailed = 5,
}

/// <summary>
/// Result of two sequential, non-atomic operations: confirm the ledger from an evidence bundle, then archive that
/// same bundle to its explicit sidecar. ConfirmedArchiveFailed means the ledger is already Confirmed while the audit
/// archive was not verified; it must never cause a retry of the claim or be reported as a confirmed archive.
/// </summary>
public sealed record CyclicNoteRewardEvidenceArchiveResult(
    CyclicNoteRewardEvidenceArchiveStatus Status,
    string Reason,
    CyclicNoteAttemptLedger? Ledger,
    CyclicNoteRewardClaimEvidence? Evidence);
