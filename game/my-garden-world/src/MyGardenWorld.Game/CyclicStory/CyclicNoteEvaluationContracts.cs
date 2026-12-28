using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Decisions;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.State;

namespace MyGardenWorld.Game.CyclicStory;

/// <summary>
/// Evaluation-only contract identifiers for the cyclic-note attempt ledger projection.
/// The <see cref="EvaluateAction"/> type exists only so catalog, precondition and verifier
/// evaluation can be exercised; no strategy, executor or transport is registered for it.
/// </summary>
public static class CyclicNoteEvaluationContracts
{
    public static readonly SourceId Source = new("my-garden-world");
    public static readonly StateSchemaRef StateSchema = new(new StateSchemaId("mygarden.cyclicnote.ledger"), 1);
    public static readonly NormalizerRef Normalizer = new("mygarden.cyclicnote.ledger.normalizer", 1);
    public static readonly NormalizerRef ReceiptNormalizer = new("mygarden.cyclicnote.receipt.normalizer", 1);
    public static readonly DomainContractRef ArgumentContract = new("mygarden.cyclicnote.ledger.arguments", 1);
    public static readonly DomainContractRef PreconditionContract = new("mygarden.cyclicnote.ledger.eligible", 1);
    public static readonly DomainContractRef EffectContract = new("mygarden.cyclicnote.ledger.effects", 1);
    public static readonly DomainContractRef ReceiptContract = new("mygarden.cyclicnote.ledger.receipt", 1);
    public const string ReceiptEventType = "mygarden.cyclicnote.ledger.reward-receipt";
    public static readonly ActionType EvaluateAction = new("mygarden.cyclicnote.ledger.evaluate");
    public static readonly PolicyRef VerifierPolicy = new("mygarden.cyclicnote.ledger.verifier", 1);
    public static readonly StatePath LedgerJsonPath = StatePath.ForField("ledgerJson");
    public const string ProtocolVersion = "mygarden.cyclicnote.ledger.v1";
    public const string PayloadContentType = "application/json";
    public const string EffectKind = "mygarden.cyclicnote.ledger-evaluation";
}
