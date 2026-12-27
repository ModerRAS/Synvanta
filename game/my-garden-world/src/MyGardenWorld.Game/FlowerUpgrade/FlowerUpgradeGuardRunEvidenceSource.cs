using MyGardenWorld.Rules.FlowerUpgrade;

namespace MyGardenWorld.Game.FlowerUpgrade;

/// <summary>
/// In-memory per-run attempt budget. Increment and reset are explicit caller actions; neither is persisted or automatic.
/// This does not reserve the durable ledger and must not be used as send authorization.
/// </summary>
public sealed class FlowerUpgradeGuardRunCounter
{
    private int _upgradesThisRun;

    public int Value => Volatile.Read(ref _upgradesThisRun);

    public bool TryRecordAttempt(int maxPerRun)
    {
        if (maxPerRun < 1) return false;
        while (true)
        {
            var current = Volatile.Read(ref _upgradesThisRun);
            if (current < 0 || current >= maxPerRun) return false;
            if (Interlocked.CompareExchange(ref _upgradesThisRun, current + 1, current) == current) return true;
        }
    }

    /// <summary>Starts a fresh in-memory run. The caller must ensure no earlier run's action is still in flight.</summary>
    public void ResetForNewRun() => Interlocked.Exchange(ref _upgradesThisRun, 0);
}

/// <summary>Composes an in-memory run counter with a supplied cooldown reader for engine precondition evidence.</summary>
public sealed class FlowerUpgradeGuardRunEvidenceSource : IFlowerUpgradeGuardRunEvidenceSource
{
    private readonly FlowerUpgradeGuardRunCounter _counter;
    private readonly IFlowerUpgradeGuardCooldownReader _cooldowns;

    public FlowerUpgradeGuardRunEvidenceSource(FlowerUpgradeGuardRunCounter counter, IFlowerUpgradeGuardCooldownReader cooldowns)
    {
        _counter = counter ?? throw new ArgumentNullException(nameof(counter));
        _cooldowns = cooldowns ?? throw new ArgumentNullException(nameof(cooldowns));
    }

    public int ReadUpgradesThisRun() => _counter.Value;

    public FlowerUpgradeRejectionCooldown? ReadCooldown() => _cooldowns.Read();
}
