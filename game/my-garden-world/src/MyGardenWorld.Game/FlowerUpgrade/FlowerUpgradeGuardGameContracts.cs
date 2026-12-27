using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Decisions;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.State;

namespace MyGardenWorld.Game.FlowerUpgrade;

/// <summary>Engine-facing names for flower-upgrade guard projection and read-only verification. An internal action type is not a transport route or dispatch authorization.</summary>
public static class FlowerUpgradeGuardGameContracts
{
    public static readonly SourceId Source = new("my-garden-world");
    public static readonly StateSchemaRef StateSchema = new(new StateSchemaId("mygarden.flower-upgrade.guard"), 1);
    public static readonly NormalizerRef Normalizer = new("mygarden.flower-upgrade.guard.normalizer", 1);
    public static readonly DomainContractRef ArgumentContract = new("mygarden.flower-upgrade.guard.arguments", 1);
    public static readonly DomainContractRef PreconditionContract = new("mygarden.flower-upgrade.guard.preconditions", 1);
    public static readonly DomainContractRef EffectContract = new("mygarden.flower-upgrade.guard.effects", 1);
    public static readonly ActionType UpgradeAction = new("mygarden.flower.upgrade");
    public static readonly PolicyRef VerifierPolicy = new("mygarden.flower-upgrade.guard.verifier", 1);
    public const string EffectKind = "mygarden.flower.upgrade.level-evidence";
    public static readonly StatePath SyncPath = StatePath.ForField("sync");
    public const string ProtocolVersion = "mygarden.flower-upgrade.guard.v1";
    public const string PayloadContentType = "application/json";
}
