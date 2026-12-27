using System.Text.Json.Nodes;
using MyGardenWorld.Game.FlowerUpgrade;
using MyGardenWorld.Rules.FlowerUpgrade;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.Runtime;
using Synvanta.Automation.Contracts.State;

namespace MyGardenWorld.Game.Tests;

public sealed class FlowerUpgradeGuardEnginePreconditionTests
{
    private static readonly TimeZoneInfo Utc8 = TimeZoneInfo.CreateCustomTimeZone("flower-engine-utc8", TimeSpan.FromHours(8), "UTC+8", "UTC+8");
    private static readonly long T0 = DateTimeOffset.Parse("2026-12-31T03:30:00Z", System.Globalization.CultureInfo.InvariantCulture).ToUnixTimeMilliseconds();
    private static readonly string[] Levels =
    [
        """{"id":-1,"$lvlMax":3}""",
        """{"id":2300101,"fLvl":1,"gldCost":80,"lvlUpCost":[22001,1],"cropGets":2,"frequencys":1,"cd":55}""",
        """{"id":2300102,"fLvl":2,"gldCost":120,"lvlUpCost":[22001,2],"cropGets":2,"frequencys":2,"cd":55}""",
        """{"id":2300103,"fLvl":3,"gldCost":0,"cropGets":5,"frequencys":5,"cd":50}""",
    ];
    private static readonly string[] Flowers = ["""{"id":-1}""", """{"id":23001,"gld":18}"""];
    private const string Plenty = """{"$usrTot":{"data":{"gld":20000,"bag":{"23001":1,"22001":20}}}}""";
    private static JsonObject Row(string json) => JsonNode.Parse(json)!.AsObject();
    private static readonly FlowerUpgradeCostConfig Costs = FlowerUpgradeCostConfigReader.Create(Levels.Select(Row).ToArray());
    private static readonly FlowerUpgradeProductionConfig Production = FlowerUpgradeProductionConfigReader.Create(Levels.Select(Row).ToArray(), Flowers.Select(Row).ToArray());
    private static readonly FlowerCultivateMapReport Map = FlowerCultivateLevelReader.Read(JsonNode.Parse("""{"cultivateTot":{"cultivateMap":{"23001":{"lvl":1}}}}"""));
    private static FlowerUpgradeGuardEngineInputs Inputs(string? mode = "guard", string whitelist = "23001", FlowerUpgradeGuardSettings? settings = null) =>
        new(Map, Costs, Production, mode, settings ?? FlowerUpgradeGuardSettings.Default, FlowerUpgradeGuardWhitelistParser.Parse(whitelist));
    private static FlowerUpgradeGuardRuntimeState Runtime(int run = 0, int today = 0, long gold = 0, FlowerUpgradeGuardLedgerState? ledger = null, FlowerUpgradeRejectionCooldown? cooldown = null) =>
        new(run, today, gold, ledger ?? new FlowerUpgradeGuardLedgerState("2026-12-31", 0, 0, null), cooldown);
    private sealed class Source(FlowerUpgradeGuardRuntimeState? state, bool fail = false) : IFlowerUpgradeGuardStateSource
    {
        public FlowerUpgradeGuardRuntimeState? State { get; set; } = state;
        public bool Fail { get; set; } = fail;
        public FlowerUpgradeGuardRuntimeState? Read() => Fail ? throw new IOException("fixture read failure") : State;
    }
    private sealed class FixedClock(long ms) : IClock
    {
        public UtcInstant UtcNow { get; } = new(DateTimeOffset.FromUnixTimeMilliseconds(ms));
        public Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
    private static GameState State(string json = Plenty)
    {
        Assert.True(FlowerUpgradeGuardStateMapper.TryFromSync(JsonNode.Parse(json), out var p));
        return FlowerUpgradeGuardStateMapper.ToGameState(p!);
    }
    private static StateProjection Projection(GameState? state, ConsistencyStatus consistency = ConsistencyStatus.Consistent) => new(
        new ProjectionRevision(1), new RemotePosition("mygarden.sync", "fg1"), null, ObservationId.New(), consistency, state, null);
    private static FlowerUpgradeGuardPreconditionEvaluator Eval(Source source, FlowerUpgradeGuardEngineInputs? inputs = null, long? now = null) =>
        new(inputs ?? Inputs(), source, new FixedClock(now ?? T0), Utc8);
    private static PreconditionEvaluation Run(Source source, FlowerUpgradeGuardEngineInputs? inputs = null, long? now = null, long flowerId = 23001, StateProjection? projection = null) =>
        Eval(source, inputs, now).Evaluate(FlowerUpgradeGuardPreconditionEvaluator.CreateArguments(flowerId), projection ?? Projection(State()));

