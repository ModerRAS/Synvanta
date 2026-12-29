using System.Collections.Immutable;
using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.SpecialOrders;

namespace MyGardenWorld.Game.SpecialOrders;

/// <summary>Coordinator-facing narrow port for the special-order video failure cooldown file.</summary>
public interface ISpecialOrderVideoFailureCooldownStore
{
    SpecialOrderVideoFailureCooldownFileRead Read();
    ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage);
    void Write(ImmutableDictionary<SpecialOrderVideoCooldownKey, long> failures);
}
