using MyGardenWorld.Rules.FlowerUpgrade;
using Synvanta.Automation.Contracts.Runtime;

namespace MyGardenWorld.Game.FlowerUpgrade;

/// <summary>
/// Supplied by the run supervisor; this source does not persist, reset, or infer run boundaries.
/// A null cooldown means no known rejection cooldown. Implementations must fail rather than guess.
/// </summary>
public interface IFlowerUpgradeGuardRunEvidenceSource
{
    int ReadUpgradesThisRun();
    FlowerUpgradeRejectionCooldown? ReadCooldown();
}

/// <summary>
/// Read-only bridge from the explicit-file ledger coordinator into engine precondition evidence.
/// It never reserves, settles, creates a missing file, or resets run evidence. Run evidence may be supplied by a persisted rejection-cooldown reader (<see cref="FlowerUpgradeGuardCooldownFileStore.AsReader"/>), whose reads take the cooldown store's exclusive lease.
/// </summary>
public sealed class FlowerUpgradeGuardFileStateSource : IFlowerUpgradeGuardStateSource
{
    private readonly FlowerUpgradeGuardLedgerCoordinator _coordinator;
    private readonly IFlowerUpgradeGuardRunEvidenceSource _runEvidence;
    private readonly IClock _clock;
    private readonly TimeZoneInfo _timeZone;

    public FlowerUpgradeGuardFileStateSource(FlowerUpgradeGuardLedgerCoordinator coordinator,
        IFlowerUpgradeGuardRunEvidenceSource runEvidence, IClock clock, TimeZoneInfo timeZone)
    {
        _coordinator = coordinator ?? throw new ArgumentNullException(nameof(coordinator));
        _runEvidence = runEvidence ?? throw new ArgumentNullException(nameof(runEvidence));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _timeZone = timeZone ?? throw new ArgumentNullException(nameof(timeZone));
    }

    public FlowerUpgradeGuardRuntimeState? Read()
    {
        var nowMs = _clock.UtcNow.Value.ToUnixTimeMilliseconds();
        var read = _coordinator.Read(nowMs, _timeZone);
        if (!read.Accepted || read.State is null) return null;
        var upgradesThisRun = _runEvidence.ReadUpgradesThisRun();
        var cooldown = _runEvidence.ReadCooldown();
        return new(upgradesThisRun, read.State.AttemptsToday, read.State.GoldSpentToday, read.State, cooldown);
    }
}
