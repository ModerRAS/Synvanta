using System.Text.Json.Nodes;
using MyGardenWorld.Game.FlowerUpgrade;
using MyGardenWorld.Rules.FlowerUpgrade;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.Runtime;
using Synvanta.Automation.Contracts.State;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;

public sealed class FlowerUpgradeGuardFileStateSourceTests
{
    private static readonly TimeZoneInfo Utc8 = TimeZoneInfo.CreateCustomTimeZone("file-source-utc8", TimeSpan.FromHours(8), "UTC+8", "UTC+8");
    private static readonly long T0 = DateTimeOffset.Parse("2026-12-31T03:30:00Z", System.Globalization.CultureInfo.InvariantCulture).ToUnixTimeMilliseconds();
    private static readonly long NextDay = DateTimeOffset.Parse("2026-12-31T16:00:01Z", System.Globalization.CultureInfo.InvariantCulture).ToUnixTimeMilliseconds();
    private const string BeforeJson = """{"cultivateTot":{"cultivateMap":{"23001":{"lvl":1}}}}""";
    private const string Plenty = """{"$usrTot":{"data":{"gld":20000,"bag":{"23001":1,"22001":20}}}}""";
    private static readonly FlowerUpgradeCostRow Cost = new(23001, 1, 80, 22001, 1);
    private static readonly FlowerUpgradeGuardSettings Multi = new(MaxPerRun: 2, MaxPerDay: 2);
    private static readonly string[] Levels =
    [
        """{"id":-1,"$lvlMax":3}""",
        """{"id":2300101,"fLvl":1,"gldCost":80,"lvlUpCost":[22001,1],"cropGets":2,"frequencys":1,"cd":55}""",
        """{"id":2300102,"fLvl":2,"gldCost":120,"lvlUpCost":[22001,2],"cropGets":2,"frequencys":2,"cd":55}""",
        """{"id":2300103,"fLvl":3,"gldCost":0,"cropGets":5,"frequencys":5,"cd":50}""",
    ];
    private static readonly string[] Flowers = ["""{"id":-1}""", """{"id":23001,"gld":18}"""];
    private static JsonObject Row(string json) => JsonNode.Parse(json)!.AsObject();
    private static readonly FlowerUpgradeGuardEngineInputs Inputs = new(
        FlowerCultivateLevelReader.Read(JsonNode.Parse(BeforeJson)), FlowerUpgradeCostConfigReader.Create(Levels.Select(Row).ToArray()),
        FlowerUpgradeProductionConfigReader.Create(Levels.Select(Row).ToArray(), Flowers.Select(Row).ToArray()),
        "guard", Multi, FlowerUpgradeGuardWhitelistParser.Parse("23001"));

    private sealed class Clock(long ms) : IClock
    {
        public UtcInstant UtcNow { get; } = new(DateTimeOffset.FromUnixTimeMilliseconds(ms));
        public Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
    private sealed class RunEvidence(int count, FlowerUpgradeRejectionCooldown? cooldown = null, IFlowerUpgradeGuardCooldownReader? reader = null) : IFlowerUpgradeGuardRunEvidenceSource
    {
        public int ReadUpgradesThisRun() => count;
        public FlowerUpgradeRejectionCooldown? ReadCooldown() => reader is null ? cooldown : reader.Read();
    }
    private static StateProjection Projection()
    {
        Assert.True(FlowerUpgradeGuardStateMapper.TryFromSync(JsonNode.Parse(Plenty), out var projection));
        return new(new ProjectionRevision(1), new RemotePosition("mygarden.sync", "fg1"), null, ObservationId.New(), ConsistencyStatus.Consistent,
            FlowerUpgradeGuardStateMapper.ToGameState(projection!), null);
    }
    private static PreconditionEvaluation Evaluate(string path, long now, int run, FlowerUpgradeRejectionCooldown? cooldown = null)
    {
        var fileStore = new FlowerUpgradeGuardLedgerFileStore(path, new FileSystemLedgerStorage());
        var source = new FlowerUpgradeGuardFileStateSource(new FlowerUpgradeGuardLedgerCoordinator(fileStore), new RunEvidence(run, cooldown), new Clock(now), Utc8);
        var evaluator = new FlowerUpgradeGuardPreconditionEvaluator(Inputs, source, new Clock(now), Utc8);
        return evaluator.Evaluate(FlowerUpgradeGuardPreconditionEvaluator.CreateArguments(23001), Projection());
    }

