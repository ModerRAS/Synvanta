using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Scheduling;
using Synvanta.Automation.FakeAdapter;
using Synvanta.Automation.Simulation;
using Xunit;

namespace Synvanta.Automation.Integration.Tests;

public sealed class Phase4SchedulerTests
{
    [Fact]
    public async Task Fixed_interval_missed_ticks_are_advanced_without_catch_up_triggers()
    {
        using var host = new Phase4TestHost();
        await host.IngestServerSnapshotAsync();
        var now = host.Clock.UtcNow;
        var runAt = new UtcInstant(now.Value.AddSeconds(10));
        var definition = new ScheduleDefinition(
            ScheduleId.New(), "fixed every ten seconds", ScheduleKind.FixedInterval, now, runAt, TimeSpan.FromSeconds(10),
            null, true, ScheduleState.Active, true, null, 1);
        var added = await host.Scheduler.AddAsync(definition);
        Assert.Equal(runAt, added.NextDueAt);
        Assert.Equal(0, await host.Scheduler.RunAsync(new UtcInstant(runAt.Value.AddMilliseconds(-1))));

        host.Gate.IsReady = false;
        Assert.Equal(0, await host.Scheduler.RunAsync(new UtcInstant(runAt.Value.AddSeconds(35))));
        Assert.Empty(await host.Scheduler.ListOccurrencesAsync(added.Id));
        host.Gate.IsReady = true;

        // At +35s three later interval ticks are already in the past. Only the original due
        // instant is claimed and the next aligned future instant is +40s; no catch-up burst occurs.
        Assert.Equal(1, await host.Scheduler.RunAsync(new UtcInstant(runAt.Value.AddSeconds(35))));
        var occurrence = Assert.Single(await host.Scheduler.ListOccurrencesAsync(added.Id));
        Assert.Equal(runAt, occurrence.ScheduledFor);
        Assert.Equal(ScheduleOccurrenceStatus.Completed, occurrence.Status);
        Assert.Equal("TriggerEvaluated", occurrence.ReasonCode);
        Assert.Single(occurrence.DecisionIds);
        var after = await host.Scheduler.GetScheduleAsync(added.Id);
        Assert.NotNull(after);
        Assert.Equal(ScheduleState.Active, after.State);
        Assert.Equal(new UtcInstant(runAt.Value.AddSeconds(40)), after.NextDueAt);
        Assert.Equal(2, after.RowVersion);

        Assert.Equal(0, await host.Scheduler.RunAsync(new UtcInstant(runAt.Value.AddSeconds(35))));
        Assert.Equal(0, await host.Scheduler.RunAsync(new UtcInstant(runAt.Value.AddSeconds(39))));
        Assert.Single(await host.Scheduler.ListOccurrencesAsync(added.Id));
        Assert.Equal(0, host.Server.DispatchCount);
    }

