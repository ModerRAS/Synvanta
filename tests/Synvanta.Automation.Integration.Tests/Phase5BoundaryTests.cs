using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Replay;
using Synvanta.Automation.Contracts.Scheduling;
using Synvanta.Automation.Contracts.State;
using Synvanta.Automation.Core.Replay;
using Synvanta.Automation.Core.State;
using Synvanta.Automation.FakeAdapter;
using Synvanta.Automation.Host;
using Synvanta.Automation.Simulation;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Synvanta.Automation.Integration.Tests;

public sealed class Phase5BoundaryTests
{
    [Fact]
    public async Task Replay_selects_latest_checkpoint_by_revision_when_creation_instants_tie()
    {
        using var host = new Phase4TestHost();
        host.Gate.IsReady = false;
        Assert.True(await host.Recovery.TryRecoverAsync());
        var first = await host.UnitOfWork.ReadAsync(static (context, token) => context.Checkpoints.GetLatestAsync(token));
        Assert.NotNull(first);

        // No clock advance: both recovery snapshots are written with the same CreatedAt. A real
        // state change in between produces revision 2, so latest must be chosen by revision first.
        _ = host.Server.SetField(FakeWorldField.PlayerLevel, 2);
        Assert.True(await host.DrainPolledAsync() >= 1);
        Assert.Equal(2, (await host.GetProjectionAsync()).Revision.Value);
        Assert.True(await host.Recovery.TryRecoverAsync());
        var checkpoints = await host.UnitOfWork.ReadAsync(async (context, token) =>
        {
            var all = new List<StateCheckpoint>();
            while (true)
            {
                var page = await context.Checkpoints.ListAsync(100, token);
                all.AddRange(page);
                break;
            }

            return all;
        });
        Assert.Equal(2, checkpoints.Count);
        Assert.Equal(checkpoints[0].CreatedAt, checkpoints[1].CreatedAt);
        Assert.Equal(2, checkpoints.OrderByDescending(static item => item.Revision.Value).First().Revision.Value);

        using var provider = ReplayHost.Build(host.DatabasePath);
        var report = await provider.GetRequiredService<ReplayEngine>().RunAsync(new ReplayRequest());
        Assert.True(report.ReadOnly);
        Assert.Empty(report.Findings);
        Assert.Equal(0, report.Mismatches);
        // Every replayed observation (initial snapshot, state-changing event, recovery snapshot) yields a projection entry.
        Assert.Equal(3, report.Projections.Count);
    }

    [Fact]
    public async Task One_shot_missed_while_paused_completes_without_trigger_and_cancelled_fixed_never_claims()
    {
        using var host = new Phase4TestHost();
        await host.IngestServerSnapshotAsync();
        var now = host.Clock.UtcNow;
        var oneShotRunAt = new UtcInstant(now.Value.AddSeconds(10));
        var oneShot = await host.Scheduler.AddAsync(new ScheduleDefinition(
            ScheduleId.New(), "paused one shot", ScheduleKind.OneShot, now, oneShotRunAt, null, null, true, ScheduleState.Active, true, null, 1));
        Assert.True(await host.Scheduler.SetEnabledAsync(oneShot.Id, false, new UtcInstant(now.Value.AddSeconds(1))));
        var paused = await host.Scheduler.GetScheduleAsync(oneShot.Id);
        Assert.NotNull(paused);
        Assert.Equal(ScheduleState.Paused, paused.State);
        Assert.False(paused.Enabled);
        Assert.Null(paused.NextDueAt);

        var afterMissed = new UtcInstant(oneShotRunAt.Value.AddSeconds(1));
        Assert.True(await host.Scheduler.SetEnabledAsync(oneShot.Id, true, afterMissed));
        var missed = await host.Scheduler.GetScheduleAsync(oneShot.Id);
        Assert.NotNull(missed);
        Assert.Equal(ScheduleState.Completed, missed.State);
        Assert.False(missed.Enabled);
        Assert.Null(missed.NextDueAt);
        Assert.Equal(0, await host.Scheduler.RunAsync(afterMissed));
        Assert.Empty(await host.Scheduler.ListOccurrencesAsync(oneShot.Id));
        Assert.False(await host.Scheduler.SetEnabledAsync(oneShot.Id, true, afterMissed));

        var fixedRunAt = new UtcInstant(now.Value.AddSeconds(5));
        var fixedSchedule = await host.Scheduler.AddAsync(new ScheduleDefinition(
            ScheduleId.New(), "cancelled fixed", ScheduleKind.FixedInterval, now, fixedRunAt, TimeSpan.FromSeconds(5), null, true, ScheduleState.Active, true, null, 1));
        Assert.True(await host.Scheduler.CancelAsync(fixedSchedule.Id, new UtcInstant(now.Value.AddSeconds(1))));
        var cancelled = await host.Scheduler.GetScheduleAsync(fixedSchedule.Id);
        Assert.NotNull(cancelled);
        Assert.Equal(ScheduleState.Cancelled, cancelled.State);
        Assert.False(cancelled.Enabled);
        Assert.Null(cancelled.NextDueAt);
        Assert.Equal(0, await host.Scheduler.RunAsync(new UtcInstant(now.Value.AddSeconds(30))));
        Assert.Empty(await host.Scheduler.ListOccurrencesAsync(fixedSchedule.Id));
        Assert.False(await host.Scheduler.ResumeAsync(fixedSchedule.Id, now));
        Assert.Equal(0, host.Server.DispatchCount);
    }