    [Fact]
    public void Passing_guard_returns_satisfied_and_arguments_are_exactly_one_positive_flower_id()
    {
        var result = Run(new Source(Runtime()));
        Assert.Equal(PreconditionStatus.Satisfied, result.Status); Assert.Equal("FlowerUpgradeGuardPreconditionsPass", result.Code);
        var evaluator = Eval(new Source(Runtime()));
        Assert.Equal(PreconditionStatus.Unsatisfied, evaluator.Evaluate(FlowerUpgradeGuardPreconditionEvaluator.CreateArguments(23001) with { Contract = new DomainContractRef("other", 1) }, Projection(State())).Status);
        var wrong = new DomainObject(FlowerUpgradeGuardGameContracts.ArgumentContract, new ObjectValue([new DomainField("flowerId", new IntegerValue(23001)), new DomainField("extra", new IntegerValue(1))]));
        Assert.Equal("FlowerUpgradeGuardInvalidArguments", evaluator.Evaluate(wrong, Projection(State())).Code);
        foreach (var value in new DomainValue[] { new IntegerValue(0), new IntegerValue(-1), new TextValue("23001"), new NullValue() })
        {
            var args = new DomainObject(FlowerUpgradeGuardGameContracts.ArgumentContract, new ObjectValue([new DomainField("flowerId", value)]));
            Assert.Equal("FlowerUpgradeGuardInvalidArguments", evaluator.Evaluate(args, Projection(State())).Code);
        }
        Assert.Throws<ArgumentOutOfRangeException>(() => FlowerUpgradeGuardPreconditionEvaluator.CreateArguments(0));
    }

    [Fact]
    public void Runtime_and_ledger_requirements_fail_closed_and_pending_blocks_only_while_current_day()
    {
        var source = new Source(Runtime());
        Assert.Equal("FlowerUpgradeGuardRuntimeStateInvalid", Run(new Source(null)).Code);
        source.Fail = true; var unavailable = Run(source); Assert.Equal(PreconditionStatus.Unknown, unavailable.Status); Assert.Equal("FlowerUpgradeGuardRuntimeStateUnavailable", unavailable.Code); source.Fail = false;
        Assert.Equal("FlowerUpgradeGuardRuntimeStateInvalid", Run(new Source(Runtime() with { Ledger = null })).Code);
        Assert.Equal("FlowerUpgradeGuardRuntimeStateInvalid", Run(new Source(Runtime(run: 2))).Code);
        Assert.Equal("FlowerUpgradeGuardRuntimeStateInvalid", Run(new Source(Runtime() with { Cooldown = new FlowerUpgradeRejectionCooldown(0) })).Code);
        Assert.Equal("FlowerUpgradeGuardRuntimeStateInvalid", Run(new Source(Runtime(ledger: new FlowerUpgradeGuardLedgerState("2026-12-31", -1, 0, null)))).Code);
        Assert.Equal("FlowerUpgradeGuardLedgerStale", Run(new Source(Runtime(ledger: new FlowerUpgradeGuardLedgerState("2026-12-30", 0, 0, null)))).Code);
        Assert.Equal("FlowerUpgradeGuardRuntimeStateInconsistent", Run(new Source(Runtime(today: 1))).Code);
        Assert.Equal("FlowerUpgradeGuardRuntimeStateInconsistent", Run(new Source(Runtime(gold: 1))).Code);
        var pending = new FlowerUpgradeLedgerPending(23001, 1, 80, 22001, 1, FlowerUpgradeLedgerPhase.Pending);
        var blocked = Run(new Source(Runtime(1, 1, 80, new FlowerUpgradeGuardLedgerState("2026-12-31", 1, 80, pending))));
        Assert.Equal(PreconditionStatus.Unsatisfied, blocked.Status); Assert.Equal("FlowerUpgradeGuardLedgerPendingBlocks", blocked.Code);
        var inFlight = pending with { Phase = FlowerUpgradeLedgerPhase.InFlight };
        Assert.Equal("FlowerUpgradeGuardLedgerPendingBlocks", Run(new Source(Runtime(1, 1, 80, new FlowerUpgradeGuardLedgerState("2026-12-31", 1, 80, inFlight)))).Code);
    }

    [Fact]
    public void Projection_inputs_clock_and_policy_fail_closed_or_reject_without_issuing_any_side_effect()
    {
        var runtime = new Source(Runtime());
        Assert.Equal("FlowerUpgradeGuardProjectionUnavailable", Eval(runtime).Evaluate(FlowerUpgradeGuardPreconditionEvaluator.CreateArguments(23001), Projection(State(), ConsistencyStatus.RecalibrationRequired)).Code);
        Assert.Equal("FlowerUpgradeGuardProjectionUnavailable", Eval(runtime).Evaluate(FlowerUpgradeGuardPreconditionEvaluator.CreateArguments(23001), Projection(null)).Code);
        var malformed = new GameState(FlowerUpgradeGuardGameContracts.StateSchema, new ObjectValue([new DomainField("sync", new TextValue("{\"a\": 1}"))]));
        Assert.Equal("FlowerUpgradeGuardProjectionMalformed", Eval(runtime).Evaluate(FlowerUpgradeGuardPreconditionEvaluator.CreateArguments(23001), Projection(malformed)).Code);
        Assert.Equal("FlowerUpgradeGuardWhitelistInvalid", Run(runtime, Inputs(whitelist: "*")).Code);
        Assert.Equal("FlowerUpgradeGuardClockInvalid", Run(runtime, now: 0).Code);
        var disabled = Run(runtime, Inputs(mode: "true")); Assert.Equal(PreconditionStatus.Unsatisfied, disabled.Status); Assert.Equal("FlowerUpgradeGuardPolicyDisabled", disabled.Code);
        Assert.Equal("FlowerUpgradeGuardPolicyDisabled", Run(runtime, Inputs(mode: "guard ")).Code);
        Assert.Equal("FlowerUpgradeGuardPolicyDisabled", Run(runtime, Inputs(mode: null)).Code);
        Assert.Equal("FlowerUpgradeGuardCandidateUnavailable", Run(runtime, flowerId: 23002).Code);
    }
}
