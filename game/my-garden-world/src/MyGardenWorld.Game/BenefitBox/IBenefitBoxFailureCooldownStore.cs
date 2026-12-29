using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.BenefitBox;

namespace MyGardenWorld.Game.BenefitBox;

/// <summary>Consumer-owned narrow port for the benefit-box failure cooldown coordination workflow. It
/// exposes only the storage operations the coordinator actually uses.</summary>
public interface IBenefitBoxFailureCooldownStore
{
    BenefitBoxFailureCooldownFileRead Read();

    /// <summary>Acquires the workflow-wide exclusive lease; returning null means busy/unavailable.</summary>
    ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage);

    void Write(BenefitBoxFailureCooldown cooldown);
}