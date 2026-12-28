using MyGardenWorld.Rules.Cultivation;

namespace MyGardenWorld.Game.Cultivation;

public sealed record CultivationCooldownPreflightResult(bool Evaluated, string? Error, CultivationChainKind Chain, CultivationFailureCooldown? EffectiveCooldown, CultivationGateDecision? Decision);

/// <summary>
/// Read-only composition of the explicit cooldown file with the pure cultivation candidate gates. Only the named
/// chain is used and the caller's cooldown fact is ignored. The read is unleased and is not permission to send.
/// </summary>
public static class CultivationCooldownReadOnlyPreflight
{
    public static CultivationCooldownPreflightResult EvaluateStart(CultivationStartPolicy? policy, CultivationStartEvidence? evidence, CultivationCooldownFileStore? store)
    {
        var loaded = Load(store, CultivationChainKind.Start);
        if (loaded.Result is not null) return loaded.Result;
        var decision = evidence is null ? CultivationStartEligibilityRules.Evaluate(policy, null)
            : CultivationStartEligibilityRules.Evaluate(policy, evidence with { FailureBlockedUntilUnixMs = loaded.Cooldown!.BlockedUntilUnixMs });
        return new(true, null, CultivationChainKind.Start, loaded.Cooldown, decision);
    }

    public static CultivationCooldownPreflightResult EvaluateRecv(CultivationRecvPolicy? policy, CultivationRecvEvidence? evidence, CultivationCooldownFileStore? store)
    {
        var loaded = Load(store, CultivationChainKind.Recv);
        if (loaded.Result is not null) return loaded.Result;
        var decision = evidence is null ? CultivationRecvEligibilityRules.Evaluate(policy, null)
            : CultivationRecvEligibilityRules.Evaluate(policy, evidence with { FailureBlockedUntilUnixMs = loaded.Cooldown!.BlockedUntilUnixMs });
        return new(true, null, CultivationChainKind.Recv, loaded.Cooldown, decision);
    }

    public static CultivationCooldownPreflightResult EvaluateStartUnderLease(CultivationStartPolicy? policy, CultivationStartEvidence? evidence, CultivationCooldownFileStore? store)
    {
        var loaded = LoadUnderLease(store, CultivationChainKind.Start);
        if (loaded.Result is not null) return loaded.Result;
        var decision = evidence is null ? CultivationStartEligibilityRules.Evaluate(policy, null)
            : CultivationStartEligibilityRules.Evaluate(policy, evidence with { FailureBlockedUntilUnixMs = loaded.Cooldown!.BlockedUntilUnixMs });
        return new(true, null, CultivationChainKind.Start, loaded.Cooldown, decision);
    }

    public static CultivationCooldownPreflightResult EvaluateRecvUnderLease(CultivationRecvPolicy? policy, CultivationRecvEvidence? evidence, CultivationCooldownFileStore? store)
    {
        var loaded = LoadUnderLease(store, CultivationChainKind.Recv);
        if (loaded.Result is not null) return loaded.Result;
        var decision = evidence is null ? CultivationRecvEligibilityRules.Evaluate(policy, null)
            : CultivationRecvEligibilityRules.Evaluate(policy, evidence with { FailureBlockedUntilUnixMs = loaded.Cooldown!.BlockedUntilUnixMs });
        return new(true, null, CultivationChainKind.Recv, loaded.Cooldown, decision);
    }

    private static (CultivationCooldownPreflightResult? Result, CultivationFailureCooldown? Cooldown) Load(CultivationCooldownFileStore? store, CultivationChainKind chain)
    {
        if (store is null) return (new(false, "cultivation-cooldown-store-missing", chain, null, null), null);
        return LoadFromRead(store.Read(), chain);
    }

    private static (CultivationCooldownPreflightResult? Result, CultivationFailureCooldown? Cooldown) LoadUnderLease(CultivationCooldownFileStore? store, CultivationChainKind chain)
    {
        if (store is null) return (new(false, "cultivation-cooldown-store-missing", chain, null, null), null);
        using var lease = store.TryAcquireExclusiveLease(out var leaseError);
        if (lease is null) return (new(false, leaseError ?? "cultivation-cooldown-lock-unavailable", chain, null, null), null);
        return LoadFromRead(store.Read(), chain);
    }

    internal static (CultivationCooldownPreflightResult? Result, CultivationFailureCooldown? Cooldown) LoadFromRead(CultivationCooldownFileRead read, CultivationChainKind chain)
    {
        if (read.Status == CultivationCooldownFileStatus.Invalid) return (new(false, read.Error ?? "cultivation-cooldown-file-invalid", chain, null, null), null);
        var ledger = read.Status == CultivationCooldownFileStatus.Missing
            ? new CultivationCooldownLedger(CultivationFailureCooldownRules.Empty, CultivationFailureCooldownRules.Empty) : read.Ledger;
        if (!CultivationCooldownCodec.IsValid(ledger)) return (new(false, "cultivation-cooldown-ledger-invalid", chain, null, null), null);
        var validLedger = ledger!;
        return (null, chain == CultivationChainKind.Start ? validLedger.Start : validLedger.Recv);
    }
}
