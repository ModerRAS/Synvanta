using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.State;

namespace MyGardenWorld.Game.FlowerUpgrade;

/// <summary>Engine observation projection names for flower-upgrade guard inputs. No action or dispatch contract is implied.</summary>
public static class FlowerUpgradeGuardGameContracts
{
    public static readonly SourceId Source = new("my-garden-world");
    public static readonly StateSchemaRef StateSchema = new(new StateSchemaId("mygarden.flower-upgrade.guard"), 1);
    public static readonly NormalizerRef Normalizer = new("mygarden.flower-upgrade.guard.normalizer", 1);
    public static readonly DomainContractRef ArgumentContract = new("mygarden.flower-upgrade.guard.arguments", 1);
    public static readonly DomainContractRef PreconditionContract = new("mygarden.flower-upgrade.guard.preconditions", 1);
    public static readonly StatePath SyncPath = StatePath.ForField("sync");
    public const string ProtocolVersion = "mygarden.flower-upgrade.guard.v1";
    public const string PayloadContentType = "application/json";
}
