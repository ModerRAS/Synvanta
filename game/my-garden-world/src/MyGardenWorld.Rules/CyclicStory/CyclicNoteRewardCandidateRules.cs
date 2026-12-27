using System.Collections.Immutable;

namespace MyGardenWorld.Rules.CyclicStory;

public enum CyclicNoteFact { Unknown = 0, No = 1, Yes = 2 }

/// <summary>Only pure reward claim is represented. Natural completion is intentionally not a configurable capability.</summary>
public sealed record CyclicNoteRewardPolicy(bool RewardClaimEnabled = false);

/// <summary>One authoritative-looking server slot supplied by caller; no claim state is inferred.</summary>
public sealed record CyclicNoteTaskSlot(
    long TaskId,
    CyclicNoteFact Completed,
    CyclicNoteFact RecvMapClaimable,
    CyclicNoteFact AlreadyClaimed);

/// <summary>Caller-supplied current snapshot. No enter, refresh, reward amount or natural-progress semantic is verified here.</summary>
public sealed record CyclicNoteRewardReadModel(
    bool ActivityExists,
    long ActivityType,
    int Phase,
    long? BatchId,
    bool ServerTimeTrusted,
    bool SessionAndGuardAllows,
    bool AuthoritativeSnapshotConfirmed,
    bool NoNaturalProgressionOrOtherWritesConfirmed,
    bool RecvMapReadable,
    ImmutableArray<CyclicNoteTaskSlot> Slots);

public sealed record CyclicNoteRewardCandidate(long TaskId);

public sealed record CyclicNoteRewardDecision(bool Eligible, string Reason, ImmutableArray<CyclicNoteRewardCandidate> Candidates);

/// <summary>
/// Pure default-off candidate filter for future cyclic-note reward claims. It never calls enter or recvTaskRwd,
/// never uses natural completion/pay refresh, never observes recvMap changes, writes a ledger or grants rewards.
/// </summary>
public static class CyclicNoteRewardCandidateRules
{
    public const long ActivityType = 4002;
    public const long ScoreItemId = 1107;
    public const int ActivePhase = 2;
    public const int MaxTaskSlots = 3;

    public static CyclicNoteRewardDecision Evaluate(CyclicNoteRewardPolicy? policy, CyclicNoteRewardReadModel? model)
    {
        if (policy is null) return No("cyclic-note-reward-policy-missing");
        if (!policy.RewardClaimEnabled) return No("cyclic-note-reward-disabled");
        if (model is null) return No("cyclic-note-reward-model-missing");
        if (!model.ActivityExists) return No("cyclic-note-activity-missing");
        if (model.ActivityType != ActivityType) return No("cyclic-note-activity-type-invalid");
        if (model.Phase != ActivePhase) return No("cyclic-note-phase-not-active");
        if (model.BatchId is not > 0) return No("cyclic-note-batch-invalid");
        if (!model.ServerTimeTrusted) return No("cyclic-note-time-untrusted");
        if (!model.SessionAndGuardAllows) return No("cyclic-note-session-or-guard-blocks");
        if (!model.AuthoritativeSnapshotConfirmed) return No("cyclic-note-snapshot-not-authoritative");
        if (!model.NoNaturalProgressionOrOtherWritesConfirmed) return No("cyclic-note-natural-or-other-effects-not-excluded");
        if (!model.RecvMapReadable) return No("cyclic-note-recv-map-unreadable");
        if (model.Slots.IsDefault || model.Slots.Length != MaxTaskSlots) return No("cyclic-note-task-slot-shape-invalid");
        var seen = new HashSet<long>();
        foreach (var slot in model.Slots)
        {
            if (slot is null || slot.TaskId <= 0 || !seen.Add(slot.TaskId) || !Enum.IsDefined(slot.Completed)
                || !Enum.IsDefined(slot.RecvMapClaimable) || !Enum.IsDefined(slot.AlreadyClaimed))
                return No("cyclic-note-task-slot-model-invalid");
        }
        var candidates = model.Slots.Where(s => s.Completed == CyclicNoteFact.Yes && s.RecvMapClaimable == CyclicNoteFact.Yes && s.AlreadyClaimed == CyclicNoteFact.No)
            .Select(s => new CyclicNoteRewardCandidate(s.TaskId)).ToImmutableArray();
        return candidates.IsEmpty ? No("cyclic-note-no-claimable-task") : new(true, "cyclic-note-reward-further-checks-candidates", candidates);
    }

    private static CyclicNoteRewardDecision No(string reason) => new(false, reason, ImmutableArray<CyclicNoteRewardCandidate>.Empty);
}