    [Fact]
    public void File_backed_precondition_blocks_persisted_pending_while_absent_file_is_empty_current_day()
    {
        var directory = Path.Combine(Path.GetTempPath(), "mygarden-flower-source-" + Guid.NewGuid().ToString("N")); var path = Path.Combine(directory, "ledger.json");
        try
        {
            var missing = Evaluate(path, T0, 0);
            Assert.Equal(PreconditionStatus.Satisfied, missing.Status); Assert.False(File.Exists(path));
            var reserved = new FlowerUpgradeGuardLedgerCoordinator(new FlowerUpgradeGuardLedgerFileStore(path, new FileSystemLedgerStorage())).Reserve(T0, Utc8, Cost);
            Assert.True(reserved.Accepted);
            var blocked = Evaluate(path, T0 + 1, 1);
            Assert.Equal(PreconditionStatus.Unsatisfied, blocked.Status); Assert.Equal("FlowerUpgradeGuardLedgerPendingBlocks", blocked.Code);
            Assert.False(new FlowerUpgradeGuardLedgerCoordinator(new FlowerUpgradeGuardLedgerFileStore(path, new FileSystemLedgerStorage())).Settle(FlowerUpgradeLedgerPhase.Confirmed, T0 + 2, Utc8).Accepted);
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void Settled_durable_counts_feed_the_guard_and_caller_cooldown_still_blocks()
    {
        var directory = Path.Combine(Path.GetTempPath(), "mygarden-flower-source-ok-" + Guid.NewGuid().ToString("N")); var path = Path.Combine(directory, "ledger.json");
        try
        {
            var coordinator = new FlowerUpgradeGuardLedgerCoordinator(new FlowerUpgradeGuardLedgerFileStore(path, new FileSystemLedgerStorage()));
            Assert.True(coordinator.Reserve(T0, Utc8, Cost).Accepted);
            Assert.True(coordinator.MarkInFlight(T0 + 1, Utc8).Accepted);
            Assert.True(coordinator.Settle(FlowerUpgradeLedgerPhase.Confirmed, T0 + 2, Utc8).Accepted);
            var passed = Evaluate(path, T0 + 3, 1);
            Assert.Equal(PreconditionStatus.Satisfied, passed.Status); Assert.Equal("FlowerUpgradeGuardPreconditionsPass", passed.Code);
            var cooling = Evaluate(path, T0 + 3, 1, new FlowerUpgradeRejectionCooldown(T0 + 60_000));
            Assert.Equal(PreconditionStatus.Unsatisfied, cooling.Status); Assert.Equal("FlowerUpgradeGuardRejected", cooling.Code); Assert.Equal("flower-upgrade-rejection-cooldown", cooling.Detail);
            var badRun = Evaluate(path, T0 + 3, 2);
            Assert.Equal(PreconditionStatus.Unknown, badRun.Status); Assert.Equal("FlowerUpgradeGuardRuntimeStateInvalid", badRun.Code);
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void Corrupt_file_fails_closed_and_new_local_day_reads_rolled_empty_counts_without_rewriting_file()
    {
        var directory = Path.Combine(Path.GetTempPath(), "mygarden-flower-source-roll-" + Guid.NewGuid().ToString("N")); var path = Path.Combine(directory, "ledger.json");
        try
        {
            Directory.CreateDirectory(directory); File.WriteAllText(path, "{bad");
            var corrupt = Evaluate(path, T0, 0); Assert.Equal(PreconditionStatus.Unknown, corrupt.Status); Assert.Equal("FlowerUpgradeGuardRuntimeStateInvalid", corrupt.Code);
            File.Delete(path);
            var coordinator = new FlowerUpgradeGuardLedgerCoordinator(new FlowerUpgradeGuardLedgerFileStore(path, new FileSystemLedgerStorage()));
            Assert.True(coordinator.Reserve(T0, Utc8, Cost).Accepted);
            var before = File.ReadAllText(path);
            var rolled = Evaluate(path, NextDay, 0); Assert.Equal(PreconditionStatus.Satisfied, rolled.Status);
            Assert.Equal(before, File.ReadAllText(path)); Assert.Contains("\"dayKey\":\"2026-12-31\"", before);
            var newDay = new FlowerUpgradeGuardLedgerCoordinator(new FlowerUpgradeGuardLedgerFileStore(path, new FileSystemLedgerStorage())).Reserve(NextDay, Utc8, Cost);
            Assert.True(newDay.Accepted); Assert.Equal("2027-01-01", newDay.State!.DayKey); Assert.Equal(1, newDay.State.AttemptsToday);
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void Held_ledger_lease_fails_closed_as_unknown_then_recovers_after_release()
    {
        var directory = Path.Combine(Path.GetTempPath(), "mygarden-flower-source-lease-" + Guid.NewGuid().ToString("N")); var path = Path.Combine(directory, "ledger.json");
        try
        {
            Assert.Equal(PreconditionStatus.Satisfied, Evaluate(path, T0, 0).Status);
            using var lease = new FlowerUpgradeGuardLedgerFileStore(path, new FileSystemLedgerStorage()).TryAcquireExclusiveLease(out var leaseError);
            Assert.NotNull(lease); Assert.Null(leaseError);
            var busy = Evaluate(path, T0, 0);
            Assert.Equal(PreconditionStatus.Unknown, busy.Status); Assert.Equal("FlowerUpgradeGuardRuntimeStateInvalid", busy.Code);
            lease.Dispose();
            Assert.Equal(PreconditionStatus.Satisfied, Evaluate(path, T0, 0).Status);
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void Recorded_rejection_cooldown_file_blocks_real_engine_precondition_until_explicit_authoritative_clear()
    {
        var directory = Path.Combine(Path.GetTempPath(), "mygarden-flower-source-cd-" + Guid.NewGuid().ToString("N")); var path = Path.Combine(directory, "ledger.json");
        var cooldownPath = Path.Combine(directory, "nested", "cooldown.json");
        try
        {
            var coordinator = new FlowerUpgradeGuardLedgerCoordinator(new FlowerUpgradeGuardLedgerFileStore(path, new FileSystemLedgerStorage()));
            Assert.True(coordinator.Reserve(T0, Utc8, Cost).Accepted); Assert.True(coordinator.MarkInFlight(T0 + 1, Utc8).Accepted);
            Assert.True(coordinator.Settle(FlowerUpgradeLedgerPhase.Confirmed, T0 + 2, Utc8).Accepted);
            PreconditionEvaluation EvaluateWithStore(FlowerUpgradeGuardCooldownFileStore store)
            {
                var clock = new Clock(T0 + 3);
                var evidence = new RunEvidence(1, reader: store.AsReader());
                var source = new FlowerUpgradeGuardFileStateSource(new FlowerUpgradeGuardLedgerCoordinator(new FlowerUpgradeGuardLedgerFileStore(path, new FileSystemLedgerStorage())), evidence, clock, Utc8);
                return new FlowerUpgradeGuardPreconditionEvaluator(Inputs, source, clock, Utc8).Evaluate(FlowerUpgradeGuardPreconditionEvaluator.CreateArguments(23001), Projection());
            }
            Assert.Equal(PreconditionStatus.Satisfied, EvaluateWithStore(new FlowerUpgradeGuardCooldownFileStore(cooldownPath, new FileSystemLedgerStorage())).Status);
            var recorded = new FlowerUpgradeGuardCooldownFileStore(cooldownPath, new FileSystemLedgerStorage()).RecordBusinessRejection(T0 + 3, 300_000);
            Assert.True(recorded.Accepted); Assert.Equal("flower-upgrade-cooldown-recorded", recorded.Reason); Assert.Equal(T0 + 300_003, recorded.Cooldown!.BlockedUntilUnixMs); Assert.True(File.Exists(cooldownPath));
            var blocked = EvaluateWithStore(new FlowerUpgradeGuardCooldownFileStore(cooldownPath, new FileSystemLedgerStorage())); Assert.Equal(PreconditionStatus.Unsatisfied, blocked.Status); Assert.Equal("flower-upgrade-rejection-cooldown", blocked.Detail);
            var cleared = new FlowerUpgradeGuardCooldownFileStore(cooldownPath, new FileSystemLedgerStorage()).RecordAuthoritativeSuccess();
            Assert.True(cleared.Accepted); Assert.Null(cleared.Cooldown!.BlockedUntilUnixMs); Assert.Equal(PreconditionStatus.Satisfied, EvaluateWithStore(new FlowerUpgradeGuardCooldownFileStore(cooldownPath, new FileSystemLedgerStorage())).Status);
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void read_only_reader_substitute_exposes_day_state_without_any_file_store()
    {
        var state = new FlowerUpgradeGuardLedgerState("2026-12-31", 2, 30, null);
        var source = new FlowerUpgradeGuardFileStateSource(
            new StubLedgerReader(new FlowerUpgradeLedgerOperation(true, "ok", state)), new RunEvidence(1), new Clock(T0), Utc8);
        var read = source.Read();
        Assert.NotNull(read);
        Assert.Equal(1, read!.UpgradesThisRun);
        Assert.Equal(2, read.UpgradesToday);
        Assert.Equal(30, read.GoldSpentToday);
        Assert.Equal(state, read.Ledger);
    }

    [Fact]
    public void read_only_reader_substitute_failure_maps_to_unknown_precondition()
    {
        var source = new FlowerUpgradeGuardFileStateSource(
            new StubLedgerReader(new FlowerUpgradeLedgerOperation(false, "in-memory-lock-busy", null)), new RunEvidence(0), new Clock(T0), Utc8);
        Assert.Null(source.Read());
        var decision = new FlowerUpgradeGuardPreconditionEvaluator(Inputs, source, new Clock(T0), Utc8)
            .Evaluate(FlowerUpgradeGuardPreconditionEvaluator.CreateArguments(23001), Projection());
        Assert.Equal(PreconditionStatus.Unknown, decision.Status);
    }

    private sealed class StubLedgerReader : IFlowerUpgradeGuardLedgerReader
    {
        private readonly FlowerUpgradeLedgerOperation _operation;
        public StubLedgerReader(FlowerUpgradeLedgerOperation operation) => _operation = operation;
        public FlowerUpgradeLedgerOperation Read(long nowUnixMs, TimeZoneInfo timeZone) => _operation;
    }
}
