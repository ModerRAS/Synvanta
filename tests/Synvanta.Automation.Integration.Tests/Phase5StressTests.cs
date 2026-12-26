using System.Diagnostics;
using System.Globalization;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Decisions;
using Synvanta.Automation.Contracts.Replay;
using Synvanta.Automation.Contracts.Scheduling;
using Synvanta.Automation.Core.Decisions;
using Synvanta.Automation.Core.Replay;
using Synvanta.Automation.Core.Scheduling;
using Synvanta.Automation.Host;
using Synvanta.Automation.Simulation;
using Xunit;

namespace Synvanta.Automation.Integration.Tests;

/// <summary>Deterministic long-run stress on real SQLite files with an injected clock; no wall-clock sleeps drive state.</summary>
public sealed class Phase5StressTests(ITestOutputHelper output)
{
    private const int SoakActions = 1000;
    private const int ScheduledTicks = 250;

    [Fact]
    public async Task Thousand_action_soak_keeps_serial_invariants_then_recovers_and_replays_cleanly()
    {
        using var host = new Phase4TestHost();
        await host.IngestServerSnapshotAsync();
        var initial = await host.GetProjectionAsync();
        var initialLevel = Phase4TestHost.Field(initial, FakeWorldNames.PlayerLevel);
        var decisions = new DecisionPipeline(host.Catalog, [new FakeBalanceAtLeastEvaluator()], host.UnitOfWork, host.Clock);
        var policy = new PolicyRef("phase5.soak", 1);
        var total = Stopwatch.StartNew();

        for (var index = 0; index < SoakActions; index++)
        {
            var projection = await host.GetProjectionAsync();
            Assert.Equal(initialLevel + index, Phase4TestHost.Field(projection, FakeWorldNames.PlayerLevel));
            var proposal = FakeActionProposalFactory.CreateGainExperienceProposal(projection, amount: 1);
            var decision = await decisions.SubmitAsync(proposal, policy, index);
            Assert.Equal(DecisionGateOutcome.AcceptedForAction, decision.Outcome);
            var actionId = Assert.NotNull(decision.ActionId);
            Assert.Equal(1, await host.Dispatcher.DispatchPendingAsync());
            var settled = await host.GetActionAsync(actionId);
            Assert.NotNull(settled);
            Assert.Equal(ActionStatus.Confirmed, settled.Status);
            Assert.Equal(ActionStatus.Confirmed, settled.FinalStatus);
            Assert.Equal(1, settled.DispatchAttemptCount);
            Assert.Null(await host.GetSlotHolderAsync());
        }

        total.Stop();
        var actionsElapsed = total.Elapsed;
        var finalProjection = await host.GetProjectionAsync();
        Assert.Equal(initialLevel + SoakActions, Phase4TestHost.Field(finalProjection, FakeWorldNames.PlayerLevel));
        Assert.Equal(SoakActions, host.Server.DispatchCount);
        Assert.Empty(await host.ListNonTerminalAsync());
        Assert.Null(await host.GetSlotHolderAsync());
        Assert.Equal(SoakActions, await ScalarAsync(host.DatabasePath, "SELECT COUNT(*) FROM actions WHERE action_type = 'GainExperience' AND status = 'Confirmed' AND final_status = 'Confirmed' AND dispatch_attempt_count = 1;"));
        Assert.Equal(SoakActions, await ScalarAsync(host.DatabasePath, "SELECT COUNT(*) FROM dispatch_receipts;"));
        Assert.Equal(SoakActions, await ScalarAsync(host.DatabasePath, "SELECT COUNT(*) FROM decisions WHERE outcome = 'AcceptedForAction';"));
        Assert.Equal(SoakActions, await ScalarAsync(host.DatabasePath, "SELECT COUNT(*) FROM action_transitions WHERE to_status = 'Dispatched';"));
        Assert.Equal(0, await ScalarAsync(host.DatabasePath, "SELECT COUNT(*) FROM actions WHERE status <> 'Confirmed' OR final_status <> 'Confirmed' OR dispatch_attempt_count <> 1;"));
        Assert.Equal("ok", await TextAsync(host.DatabasePath, "PRAGMA integrity_check;"));

        host.Gate.IsReady = false;
        var recoveryWatch = Stopwatch.StartNew();
        Assert.True(await host.Recovery.TryRecoverAsync());
        recoveryWatch.Stop();
        var run = await host.GetLatestRecoveryRunAsync();
        Assert.NotNull(run);
        Assert.Equal("Ready", run.Outcome);
        Assert.Equal(8, run.Phases.Count);
        Assert.All(run.Phases, static phase => Assert.Equal("Completed", phase.Outcome));

        var replayWatch = Stopwatch.StartNew();
        using var replayProvider = ReplayHost.Build(host.DatabasePath);
        var report = await replayProvider.GetRequiredService<ReplayEngine>().RunAsync(new ReplayRequest());
        replayWatch.Stop();
        Assert.True(report.ReadOnly);
        Assert.Equal(SoakActions, report.DecisionsChecked);
        Assert.Equal(SoakActions, report.DecisionsMatched);
        Assert.Equal(SoakActions, report.ActionsChecked);
        Assert.Equal(0, report.Mismatches);
        Assert.DoesNotContain(report.Findings, static finding => finding.Severity == "Error");

        var databaseBytes = new FileInfo(host.DatabasePath).Length;
        var walBytes = File.Exists(host.DatabasePath + "-wal") ? new FileInfo(host.DatabasePath + "-wal").Length : 0;
        EmitMetric(string.Create(CultureInfo.InvariantCulture, $"SOAK actions={SoakActions} actionsMs={actionsElapsed.TotalMilliseconds:F1} actionsPerSecond={SoakActions / Math.Max(actionsElapsed.TotalSeconds, 0.001):F1} recoveryMs={recoveryWatch.Elapsed.TotalMilliseconds:F1} replayMs={replayWatch.Elapsed.TotalMilliseconds:F1} projections={report.ObservationsReplayed} dbBytes={databaseBytes} walBytes={walBytes}"));
    }

