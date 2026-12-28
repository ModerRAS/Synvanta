using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Decisions;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.State;

namespace MyGardenWorld.Game.CyclicStory;

/// <summary>
/// Evaluation-only contract identifiers for the cyclic-story attempt ledger projection.
/// The <see cref="EvaluateAction"/> type exists only so catalog, precondition and verifier
/// evaluation can be exercised; no strategy, executor or transport is registered for it.
/// </summary>
public static class CyclicStoryEvaluationContracts
{
    public static readonly SourceId Source = new("my-garden-world");
    public static readonly StateSchemaRef StateSchema = new(new StateSchemaId("mygarden.cyclicstory.ledger"), 1);
    public static readonly NormalizerRef Normalizer = new("mygarden.cyclicstory.ledger.normalizer", 1);
    public static readonly NormalizerRef ReceiptNormalizer = new("mygarden.cyclicstory.receipt.normalizer", 1);
    public static readonly DomainContractRef ArgumentContract = new("mygarden.cyclicstory.ledger.arguments", 1);
    public static readonly DomainContractRef PreconditionContract = new("mygarden.cyclicstory.ledger.eligible", 1);
    public static readonly DomainContractRef EffectContract = new("mygarden.cyclicstory.ledger.effects", 1);
    public static readonly DomainContractRef ReceiptContract = new("mygarden.cyclicstory.ledger.receipt", 1);
    public const string ReceiptEventType = "mygarden.cyclicstory.ledger.reward-receipt";
    public static readonly ActionType EvaluateAction = new("mygarden.cyclicstory.ledger.evaluate");
    public static readonly PolicyRef VerifierPolicy = new("mygarden.cyclicstory.ledger.verifier", 1);
    public static readonly StatePath LedgerJsonPath = StatePath.ForField("ledgerJson");
    public const string ProtocolVersion = "mygarden.cyclicstory.ledger.v1";
    public const string PayloadContentType = "application/json";
    public const string EffectKind = "mygarden.cyclicstory.ledger-evaluation";
}