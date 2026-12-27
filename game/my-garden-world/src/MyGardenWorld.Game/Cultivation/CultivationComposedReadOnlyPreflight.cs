using MyGardenWorld.Rules.Cultivation;

namespace MyGardenWorld.Game.Cultivation;

public sealed record CultivationComposedPreflightResult(bool Evaluated, string? Error, CultivationChainKind Chain, CultivationAttemptState? AttemptState, CultivationFailureCooldown? EffectiveCooldown, CultivationGateDecision? Decision);

/// <summary>
/// Read-only sequential composition of the cooldown file and attempt file for the named chain. Each file is
/// validated first; neither read is leased, atomic with the other or proof of real server state or permission.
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

    public static CultivationComposedPreflightResult EvaluateRecv(CultivationRecvPolicy? policy, CultivationRecvEvidence? evidence, CultivationAttemptFileStore? attemptStore, CultivationCooldownFileStore? cooldownStore)
    {
        var cooldown = CultivationCooldownReadOnlyPreflight.EvaluateRecv(policy, evidence, cooldownStore);
        if (!cooldown.Evaluated) return new(false, cooldown.Error, CultivationChainKind.Recv, null, null, null);
        var adjusted = evidence is null ? null : evidence with { FailureBlockedUntilUnixMs = cooldown.EffectiveCooldown!.BlockedUntilUnixMs };
        var attempt = CultivationAttemptReadOnlyPreflight.EvaluateRecv(policy, adjusted, attemptStore);
        if (!attempt.Evaluated) return new(false, attempt.Error, CultivationChainKind.Recv, null, cooldown.EffectiveCooldown, null);
        return new(true, null, CultivationChainKind.Recv, attempt.State, cooldown.EffectiveCooldown, attempt.Decision);
    }
}