    [Fact]
    public async Task Recovery_expires_unresolved_fixed_occurrence_and_never_triggers_during_recovery()
    {
        using var host = new Phase4TestHost();
        await host.IngestServerSnapshotAsync();
        var now = host.Clock.UtcNow;
        var runAt = new UtcInstant(now.Value.AddSeconds(-25));
        var definition = new ScheduleDefinition(
            ScheduleId.New(), "fixed interrupted", ScheduleKind.FixedInterval, now, runAt, TimeSpan.FromSeconds(10),
            null, true, ScheduleState.Active, true, null, 1);
        var added = await host.Scheduler.AddAsync(definition);
        var priorWatermark = await host.UnitOfWork.ReadAsync(static (context, token) => context.Observations.GetMaxIngestSequenceAsync(token));
        var claimed = new ScheduleOccurrence(OccurrenceId.New(), added.Id, runAt, priorWatermark, ScheduleOccurrenceStatus.Claimed, runAt, null, null, null, []);
        Assert.True(await host.UnitOfWork.ExecuteAsync((context, token) => context.Schedules.TryAddOccurrenceAsync(claimed, token)));

        host.Gate.IsReady = false;
        Assert.True(await host.Recovery.TryRecoverAsync());

        var expired = Assert.Single(await host.Scheduler.ListOccurrencesAsync(added.Id));
        Assert.Equal(claimed.Id, expired.Id);
        Assert.Equal(ScheduleOccurrenceStatus.Expired, expired.Status);
        Assert.Equal("RecoveryExpiredAfterClaim", expired.ReasonCode);
        Assert.Equal(now, expired.ResolvedAt);
        var repaired = await host.Scheduler.GetScheduleAsync(added.Id);
        Assert.NotNull(repaired);
        var expectedNext = new UtcInstant(runAt.Value.AddSeconds(30));
        Assert.Equal(expectedNext, repaired.NextDueAt);
        Assert.True(repaired.NextDueAt!.Value.Value > now.Value);
        Assert.Equal(2, repaired.RowVersion);
        Assert.Equal(0, host.Server.DispatchCount);
        Assert.Empty(await host.ListNonTerminalAsync());
        var run = await host.GetLatestRecoveryRunAsync();
        Assert.NotNull(run);
        Assert.Equal("Ready", run.Outcome);
        var r6 = Assert.Single(run.Phases, static phase => phase.Phase == "R6");
        Assert.Contains("reconciled-occurrences-and-schedules=1", r6.Detail, StringComparison.Ordinal);

        // Opening the gate does not backfill missed ticks; only the recomputed future tick can claim.
        host.Gate.IsReady = true;
        Assert.Equal(0, await host.Scheduler.RunAsync(now));
        Assert.Equal(1, await host.Scheduler.RunAsync(expectedNext));
        var occurrences = await host.Scheduler.ListOccurrencesAsync(added.Id);
        Assert.Equal(2, occurrences.Count);
        Assert.Single(occurrences, static item => item.Status == ScheduleOccurrenceStatus.Expired);
        Assert.Single(occurrences, item => item.Status == ScheduleOccurrenceStatus.Completed && item.ScheduledFor == expectedNext);
    }

