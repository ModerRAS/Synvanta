using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Decisions;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.State;

namespace MyGardenWorld.Game.Pearl;

public static class PearlDailyFreeGameContracts
{
    public static readonly SourceId Source = new("my-garden-world");
    public static readonly StateSchemaRef StateSchema = new(new StateSchemaId("mygarden.pearl.dailyfree"), 1);
    public static readonly NormalizerRef Normalizer = new("mygarden.pearl.dailyfree.normalizer", 1);
    public static readonly DomainContractRef ArgumentContract = new("mygarden.pearl.dailyfree.arguments", 1);
    public static readonly DomainContractRef PreconditionContract = new("mygarden.pearl.dailyfree.eligible", 1);
    public static readonly DomainContractRef EffectContract = new("mygarden.pearl.dailyfree.effects", 1);
    public static readonly ActionType ClaimAction = new("mygarden.pearl.dailyfree");
    public static readonly PolicyRef StrategyPolicy = new("mygarden.pearl.dailyfree.strategy", 1);
    public static readonly PolicyRef VerifierPolicy = new("mygarden.pearl.dailyfree.verifier", 1);
    public static readonly StatePath LedgerDatePath = StatePath.ForField("recvDailyDate");
    public const string ProtocolVersion = "mygarden.pearl.dailyfree.v1";
    public const string PayloadContentType = "application/json";
    public const string EffectKind = "mygarden.pearl.dailyfree.date-advance";
}
