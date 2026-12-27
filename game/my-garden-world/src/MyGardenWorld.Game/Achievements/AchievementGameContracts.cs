using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Decisions;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.State;

namespace MyGardenWorld.Game.Achievements;

/// <summary>Identifiers and bounds for the narrow achievement-claim projection.</summary>
public static class AchievementGameContracts
{
    public static readonly SourceId Source = new("my-garden-world");
    public static readonly StateSchemaRef StateSchema = new(new StateSchemaId("mygarden.achievements"), 1);
    public static readonly NormalizerRef Normalizer = new("mygarden.achievements.normalizer", 1);
    public static readonly DomainContractRef ArgumentContract = new("mygarden.achievements.arguments", 1);
    public static readonly DomainContractRef PreconditionContract = new("mygarden.achievements.eligible", 1);
    public static readonly DomainContractRef EffectContract = new("mygarden.achievements.effects", 1);
    public static readonly ActionType ClaimAction = new("mygarden.achievements.recv");
    public static readonly PolicyRef StrategyPolicy = new("mygarden.achievements.strategy", 1);
    public static readonly PolicyRef VerifierPolicy = new("mygarden.achievements.verifier", 1);
    public static readonly StatePath RecvMapPath = StatePath.ForField(AchievementStateFields.RecvMap);

    public const string ProtocolVersion = "mygarden.achievements.v1";
    public const string PayloadContentType = "application/json";
    public const string ClaimEffectKind = "mygarden.achievements.recv-transition";
    public const long MaxSafeInteger = 9_007_199_254_740_991;
}

internal static class AchievementStateFields
{
    public const string Progress = "progress";
    public const string RecvMap = "recvMap";
    public const string TaskId = "taskId";
    public const string Group = "group";
    public const string BeforeRecvCount = "beforeRecvCount";
}