    [Fact]
    public async Task Condition_watch_needs_new_committed_observations_to_disarm_rearm_and_retrigger()
    {
        using var host = new Phase4TestHost();
        await host.IngestServerSnapshotAsync();
        var contract = FakeConditionContracts.PlayerLevelBelow;
        var arguments = new DomainObject(contract, new ObjectValue([new DomainField("level", new IntegerValue(3))]));
        var now = host.Clock.UtcNow;
        var definition = new ScheduleDefinition(
            ScheduleId.New(), "below level three", ScheduleKind.ConditionWatch, now, null, null,
            new TriggerCondition(contract, arguments), true, ScheduleState.Active, true, null, 1);
        var added = await host.Scheduler.AddAsync(definition);

        // Default fictional world: PlayerLevel=1 (<3), ItemCount=3, balance=1000.
        Assert.Equal(1, await host.Scheduler.RunAsync(now));
        var firstOccurrence = Assert.Single(await host.Scheduler.ListOccurrencesAsync(added.Id));
        Assert.Equal(ScheduleOccurrenceStatus.Completed, firstOccurrence.Status);
        var firstDecision = Assert.Single(firstOccurrence.DecisionIds);
        Assert.NotEqual(Guid.Empty, firstDecision.Value);
        Assert.Equal(0, host.Server.DispatchCount);
        var disarmed = await host.Scheduler.GetScheduleAsync(added.Id);
        Assert.NotNull(disarmed);
        Assert.False(disarmed.Armed);
        Assert.Null(disarmed.NextDueAt);
        var watermarkAfterTrigger = disarmed.EvaluationWatermarkSequence;
        Assert.True(watermarkAfterTrigger >= firstOccurrence.WatermarkIngestSequence);
        var slotAction = Assert.Single(await host.ListNonTerminalAsync());
        Assert.Equal(ActionStatus.Dispatched, slotAction.Status);

        // Settle the admitted action so later trigger attempts are not rejected by the serial slot.
        Assert.Equal(1, await host.Dispatcher.DispatchPendingAsync());
        Assert.Equal(0, await host.Dispatcher.DispatchPendingAsync());
        _ = await host.Dispatcher.DrainPendingInboundAsync();
        var settled = await host.GetActionAsync(slotAction.Id);
        Assert.NotNull(settled);
        Assert.Equal(ActionStatus.Confirmed, settled.Status);
        Assert.Null(await host.GetSlotHolderAsync());
        Assert.Equal(1, host.Server.DispatchCount);
        Assert.Equal(4L, Phase4TestHost.Field(await host.GetProjectionAsync(), FakeWorldNames.ItemCount));

        // Settlement produced a fresh committed observation, but no evaluation has run since then.
        var afterSettlement = await host.Scheduler.GetScheduleAsync(added.Id);
        Assert.NotNull(afterSettlement);
        var settlementWatermark = afterSettlement.EvaluationWatermarkSequence;
        Assert.True(settlementWatermark >= watermarkAfterTrigger);

        // The settlement observation is fresh relative to the schedule, so the next evaluation consumes it
        // without rearming or repeating the trigger. A further run with no newer observation is a no-op.
        Assert.Equal(0, await host.Scheduler.RunAsync(new UtcInstant(now.Value.AddSeconds(1))));
        Assert.Single(await host.Scheduler.ListOccurrencesAsync(added.Id));
        var maxAfterSettlement = await host.UnitOfWork.ReadAsync(static (context, token) => context.Observations.GetMaxIngestSequenceAsync(token));
        var stillDisarmed = await host.Scheduler.GetScheduleAsync(added.Id);
        Assert.NotNull(stillDisarmed);
        Assert.False(stillDisarmed.Armed);
        Assert.Null(stillDisarmed.NextDueAt);
        Assert.Equal(maxAfterSettlement, stillDisarmed.EvaluationWatermarkSequence);
        Assert.True(stillDisarmed.EvaluationWatermarkSequence > settlementWatermark);
        Assert.Equal(0, await host.Scheduler.RunAsync(new UtcInstant(now.Value.AddSeconds(1))));
        var unchanged = await host.Scheduler.GetScheduleAsync(added.Id);
        Assert.NotNull(unchanged);
        Assert.Equal(stillDisarmed.RowVersion, unchanged.RowVersion);
        Assert.Equal(stillDisarmed.EvaluationWatermarkSequence, unchanged.EvaluationWatermarkSequence);

        // A fresh committed observation while the condition is still true must not retrigger or rearm.
        _ = host.Server.SetField(FakeWorldField.AccountBalance, 950);
        Assert.True(await host.DrainPolledAsync() >= 1);
        Assert.Equal(0, await host.Scheduler.RunAsync(new UtcInstant(now.Value.AddSeconds(2))));
        Assert.Single(await host.Scheduler.ListOccurrencesAsync(added.Id));
        var trueAgain = await host.Scheduler.GetScheduleAsync(added.Id);
        Assert.NotNull(trueAgain);
        Assert.False(trueAgain.Armed);
        Assert.Null(trueAgain.NextDueAt);
        Assert.True(trueAgain.EvaluationWatermarkSequence > stillDisarmed.EvaluationWatermarkSequence);

        // Only a newer committed observation proving the condition false rearms the watch.
        _ = host.Server.SetField(FakeWorldField.PlayerLevel, 3);
        Assert.True(await host.DrainPolledAsync() >= 1);
        Assert.Equal(0, await host.Scheduler.RunAsync(new UtcInstant(now.Value.AddSeconds(3))));
        var rearmed = await host.Scheduler.GetScheduleAsync(added.Id);
        Assert.NotNull(rearmed);
        Assert.True(rearmed.Armed);
        Assert.Null(rearmed.NextDueAt);
        Assert.Single(await host.Scheduler.ListOccurrencesAsync(added.Id));
        Assert.Equal(0, await host.Scheduler.RunAsync(new UtcInstant(now.Value.AddSeconds(3))));
        Assert.Single(await host.Scheduler.ListOccurrencesAsync(added.Id));

        // A fresh true observation makes the armed watch due and permits exactly one new trigger.
        _ = host.Server.SetField(FakeWorldField.PlayerLevel, 1);
        Assert.True(await host.DrainPolledAsync() >= 1);
        Assert.Equal(1, await host.Scheduler.RunAsync(new UtcInstant(now.Value.AddSeconds(4))));
        var occurrences = await host.Scheduler.ListOccurrencesAsync(added.Id);
        Assert.Equal(2, occurrences.Count);
        Assert.All(occurrences, static item => Assert.Equal(ScheduleOccurrenceStatus.Completed, item.Status));
        Assert.Equal(2, occurrences.Select(static item => item.Id).Distinct().Count());
        var afterSecond = await host.Scheduler.GetScheduleAsync(added.Id);
        Assert.NotNull(afterSecond);
        Assert.False(afterSecond.Armed);
        Assert.Null(afterSecond.NextDueAt);
        Assert.Equal(1, host.Server.DispatchCount);
    }
}
