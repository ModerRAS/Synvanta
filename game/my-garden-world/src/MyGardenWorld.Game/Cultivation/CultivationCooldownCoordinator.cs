using MyGardenWorld.Rules.Cultivation;

namespace MyGardenWorld.Game.Cultivation;

public enum CultivationCooldownCoordinatorStatus { Applied = 0, Rejected = 1, Unavailable = 2, PersistenceFailed = 3, PersistenceUnverified = 4 }

public sealed record CultivationCooldownCoordinatorResult(CultivationCooldownCoordinatorStatus Status, string Reason, CultivationCooldownLedger? Ledger);

/// <summary>
/// Applies only explicitly supplied rejection or authoritative-success calls to one chain under the store's
/// cooperating OS lease. It does not classify responses, schedule retries, read clocks or dispatch requests.
/// </summary>
public sealed class CultivationCooldownCoordinator
{
    private readonly CultivationCooldownFileStore _store;
    public CultivationCooldownCoordinator(CultivationCooldownFileStore store) => _store = store ?? throw new ArgumentNullException(nameof(store));

    public CultivationCooldownCoordinatorResult RecordBusinessRejection(CultivationChainKind chain, long nowUnixMs) =>
        Execute(chain, cooldown => CultivationFailureCooldownRules.RecordBusinessRejection(cooldown, nowUnixMs));

    public CultivationCooldownCoordinatorResult RecordAuthoritativeSuccess(CultivationChainKind chain) =>
        Execute(chain, CultivationFailureCooldownRules.RecordAuthoritativeSuccess);

    private CultivationCooldownCoordinatorResult Execute(CultivationChainKind chain, Func<CultivationFailureCooldown, CultivationCooldownTransition> transition)
    {
        if (chain is not (CultivationChainKind.Start or CultivationChainKind.Recv))
            return new(CultivationCooldownCoordinatorStatus.Rejected, "cultivation-cooldown-chain-invalid", null);
        using var lease = _store.TryAcquireExclusiveLease(out var leaseError);
        if (lease is null) return new(CultivationCooldownCoordinatorStatus.Unavailable, leaseError ?? "cultivation-cooldown-lock-unavailable", null);
        var read = _store.Read();
        if (read.Status == CultivationCooldownFileStatus.Invalid) return new(CultivationCooldownCoordinatorStatus.Unavailable, read.Error ?? "cultivation-cooldown-file-invalid", null);
        var ledger = read.Status == CultivationCooldownFileStatus.Missing
            ? new CultivationCooldownLedger(CultivationFailureCooldownRules.Empty, CultivationFailureCooldownRules.Empty)
            : read.Ledger!;
        if (!CultivationCooldownCodec.IsValid(ledger)) return new(CultivationCooldownCoordinatorStatus.Unavailable, "cultivation-cooldown-state-invalid", null);
        var current = chain == CultivationChainKind.Start ? ledger.Start : ledger.Recv;
        var changed = transition(current);
        if (!changed.Accepted) return new(CultivationCooldownCoordinatorStatus.Rejected, changed.Reason, ledger);
        var next = chain == CultivationChainKind.Start
            ? new CultivationCooldownLedger(changed.State, ledger.Recv)
            : new CultivationCooldownLedger(ledger.Start, changed.State);
        if (Equals(next, ledger)) return new(CultivationCooldownCoordinatorStatus.Applied, changed.Reason, next);
        try { _store.Write(next); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        { return new(CultivationCooldownCoordinatorStatus.PersistenceFailed, "cultivation-cooldown-persist-failed", null); }
        var verify = _store.Read();
        if (verify.Status != CultivationCooldownFileStatus.Valid || !Equals(verify.Ledger, next))
            return new(CultivationCooldownCoordinatorStatus.PersistenceUnverified, "cultivation-cooldown-persist-unverified", null);
        return new(CultivationCooldownCoordinatorStatus.Applied, changed.Reason, next);
    }
}
