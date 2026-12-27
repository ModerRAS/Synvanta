using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Decisions;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.State;

namespace MyGardenWorld.Game.SignIn;

/// <summary>Stable game-specific identifiers. None of these reuse Fake contract IDs or semantics.</summary>
public static class SignGameContracts
{
    public static readonly SourceId Source = new("my-garden-world");
    public static readonly StateSchemaRef StateSchema = new(new StateSchemaId("mygarden.sign"), 1);
    public static readonly NormalizerRef Normalizer = new("mygarden.sign.normalizer", 1);
    public static readonly DomainContractRef ArgumentContract = new("mygarden.sign.arguments", 1);
    public static readonly DomainContractRef PreconditionContract = new("mygarden.sign.eligible", 1);
    public static readonly DomainContractRef EffectContract = new("mygarden.sign.effects", 1);
    public static readonly ActionType DailySignAction = new("mygarden.sign.daily");
    public static readonly ActionType GradeRewardAction = new("mygarden.sign.grade");
    public static readonly PolicyRef StrategyPolicy = new("mygarden.sign.strategy", 1);
    public static readonly PolicyRef VerifierPolicy = new("mygarden.sign.verifier", 1);
    public static readonly StatePath DoneCountPath = StatePath.ForField(SignStateFields.DoneCount);
    public static readonly StatePath PatchesCountPath = StatePath.ForField(SignStateFields.PatchesCount);
    public static readonly StatePath LastSignUnixMsPath = StatePath.ForField(SignStateFields.LastSignUnixMs);
    public static readonly StatePath GradeRecordPath = StatePath.ForField(SignStateFields.GradeRecord);

    public const string ProtocolVersion = "mygarden.sign.v1";
    public const string PayloadContentType = "application/json";
    public const string DailyEffectKind = "mygarden.sign.daily-transition";
    public const string GradeEffectKind = "mygarden.sign.grade-transition";
}

public static class SignStateFields
{
    public const string PatchDay = "patchDay";
    public const string GradeIdx = "gradeIdx";
    public const string DoneCount = "doneCount";
    public const string PatchesCount = "patchesCount";
    public const string LastSignUnixMs = "lastSignUnixMs";
    public const string GradeRecord = "gradeRecord";
}
