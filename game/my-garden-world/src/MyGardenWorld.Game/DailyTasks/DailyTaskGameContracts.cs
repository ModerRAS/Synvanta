using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Decisions;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.State;

namespace MyGardenWorld.Game.DailyTasks;

/// <summary>Identifiers for the read-projection plus default-disabled single daily task claim.</summary>
public static class DailyTaskGameContracts
{
    public static readonly SourceId Source = new("my-garden-world");
    public static readonly StateSchemaRef StateSchema = new(new StateSchemaId("mygarden.dailytask"), 1);
    public static readonly NormalizerRef Normalizer = new("mygarden.dailytask.normalizer", 1);
    public static readonly DomainContractRef ArgumentContract = new("mygarden.dailytask.arguments", 1);
    public static readonly DomainContractRef PreconditionContract = new("mygarden.dailytask.eligible", 1);
    public static readonly DomainContractRef EffectContract = new("mygarden.dailytask.effects", 1);
    public static readonly ActionType ClaimAction = new("mygarden.dailytask.recv");
    public static readonly PolicyRef StrategyPolicy = new("mygarden.dailytask.strategy", 1);
    public static readonly PolicyRef VerifierPolicy = new("mygarden.dailytask.verifier", 1);
    public static readonly StatePath TaskMapPath = StatePath.ForField("taskMap");
    public static readonly StatePath ProgressPath = StatePath.ForField("progress");
    public static readonly StatePath RecvMapPath = StatePath.ForField("recvMap");
    public static readonly StatePath ScorePath = StatePath.ForField("score");
    public static readonly StatePath RefreshPath = StatePath.ForField("uTime");

    public const string ProtocolVersion = "mygarden.dailytask.v1";
    public const string PayloadContentType = "application/json";
    public const string ClaimEffectKind = "mygarden.dailytask.recv-transition";

    public static DateOnly BusinessDayOf(UtcInstant instant, TimeZoneInfo timeZone) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(instant.Value, timeZone).DateTime);
}
