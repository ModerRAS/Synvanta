using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Decisions;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.State;

namespace MyGardenWorld.Game.Collection;

/// <summary>Stable identifiers for the narrow collection-claim projection. Requests contain only type.</summary>
public static class CollectionGameContracts
{
    public static readonly SourceId Source = new("my-garden-world");
    public static readonly StateSchemaRef StateSchema = new(new StateSchemaId("mygarden.collection"), 1);
    public static readonly NormalizerRef Normalizer = new("mygarden.collection.normalizer", 1);
    public static readonly DomainContractRef ArgumentContract = new("mygarden.collection.arguments", 1);
    public static readonly DomainContractRef PreconditionContract = new("mygarden.collection.eligible", 1);
    public static readonly DomainContractRef EffectContract = new("mygarden.collection.effects", 1);
    public static readonly ActionType ClaimAction = new("mygarden.collection.recv");
    public static readonly PolicyRef StrategyPolicy = new("mygarden.collection.strategy", 1);
    public static readonly PolicyRef VerifierPolicy = new("mygarden.collection.verifier", 1);

    public const string ProtocolVersion = "mygarden.collection.v1";
    public const string PayloadContentType = "application/json";
    public const string ClaimEffectKind = "mygarden.collection.recv-transition";

    public static StatePath LinePath(long type) => StatePath.ForField(LineField(type));
    public static string LineField(long type) => "line" + type.ToString(System.Globalization.CultureInfo.InvariantCulture);
}
