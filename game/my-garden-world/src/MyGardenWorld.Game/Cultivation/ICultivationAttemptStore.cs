using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.Cultivation;

namespace MyGardenWorld.Game.Cultivation;

/// <summary>Consumer-owned narrow port for the cultivation attempt coordination workflow: lease, read and write only.</summary>
public interface ICultivationAttemptStore : ICultivationAttemptStoreRead
{
    ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage);
    void Write(CultivationAttemptState state);
}
