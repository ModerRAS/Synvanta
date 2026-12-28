using MyGardenWorld.Rules.Cultivation;

namespace MyGardenWorld.Game.Cultivation;

public sealed record CultivationAttemptPreflightResult(bool Evaluated, string? Error, CultivationChainKind Chain, CultivationAttemptState? State, CultivationGateDecision? Decision);

/// <summary>
/// Read-only composition of the explicit attempt file with the pure start/recv gates. Persisted counts and pending
/// state override caller claims. Still not a reservation, dispatch permission, clock or evidence of delivery.
/// </summary>
public static class CultivationAttemptReadOnlyPreflight
{
    public static CultivationAttemptPreflightResult EvaluateStart(CultivationStartPolicy? policy, CultivationStartEvidence? evidence, CultivationAttemptFileStore? store)
    {
        var loaded = Load(store, CultivationChainKind.Start);
        if (loaded.Result is not null) return loaded.Result;
        var state = loaded.State!;
        var decision = evidence is null ? CultivationStartEligibilityRules.Evaluate(policy, null)
            : CultivationStartEligibilityRules.Evaluate(policy, evidence with
            {
                AttemptsThisRound = state.AttemptsThisRound, AttemptsToday = state.AttemptsToday,
                PendingOrUnknownAttemptBlocks = state.PendingFlowerId is not null,
            });
        return new(true, null, CultivationChainKind.Start, state, decision);
    }

    public static CultivationAttemptPreflightResult EvaluateRecv(CultivationRecvPolicy? policy, CultivationRecvEvidence? evidence, CultivationAttemptFileStore? store)
    {
        var loaded = Load(store, CultivationChainKind.Recv);
        if (loaded.Result is not null) return loaded.Result;
        var state = loaded.State!;
        var decision = evidence is null ? CultivationRecvEligibilityRules.Evaluate(policy, null)
            : CultivationRecvEligibilityRules.Evaluate(policy, evidence with
            {
                AttemptsThisRound = state.AttemptsThisRound,
                PendingOrUnknownAttemptBlocks = state.PendingFlowerId is not null,
            });
        return new(true, null, CultivationChainKind.Recv, state, decision);
    }

    public static CultivationAttemptPreflightResult EvaluateStartUnderLease(CultivationStartPolicy? policy, CultivationStartEvidence? evidence, CultivationAttemptFileStore? store)
    {
        var loaded = LoadUnderLease(store, CultivationChainKind.Start);
        if (loaded.Result is not null) return loaded.Result;
        var state = loaded.State!;
        var decision = evidence is null ? CultivationStartEligibilityRules.Evaluate(policy, null)
            : CultivationStartEligibilityRules.Evaluate(policy, evidence with
            {
                AttemptsThisRound = state.AttemptsThisRound, AttemptsToday = state.AttemptsToday,
                PendingOrUnknownAttemptBlocks = state.PendingFlowerId is not null,
            });
        return new(true, null, CultivationChainKind.Start, state, decision);
    }

    public static CultivationAttemptPreflightResult EvaluateRecvUnderLease(CultivationRecvPolicy? policy, CultivationRecvEvidence? evidence, CultivationAttemptFileStore? store)
    {
        var loaded = LoadUnderLease(store, CultivationChainKind.Recv);
        if (loaded.Result is not null) return loaded.Result;
        var state = loaded.State!;
        var decision = evidence is null ? CultivationRecvEligibilityRules.Evaluate(policy, null)
            : CultivationRecvEligibilityRules.Evaluate(policy, evidence with
            {
                AttemptsThisRound = state.AttemptsThisRound,
                PendingOrUnknownAttemptBlocks = state.PendingFlowerId is not null,
            });
        return new(true, null, CultivationChainKind.Recv, state, decision);
    }

    private static (CultivationAttemptPreflightResult? Result, CultivationAttemptState? State) Load(CultivationAttemptFileStore? store, CultivationChainKind chain)
    {
        if (store is null) return (new(false, "cultivation-attempt-store-missing", chain, null, null), null);
        return LoadFromRead(store.Read(), chain);
    }

    private static (CultivationAttemptPreflightResult? Result, CultivationAttemptState? State) LoadUnderLease(CultivationAttemptFileStore? store, CultivationChainKind chain)
    {
        if (store is null) return (new(false, "cultivation-attempt-store-missing", chain, null, null), null);
        using var lease = store.TryAcquireExclusiveLease(out var leaseError);
        if (lease is null) return (new(false, leaseError ?? "cultivation-attempt-lock-unavailable", chain, null, null), null);
        return LoadFromRead(store.Read(), chain);
    }

    internal static (CultivationAttemptPreflightResult? Result, CultivationAttemptState? State) LoadFromRead(CultivationAttemptFileRead read, CultivationChainKind chain)
    {
        if (read.Status == CultivationAttemptFileStatus.Invalid) return (new(false, read.Error ?? "cultivation-attempt-file-invalid", chain, null, null), null);
        var state = read.Status == CultivationAttemptFileStatus.Missing ? CultivationAttemptRules.Empty(chain) : read.State;
        if (!CultivationAttemptRules.IsValid(state)) return (new(false, "cultivation-attempt-state-invalid", chain, null, null), null);
        if (state!.Kind != chain) return (new(false, "cultivation-attempt-kind-mismatch", chain, null, null), null);
        return (null, state);
    }
}
