using MyGardenWorld.Rules.FlowerUpgrade;

namespace MyGardenWorld.Game.FlowerUpgrade;

public sealed record FlowerUpgradeLedgerOperation(bool Accepted, string Reason, FlowerUpgradeGuardLedgerState? State);

/// <summary>Coordinates explicit-file ledger reads and durable transitions. It never sends or schedules requests.</summary>
public sealed class FlowerUpgradeGuardLedgerCoordinator
{
    private readonly FlowerUpgradeGuardLedgerFileStore _store;
    private readonly object _gate = new();

    public FlowerUpgradeGuardLedgerCoordinator(FlowerUpgradeGuardLedgerFileStore store)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
    }

    public string Path => _store.FullPath;

    public FlowerUpgradeLedgerOperation Read(long nowUnixMs, TimeZoneInfo timeZone)
    {
        ArgumentNullException.ThrowIfNull(timeZone);
        lock (_gate)
        {
            using var lease = _store.TryAcquireExclusiveLease(out var leaseError);
            if (lease is null) return new(false, leaseError ?? "flower-upgrade-ledger-lock-unavailable", null);
            var file = _store.Read();
            if (file.Status == FlowerUpgradeLedgerFileStatus.Invalid)
                return new(false, file.Error ?? "flower-upgrade-ledger-file-invalid", null);
            return ToOperation(FlowerUpgradeGuardLedgerRules.ReadDay(file.State, nowUnixMs, timeZone));
        }
    }

    public FlowerUpgradeLedgerOperation Reserve(long nowUnixMs, TimeZoneInfo timeZone, FlowerUpgradeCostRow? cost)
    {
        ArgumentNullException.ThrowIfNull(timeZone);
        lock (_gate)
        {
            using var lease = _store.TryAcquireExclusiveLease(out var leaseError);
            if (lease is null) return new(false, leaseError ?? "flower-upgrade-ledger-lock-unavailable", null);
            var file = _store.Read();
            if (file.Status == FlowerUpgradeLedgerFileStatus.Invalid)
                return new(false, file.Error ?? "flower-upgrade-ledger-file-invalid", null);
            var prepared = FlowerUpgradeGuardLedgerRules.Prepare(file.State, nowUnixMs, timeZone, cost);
            return prepared.Accepted && prepared.State is not null ? Persist(prepared) : ToOperation(prepared);
        }
    }

    public FlowerUpgradeLedgerOperation MarkInFlight(long nowUnixMs, TimeZoneInfo timeZone)
    {
        ArgumentNullException.ThrowIfNull(timeZone);
        lock (_gate)
        {
            using var lease = _store.TryAcquireExclusiveLease(out var leaseError);
            if (lease is null) return new(false, leaseError ?? "flower-upgrade-ledger-lock-unavailable", null);
            var read = ReadCurrentDay(nowUnixMs, timeZone, out var state);
            if (read is not null) return read;
            var transition = FlowerUpgradeGuardLedgerRules.MarkInFlight(state);
            return transition.Accepted ? Persist(transition) : ToOperation(transition);
        }
    }

    public FlowerUpgradeLedgerOperation Settle(FlowerUpgradeLedgerPhase outcome, long nowUnixMs, TimeZoneInfo timeZone)
    {
        ArgumentNullException.ThrowIfNull(timeZone);
        lock (_gate)
        {
            using var lease = _store.TryAcquireExclusiveLease(out var leaseError);
            if (lease is null) return new(false, leaseError ?? "flower-upgrade-ledger-lock-unavailable", null);
            var read = ReadCurrentDay(nowUnixMs, timeZone, out var state);
            if (read is not null) return read;
            var transition = FlowerUpgradeGuardLedgerRules.Settle(state, outcome);
            return transition.Accepted ? Persist(transition) : ToOperation(transition);
        }
    }

    private FlowerUpgradeLedgerOperation? ReadCurrentDay(long nowUnixMs, TimeZoneInfo timeZone, out FlowerUpgradeGuardLedgerState? state)
    {
        state = null;
        var file = _store.Read();
        if (file.Status != FlowerUpgradeLedgerFileStatus.Valid || file.State is null)
            return new(false, file.Error ?? "flower-upgrade-ledger-unavailable", null);
        var day = FlowerUpgradeGuardLedgerRules.ReadDay(file.State, nowUnixMs, timeZone);
        if (!day.Accepted) return ToOperation(day);
        state = day.State;
        return null;
    }

    private static FlowerUpgradeLedgerOperation ToOperation(FlowerUpgradeLedgerTransition transition) =>
        new(transition.Accepted, transition.Reason, transition.State);

    private FlowerUpgradeLedgerOperation Persist(FlowerUpgradeLedgerTransition transition)
    {
        try { _store.Write(transition.State!); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            return new(false, "flower-upgrade-ledger-write-failed", null);
        }
        return new(true, transition.Reason, transition.State);
    }
}
