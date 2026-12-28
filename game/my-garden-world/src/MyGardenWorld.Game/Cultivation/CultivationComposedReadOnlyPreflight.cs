using MyGardenWorld.Rules.Cultivation;

namespace MyGardenWorld.Game.Cultivation;

public sealed record CultivationComposedPreflightResult(bool Evaluated, string? Error, CultivationChainKind Chain, CultivationAttemptState? AttemptState, CultivationFailureCooldown? EffectiveCooldown, CultivationGateDecision? Decision);

/// <summary>
/// Read-only composition of the cooldown file and attempt file for the named chain. The plain variants validate
/// each file first but neither read is leased or atomic with the other. The UnderLease variants acquire both
/// file leases in a fixed order (cooldown, then attempt) and take both reads while both leases are held, so a
/// concurrent coordinator cannot interleave a write between the two reads. A busy lease is not evaluated. Neither
/// variant is proof of real server state or permission.
/// </summary>
public static class CultivationComposedReadOnlyPreflight
{
    public static CultivationComposedPreflightResult EvaluateStart(CultivationStartPolicy? policy, CultivationStartEvidence? evidence, CultivationAttemptFileStore? attemptStore, CultivationCooldownFileStore? cooldownStore)
    {
        var cooldown = CultivationCooldownReadOnlyPreflight.EvaluateStart(policy, evidence, cooldownStore);
        if (!cooldown.Evaluated) return new(false, cooldown.Error, CultivationChainKind.Start, null, null, null);
        var adjusted = evidence is null ? null : evidence with { FailureBlockedUntilUnixMs = cooldown.EffectiveCooldown!.BlockedUntilUnixMs };
        var attempt = CultivationAttemptReadOnlyPreflight.EvaluateStart(policy, adjusted, attemptStore);
        if (!attempt.Evaluated) return new(false, attempt.Error, CultivationChainKind.Start, null, cooldown.EffectiveCooldown, null);
        return new(true, null, CultivationChainKind.Start, attempt.State, cooldown.EffectiveCooldown, attempt.Decision);
    }

    public static CultivationComposedPreflightResult EvaluateStartUnderLease(CultivationStartPolicy? policy, CultivationStartEvidence? evidence, CultivationAttemptFileStore? attemptStore, CultivationCooldownFileStore? cooldownStore)
    {
        if (cooldownStore is null) return new(false, "cultivation-cooldown-store-missing", CultivationChainKind.Start, null, null, null);
        if (attemptStore is null) return new(false, "cultivation-attempt-store-missing", CultivationChainKind.Start, null, null, null);
        using var cooldownLease = cooldownStore.TryAcquireExclusiveLease(out var cooldownLeaseError);
        if (cooldownLease is null) return new(false, cooldownLeaseError ?? "cultivation-cooldown-lock-unavailable", CultivationChainKind.Start, null, null, null);
        using var attemptLease = attemptStore.TryAcquireExclusiveLease(out var attemptLeaseError);
        if (attemptLease is null) return new(false, attemptLeaseError ?? "cultivation-attempt-lock-unavailable", CultivationChainKind.Start, null, null, null);
        var (cooldownResult, effectiveCooldown) = CultivationCooldownReadOnlyPreflight.LoadFromRead(cooldownStore.Read(), CultivationChainKind.Start);
        if (cooldownResult is not null) return new(false, cooldownResult.Error, CultivationChainKind.Start, null, null, null);
        var (attemptResult, state) = CultivationAttemptReadOnlyPreflight.LoadFromRead(attemptStore.Read(), CultivationChainKind.Start);
        if (attemptResult is not null) return new(false, attemptResult.Error, CultivationChainKind.Start, null, effectiveCooldown, null);
        var decision = evidence is null ? CultivationStartEligibilityRules.Evaluate(policy, null)
            : CultivationStartEligibilityRules.Evaluate(policy, evidence with
            {
                FailureBlockedUntilUnixMs = effectiveCooldown!.BlockedUntilUnixMs,
                AttemptsThisRound = state!.AttemptsThisRound, AttemptsToday = state.AttemptsToday,
                PendingOrUnknownAttemptBlocks = state.PendingFlowerId is not null,
            });
        return new(true, null, CultivationChainKind.Start, state, effectiveCooldown, decision);
    }

    public static CultivationComposedPreflightResult EvaluateRecv(CultivationRecvPolicy? policy, CultivationRecvEvidence? evidence, CultivationAttemptFileStore? attemptStore, CultivationCooldownFileStore? cooldownStore)
    {
        var cooldown = CultivationCooldownReadOnlyPreflight.EvaluateRecv(policy, evidence, cooldownStore);
        if (!cooldown.Evaluated) return new(false, cooldown.Error, CultivationChainKind.Recv, null, null, null);
        var adjusted = evidence is null ? null : evidence with { FailureBlockedUntilUnixMs = cooldown.EffectiveCooldown!.BlockedUntilUnixMs };
        var attempt = CultivationAttemptReadOnlyPreflight.EvaluateRecv(policy, adjusted, attemptStore);
        if (!attempt.Evaluated) return new(false, attempt.Error, CultivationChainKind.Recv, null, cooldown.EffectiveCooldown, null);
        return new(true, null, CultivationChainKind.Recv, attempt.State, cooldown.EffectiveCooldown, attempt.Decision);
    }

    public static CultivationComposedPreflightResult EvaluateRecvUnderLease(CultivationRecvPolicy? policy, CultivationRecvEvidence? evidence, CultivationAttemptFileStore? attemptStore, CultivationCooldownFileStore? cooldownStore)
    {
        if (cooldownStore is null) return new(false, "cultivation-cooldown-store-missing", CultivationChainKind.Recv, null, null, null);
        if (attemptStore is null) return new(false, "cultivation-attempt-store-missing", CultivationChainKind.Recv, null, null, null);
        using var cooldownLease = cooldownStore.TryAcquireExclusiveLease(out var cooldownLeaseError);
        if (cooldownLease is null) return new(false, cooldownLeaseError ?? "cultivation-cooldown-lock-unavailable", CultivationChainKind.Recv, null, null, null);
        using var attemptLease = attemptStore.TryAcquireExclusiveLease(out var attemptLeaseError);
        if (attemptLease is null) return new(false, attemptLeaseError ?? "cultivation-attempt-lock-unavailable", CultivationChainKind.Recv, null, null, null);
        var (cooldownResult, effectiveCooldown) = CultivationCooldownReadOnlyPreflight.LoadFromRead(cooldownStore.Read(), CultivationChainKind.Recv);
        if (cooldownResult is not null) return new(false, cooldownResult.Error, CultivationChainKind.Recv, null, null, null);
        var (attemptResult, state) = CultivationAttemptReadOnlyPreflight.LoadFromRead(attemptStore.Read(), CultivationChainKind.Recv);
        if (attemptResult is not null) return new(false, attemptResult.Error, CultivationChainKind.Recv, null, effectiveCooldown, null);
        var decision = evidence is null ? CultivationRecvEligibilityRules.Evaluate(policy, null)
            : CultivationRecvEligibilityRules.Evaluate(policy, evidence with
            {
                FailureBlockedUntilUnixMs = effectiveCooldown!.BlockedUntilUnixMs,
                AttemptsThisRound = state!.AttemptsThisRound,
                PendingOrUnknownAttemptBlocks = state.PendingFlowerId is not null,
            });
        return new(true, null, CultivationChainKind.Recv, state, effectiveCooldown, decision);
    }
}
