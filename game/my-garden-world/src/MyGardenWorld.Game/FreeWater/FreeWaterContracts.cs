using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Decisions;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.State;

namespace MyGardenWorld.Game.FreeWater;

public static class FreeWaterGameContracts
{
    public static readonly SourceId Source = new("my-garden-world");
    public static readonly StateSchemaRef StateSchema = new(new StateSchemaId("mygarden.freewater"), 1);
    public static readonly NormalizerRef Normalizer = new("mygarden.freewater.normalizer", 1);
    public static readonly DomainContractRef ArgumentContract = new("mygarden.freewater.arguments", 1);
    public static readonly DomainContractRef PreconditionContract = new("mygarden.freewater.eligible", 1);
    public static readonly DomainContractRef EffectContract = new("mygarden.freewater.effects", 1);
    public static readonly ActionType RecvAction = new("mygarden.freewater.recv");
    public static readonly PolicyRef StrategyPolicy = new("mygarden.freewater.strategy", 1);
    public static readonly PolicyRef VerifierPolicy = new("mygarden.freewater.verifier", 1);
    public static readonly StatePath WaterPath = StatePath.ForField("water");
    public static readonly StatePath RTimePath = StatePath.ForField("rTime");
    public static readonly StatePath RecvIdxPath = StatePath.ForField("recvIdx");
    public const string ProtocolVersion = "mygarden.freewater.v1";
    public const string PayloadContentType = "application/json";
    public const string EffectKind = "mygarden.freewater.recv-evidence";
}
