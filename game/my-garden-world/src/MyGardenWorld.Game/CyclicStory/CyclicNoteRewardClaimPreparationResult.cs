using MyGardenWorld.Rules.CyclicStory;

namespace MyGardenWorld.Game.CyclicStory;

public enum CyclicNoteRewardClaimPreparationStatus { Prepared = 0, Rejected = 1, Unavailable = 2 }

/// <summary>
/// Read-only result of inspecting the actual ledger under a cooperative lease. Prepared carries an inert description
/// of a possible future request, not a command, dispatch proof, receipt or grant. Rejected/Unavailable carry no request.
/// </summary>
public sealed record CyclicNoteRewardClaimPreparationResult(
    CyclicNoteRewardClaimPreparationStatus Status,
    string Reason,
    CyclicNoteRewardClaimRequest? Request,
    CyclicNoteAttemptLedger? Ledger);