    [Fact]
    public async Task Fixed_interval_scheduler_soak_claims_each_aligned_occurrence_once_without_accumulating_actions()
    {
        using var host = new Phase4TestHost();
        await host.IngestServerSnapshotAsync();
        var now = host.Clock.UtcNow;
        var runAt = new UtcInstant(now.Value.AddSeconds(10));
        var interval = TimeSpan.FromSeconds(1);
        var scheduler = new SchedulerCore(
            host.UnitOfWork, host.ObservedSource, host.Pipeline, new NoProposalStrategy(), host.Decisions,
            [new FakeWorldConditionEvaluator()], host.Clock, host.Gate);
        var definition = new ScheduleDefinition(
            ScheduleId.New(), "phase5 fixed soak", ScheduleKind.FixedInterval, now, runAt, interval,
            null, true, ScheduleState.Active, true, null, 1);
        var added = await scheduler.AddAsync(definition);
        Assert.Equal(runAt, added.NextDueAt);

        var watch = Stopwatch.StartNew();
        for (var tick = 0; tick < ScheduledTicks; tick++)
        {
            var due = new UtcInstant(runAt.Value.AddSeconds(tick));
            Assert.Equal(1, await scheduler.RunAsync(due));
            Assert.Equal(0, await scheduler.RunAsync(due));
        }

        watch.Stop();
        var occurrences = await scheduler.ListOccurrencesAsync(added.Id);
        Assert.Equal(ScheduledTicks, occurrences.Count);
        Assert.Equal(ScheduledTicks, occurrences.Select(static item => item.ScheduledFor).Distinct().Count());
        for (var tick = 0; tick < ScheduledTicks; tick++)
        {
            var occurrence = occurrences.Single(item => item.ScheduledFor == new UtcInstant(runAt.Value.AddSeconds(tick)));
            Assert.Equal(ScheduleOccurrenceStatus.Completed, occurrence.Status);
            Assert.Equal("TriggerEvaluated", occurrence.ReasonCode);
            Assert.Empty(occurrence.DecisionIds);
        }

        var final = await scheduler.GetScheduleAsync(added.Id);
        Assert.NotNull(final);
        Assert.Equal(ScheduleState.Active, final.State);
        Assert.Equal(new UtcInstant(runAt.Value.AddSeconds(ScheduledTicks)), final.NextDueAt);
        Assert.Equal(0, host.Server.DispatchCount);
        Assert.Empty(await host.ListNonTerminalAsync());
        Assert.Equal(ScheduledTicks, await ScalarAsync(host.DatabasePath, "SELECT COUNT(*) FROM schedule_occurrences;"));
        Assert.Equal(ScheduledTicks + 1, await ScalarAsync(host.DatabasePath, "SELECT COUNT(*) FROM observations;"));
        Assert.Equal(0, await ScalarAsync(host.DatabasePath, "SELECT COUNT(*) FROM actions;"));

        EmitMetric(string.Create(CultureInfo.InvariantCulture, $"SCHEDULER ticks={ScheduledTicks} elapsedMs={watch.Elapsed.TotalMilliseconds:F1} ticksPerSecond={ScheduledTicks / Math.Max(watch.Elapsed.TotalSeconds, 0.001):F1} observations={ScheduledTicks + 1} occurrences={occurrences.Count}"));
    }

    private void EmitMetric(string line)
    {
        output.WriteLine(line);
        var metricsPath = Environment.GetEnvironmentVariable("SYNVANTA_PHASE5_METRICS");
        if (!string.IsNullOrWhiteSpace(metricsPath))
        {
            File.AppendAllText(Path.GetFullPath(metricsPath), line + Environment.NewLine);
        }
    }

    private static async Task<long> ScalarAsync(string databasePath, string sql)
    {
        await using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false,
            DefaultTimeout = 5,
        }.ToString());
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(await command.ExecuteScalarAsync(), CultureInfo.InvariantCulture);
    }

    private static async Task<string> TextAsync(string databasePath, string sql)
    {
        await using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false,
            DefaultTimeout = 5,
        }.ToString());
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToString(await command.ExecuteScalarAsync(), CultureInfo.InvariantCulture) ?? string.Empty;
    }

    private sealed class NoProposalStrategy : IStrategy
    {
        public PolicyRef Policy { get; } = new("phase5.no-proposal", 1);

        public ValueTask<IReadOnlyList<ActionProposal>> ProposeAsync(StrategyContext context, CancellationToken cancellationToken = default)
            => ValueTask.FromResult<IReadOnlyList<ActionProposal>>([]);
    }
}
