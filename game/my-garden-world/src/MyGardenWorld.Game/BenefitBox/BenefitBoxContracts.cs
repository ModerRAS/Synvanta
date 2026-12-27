using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Decisions;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.State;

namespace MyGardenWorld.Game.BenefitBox;

public static class BenefitBoxGameContracts
{
    public static readonly SourceId Source = new("my-garden-world");
    public static readonly StateSchemaRef StateSchema = new(new StateSchemaId("mygarden.benefitbox"), 1);
    public static readonly NormalizerRef Normalizer = new("mygarden.benefitbox.normalizer", 1);
    public static readonly DomainContractRef ArgumentContract = new("mygarden.benefitbox.arguments", 1);
    public static readonly DomainContractRef PreconditionContract = new("mygarden.benefitbox.eligible", 1);
    public static readonly DomainContractRef EffectContract = new("mygarden.benefitbox.effects", 1);
    public static readonly ActionType DrawAction = new("mygarden.benefitbox.draw");
    public static readonly PolicyRef StrategyPolicy = new("mygarden.benefitbox.strategy", 1);
    public static readonly PolicyRef VerifierPolicy = new("mygarden.benefitbox.verifier", 1);
    public static readonly StatePath DrawCountPath = StatePath.ForField("drawCnt");
    public static readonly StatePath ResetTimePath = StatePath.ForField("resetCntTime");
    public const string ProtocolVersion = "mygarden.benefitbox.v1";
    public const string PayloadContentType = "application/json";
    public const string EffectKind = "mygarden.benefitbox.draw-transition";
}
