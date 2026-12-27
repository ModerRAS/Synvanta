using MyGardenWorld.Rules.CyclicStory;

namespace MyGardenWorld.Game.CyclicStory;

public enum CyclicNoteRewardClaimWireStatus { Ready = 0, Rejected = 1, Unavailable = 2 }

/// <summary>
/// Read-only observation of one possible documented recvTaskRwd argument. Ready fields are an inert local projection,
/// not a signed request, durable send outbox entry, server authorization or reward receipt.
/// </summary>
public sealed record CyclicNoteRewardClaimArgumentResult(
    CyclicNoteRewardClaimWireStatus Status,
    string Reason,
    string? InterfaceName,
    string? ArgumentJson,
    CyclicNoteRewardClaimRequest? Request,
    CyclicNoteAttemptLedger? Ledger);
