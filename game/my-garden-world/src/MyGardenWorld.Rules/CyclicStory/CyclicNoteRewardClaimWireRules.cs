using System.Text.Json.Nodes;

namespace MyGardenWorld.Rules.CyclicStory;

/// <summary>
/// Immutable local wire-view fields. ArgumentJson contains only the documented recvTaskRwd argument object; it is not
/// a signed frame, token, send command, acknowledgement or receipt. Request and interface are local correlation data.
/// </summary>
public sealed record CyclicNoteRewardClaimWireView(
    bool Ready,
    string Reason,
    CyclicNoteRewardClaimRequest? Request,
    string? InterfaceName,
    string? ArgumentJson);

/// <summary>
/// Pure projection of an eligible, actual InFlight note entry to the documented argument {batchId,taskId}.
/// It reuses preparation eligibility without I/O, never includes period/attempt identifiers on the wire and never
/// signs, sends, enters the activity, refreshes, auto-completes or interprets responses.
/// </summary>
public static class CyclicNoteRewardClaimWireRules
{
    public const string InterfaceName = "gs.actCyclicNote.recvTaskRwd";

    public static CyclicNoteRewardClaimWireView BuildArgument(
        CyclicNoteAttemptLedger? ledger, long attemptId, CyclicNoteRewardPolicy? policy,
        CyclicNoteRewardReadModel? model, string? periodKey)
    {
        var preparation = CyclicNoteRewardClaimPreparationRules.Evaluate(ledger, attemptId, policy, model, periodKey);
        if (!preparation.Ready || preparation.Request is null) return new(false, preparation.Reason, null, null, null);
        var request = preparation.Request;
        var argument = new JsonObject { ["batchId"] = request.BatchId, ["taskId"] = request.TaskId };
        return new(true, "cyclic-note-claim-wire-argument-ready", request, InterfaceName, argument.ToJsonString());
    }
}
