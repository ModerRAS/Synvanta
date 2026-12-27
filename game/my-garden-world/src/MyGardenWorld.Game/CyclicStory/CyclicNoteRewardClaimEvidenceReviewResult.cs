using MyGardenWorld.Rules.CyclicStory;

namespace MyGardenWorld.Game.CyclicStory;

public enum CyclicNoteRewardEvidenceReviewStatus { Confirmed = 0, NotConfirmed = 1, Unavailable = 2 }

/// <summary>
/// Read-only review of a supplied evidence bundle against the actual ledger. Confirmed here is a local evidence
/// assessment only; this does not settle the attempt, validate source authority, send or prove any reward arrival.
/// </summary>
public sealed record CyclicNoteRewardClaimEvidenceReviewResult(
    CyclicNoteRewardEvidenceReviewStatus Status,
    string Reason,
    CyclicNoteAttemptLedger? Ledger,
    CyclicNoteRewardClaimEvidence? Evidence);
