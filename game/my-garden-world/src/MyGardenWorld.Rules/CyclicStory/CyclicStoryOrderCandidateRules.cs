using System.Collections.Immutable;

namespace MyGardenWorld.Rules.CyclicStory;

public enum CyclicStoryFact { Unknown = 0, No = 1, Yes = 2 }

public sealed record CyclicStoryOrderPolicy(bool SubmitEnabled = false, bool OnlyHighestExperience = false);

/// <summary>One explicit order snapshot. RemainingCooldownMs is required to be zero in highest-experience mode.</summary>
public sealed record CyclicStoryOrderSnapshot(
    long OrderIdx,
    CyclicStoryFact Ready,
    CyclicStoryFact CoolingDown,
    long? RemainingCooldownMs,
    long? EstimatedExperience,
    bool AlreadyAttemptedThisCycle);

/// <summary>Pure caller-supplied read model. It does not parse sync data, enter the activity, or prove stock/time truth.</summary>
public sealed record CyclicStoryOrderReadModel(
    bool ActivityExists,
    long ActivityType,
    int Phase,
    long? BatchId,
    bool ServerTimeTrusted,
    bool SessionAndGuardAllows,
    bool MaterialAndResourceGuardAllows,
    long? ExpOrderNum,
    long? ExpOrderMax,
    ImmutableArray<CyclicStoryOrderSnapshot> Orders);

public sealed record CyclicStoryOrderCandidate(long OrderIdx, long? EstimatedExperience);

public sealed record CyclicStoryOrderDecision(string Reason, ImmutableArray<CyclicStoryOrderCandidate> Candidates);

/// <summary>
/// Pure default-off candidate selection for a future cyclic story order submission. It never enters the activity,
/// writes an attempt ledger, consumes materials, rewards experience or sends recvOrderRwd. Candidates are at most
/// three normal or one highest-experience read-only proposals for further checks, never authorization.
/// </summary>
public static class CyclicStoryOrderCandidateRules
{
    public const long ActivityType = 4003;
    public const int ActivePhase = 2;
    public const int MaxCandidatesPerCycle = 3;

    public static CyclicStoryOrderDecision Evaluate(CyclicStoryOrderPolicy? policy, CyclicStoryOrderReadModel? model)
    {
        if (policy is null) return No("cyclic-story-policy-missing");
        if (!policy.SubmitEnabled) return No("cyclic-story-submit-disabled");
        if (model is null) return No("cyclic-story-model-missing");
        if (!model.ActivityExists) return No("cyclic-story-activity-missing");
        if (model.ActivityType != ActivityType) return No("cyclic-story-activity-type-invalid");
        if (model.Phase != ActivePhase) return No("cyclic-story-phase-not-active");
        if (!model.ServerTimeTrusted) return No("cyclic-story-time-untrusted");
        if (!model.SessionAndGuardAllows) return No("cyclic-story-session-or-guard-blocks");
        if (!model.MaterialAndResourceGuardAllows) return No("cyclic-story-resource-guard-blocks");
        if (model.BatchId is not > 0) return No("cyclic-story-batch-invalid");
        if (model.ExpOrderNum is not >= 0 || model.ExpOrderMax is not >= 0 || model.ExpOrderNum > model.ExpOrderMax)
            return No("cyclic-story-experience-quota-unknown");
        var remainingQuota = model.ExpOrderMax.Value - model.ExpOrderNum.Value;
        if (remainingQuota == 0) return No("cyclic-story-experience-quota-exhausted");
        if (model.Orders.IsDefault) return No("cyclic-story-order-model-invalid");
        var seen = new HashSet<long>();
        foreach (var order in model.Orders)
        {
            if (order is null || order.OrderIdx < 0 || !seen.Add(order.OrderIdx) || !Enum.IsDefined(order.Ready)
                || !Enum.IsDefined(order.CoolingDown) || order.RemainingCooldownMs is < 0 || order.EstimatedExperience is < 0)
                return No("cyclic-story-order-model-invalid");
        }
        if (policy.OnlyHighestExperience)
        {
            var best = model.Orders.Where(o => o.Ready == CyclicStoryFact.Yes && !o.AlreadyAttemptedThisCycle
                    && o.CoolingDown == CyclicStoryFact.No && o.RemainingCooldownMs == 0 && o.EstimatedExperience is >= 0)
                .OrderByDescending(o => o.EstimatedExperience!.Value).ThenBy(o => o.OrderIdx).FirstOrDefault();
            if (best is null) return No("cyclic-story-no-highest-experience-eligible-order");
            return new("cyclic-story-highest-experience-candidate-further-checks", ImmutableArray.Create(new CyclicStoryOrderCandidate(best.OrderIdx, best.EstimatedExperience)));
        }
        var limit = (int)Math.Min(MaxCandidatesPerCycle, remainingQuota);
        var candidates = model.Orders.Where(o => o.Ready == CyclicStoryFact.Yes && !o.AlreadyAttemptedThisCycle)
            .Take(limit).Select(o => new CyclicStoryOrderCandidate(o.OrderIdx, o.EstimatedExperience)).ToImmutableArray();
        return candidates.IsEmpty ? No("cyclic-story-no-eligible-order") : new("cyclic-story-candidates-further-checks", candidates);
    }

    private static CyclicStoryOrderDecision No(string reason) => new(reason, ImmutableArray<CyclicStoryOrderCandidate>.Empty);
}