    [Fact]
    public async Task Recovery_expires_unresolved_one_shot_and_disarmed_condition_watch_without_arms()
    {
        using var host = new Phase4TestHost();
        await host.IngestServerSnapshotAsync();
        var now = host.Clock.UtcNow;
        var watermark = await host.UnitOfWork.ReadAsync(static (context, token) => context.Observations.GetMaxIngestSequenceAsync(token));
        var missedRunAt = new UtcInstant(now.Value.AddSeconds(-5));
        var oneShot = await host.Scheduler.AddAsync(new ScheduleDefinition(
            ScheduleId.New(), "unresolved one shot", ScheduleKind.OneShot, now, missedRunAt, null, null, true, ScheduleState.Active, true, null, 1));
        var oneShotClaim = new ScheduleOccurrence(OccurrenceId.New(), oneShot.Id, missedRunAt, watermark, ScheduleOccurrenceStatus.Claimed, missedRunAt, null, null, null, []);
        Assert.True(await host.UnitOfWork.ExecuteAsync((context, token) => context.Schedules.TryAddOccurrenceAsync(oneShotClaim, token)));

        var contract = FakeConditionContracts.PlayerLevelBelow;
        var arguments = new DomainObject(contract, new ObjectValue([new DomainField("level", new IntegerValue(3))]));
        var watch = await host.Scheduler.AddAsync(new ScheduleDefinition(
            ScheduleId.New(), "unresolved watch", ScheduleKind.ConditionWatch, now, null, null,
            new TriggerCondition(contract, arguments), true, ScheduleState.Active, true, null, 1));
        // Simulate the durable state a claim writes before triggering: disarmed, no due time, watermark at claim.
        await host.UnitOfWork.ExecuteAsync(async (context, token) =>
        {
            var current = await context.Schedules.GetAsync(watch.Id, token) ?? throw new InvalidOperationException("missing watch");
            await context.Schedules.SaveAsync(current, current with { Armed = false, NextDueAt = null, EvaluationWatermarkSequence = watermark, RowVersion = current.RowVersion + 1 }, token);
        });
        var watchClaim = new ScheduleOccurrence(OccurrenceId.New(), watch.Id, now, watermark, ScheduleOccurrenceStatus.Claimed, now, null, null, null, []);
        Assert.True(await host.UnitOfWork.ExecuteAsync((context, token) => context.Schedules.TryAddOccurrenceAsync(watchClaim, token)));

        host.Gate.IsReady = false;
        Assert.True(await host.Recovery.TryRecoverAsync());
        Assert.Equal(ScheduleOccurrenceStatus.Expired, Assert.Single(await host.Scheduler.ListOccurrencesAsync(oneShot.Id)).Status);
        Assert.Equal("RecoveryExpiredAfterClaim", Assert.Single(await host.Scheduler.ListOccurrencesAsync(oneShot.Id)).ReasonCode);
        var completedOneShot = await host.Scheduler.GetScheduleAsync(oneShot.Id);
        Assert.NotNull(completedOneShot);
        Assert.Equal(ScheduleState.Completed, completedOneShot.State);
        Assert.False(completedOneShot.Enabled);
        Assert.Null(completedOneShot.NextDueAt);

        var expiredWatchOccurrence = Assert.Single(await host.Scheduler.ListOccurrencesAsync(watch.Id));
        Assert.Equal(ScheduleOccurrenceStatus.Expired, expiredWatchOccurrence.Status);
        var waitingWatch = await host.Scheduler.GetScheduleAsync(watch.Id);
        Assert.NotNull(waitingWatch);
        Assert.Equal(ScheduleState.Active, waitingWatch.State);
        Assert.False(waitingWatch.Armed);
        Assert.Null(waitingWatch.NextDueAt);
        var run = await host.GetLatestRecoveryRunAsync();
        Assert.NotNull(run);
        var r6 = Assert.Single(run.Phases, static phase => phase.Phase == "R6");
        Assert.Contains("reconciled-occurrences-and-schedules=2", r6.Detail, StringComparison.Ordinal);
        Assert.Empty(await host.ListNonTerminalAsync());
        Assert.Equal(0, host.Server.DispatchCount);

        host.Gate.IsReady = true;
        Assert.Equal(0, await host.Scheduler.RunAsync(new UtcInstant(now.Value.AddSeconds(30))));
        Assert.Equal(2, (await host.Scheduler.ListOccurrencesAsync(oneShot.Id)).Count + (await host.Scheduler.ListOccurrencesAsync(watch.Id)).Count);
        Assert.Equal(0, host.Server.DispatchCount);
    }

    [Fact]
    public async Task Replay_empty_history_reports_checkpoint_warning_and_rejects_reversed_window()
    {
        using var host = new Phase4TestHost();
        await host.IngestServerSnapshotAsync();
        using var provider = ReplayHost.Build(host.DatabasePath);
        var engine = provider.GetRequiredService<ReplayEngine>();
        var from = new UtcInstant(host.Start);
        var to = new UtcInstant(host.Start.AddHours(1));
        var report = await engine.RunAsync(new ReplayRequest(from, to));
        Assert.True(report.ReadOnly);
        Assert.Equal(from, report.From);
        Assert.Equal(to, report.To);
        Assert.Equal(1, report.ObservationsReplayed);
        Assert.Equal(0, report.DecisionsChecked);
        Assert.Equal(0, report.ActionsChecked);
        Assert.Equal(0, report.Mismatches);
        var warning = Assert.Single(report.Findings);
        Assert.Equal("ReplayCheckpointMissing", warning.Code);
        Assert.Equal("Warning", warning.Severity);
        await Assert.ThrowsAsync<ArgumentException>(() => engine.RunAsync(new ReplayRequest(to, from)).AsTask());
    }
}
