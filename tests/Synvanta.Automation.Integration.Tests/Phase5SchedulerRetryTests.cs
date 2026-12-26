using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.Scheduling;
using Synvanta.Automation.Core.Scheduling;
using Synvanta.Automation.Simulation;
using Xunit;

namespace Synvanta.Automation.Integration.Tests;

public sealed class Phase5SchedulerRetryTests
{
    private sealed class SwitchableStalePipeline(IObservationPipeline inner, IngestResult stale) : IObservationPipeline
    {
        public bool ReturnStaleResult { get; set; } = true;

        public ValueTask<IngestResult> IngestAsync(RawObservationEnvelope envelope, CancellationToken cancellationToken = default)
            => ReturnStaleResult ? ValueTask.FromResult(stale) : inner.IngestAsync(envelope, cancellationToken);

        public ValueTask<IngestResult> IngestInboundAsync(InboundObservationId inboundId, CancellationToken cancellationToken = default)
            => inner.IngestInboundAsync(inboundId, cancellationToken);
    }

    [Fact]
    public async Task One_shot_refresh_failure_retries_as_a_new_occurrence_then_completes_once()
    {
        using var host = new Phase4TestHost();
        _ = await host.IngestServerSnapshotAsync();
        var created = host.Clock.UtcNow;
        var schedule = await host.Scheduler.AddAsync(new ScheduleDefinition(
            ScheduleId.New(), "retry one shot after refresh failure", ScheduleKind.OneShot, created,
            new UtcInstant(created.Value.AddSeconds(10)), null, null, true, ScheduleState.Active, true, null, 1));
        host.Clock.Advance(TimeSpan.FromSeconds(10));
        var due = host.Clock.UtcNow;

        host.ObservedSource.SnapshotOverride = _ => throw new InvalidOperationException("transient snapshot outage");
        Assert.Equal(1, await host.Scheduler.RunAsync(due));

        var afterFailure = await host.Scheduler.GetScheduleAsync(schedule.Id);
        Assert.NotNull(afterFailure);
        Assert.Equal(ScheduleState.Active, afterFailure.State);
        Assert.True(afterFailure.Enabled);
        Assert.NotNull(afterFailure.NextDueAt);
        Assert.True(afterFailure.NextDueAt!.Value.Value > due.Value, "Retry must use a slot distinct from the already skipped occurrence at the same instant.");
        var first = Assert.Single(await host.Scheduler.ListOccurrencesAsync(schedule.Id));
        Assert.Equal(ScheduleOccurrenceStatus.Skipped, first.Status);
        Assert.StartsWith("RefreshUnavailable:", first.ReasonCode, StringComparison.Ordinal);
        Assert.Empty(first.DecisionIds);
        Assert.Equal(0, await host.Scheduler.RunAsync(due));

        host.ObservedSource.SnapshotOverride = null;
        host.Clock.Advance(TimeSpan.FromMilliseconds(1));
        var retriedAt = host.Clock.UtcNow;
        Assert.Equal(1, await host.Scheduler.RunAsync(retriedAt));

        var completed = await host.Scheduler.GetScheduleAsync(schedule.Id);
        Assert.NotNull(completed);
        Assert.Equal(ScheduleState.Completed, completed.State);
        Assert.False(completed.Enabled);
        Assert.Null(completed.NextDueAt);
        var occurrences = await host.Scheduler.ListOccurrencesAsync(schedule.Id);
        Assert.Equal(2, occurrences.Count);
        var retry = Assert.Single(occurrences, static item => item.Status == ScheduleOccurrenceStatus.Completed);
        Assert.Equal(retriedAt, retry.ResolvedAt);
        Assert.Equal(afterFailure.NextDueAt, retry.ScheduledFor);
        Assert.NotEqual(first.Id, retry.Id);
        Assert.NotEqual(first.ScheduledFor, retry.ScheduledFor);
        Assert.True(retry.ScheduledFor.Value >= retriedAt.Value.AddMilliseconds(-1));
        Assert.Equal("TriggerEvaluated", retry.ReasonCode);
        Assert.Equal(0, await host.Scheduler.RunAsync(retriedAt));
        Assert.Equal(2, (await host.Scheduler.ListOccurrencesAsync(schedule.Id)).Count);
    }

    [Fact]
    public async Task One_shot_with_no_new_observation_stays_active_until_a_fresh_snapshot_triggers_it()
    {
        using var host = new Phase4TestHost();
        var initial = await host.IngestServerSnapshotAsync();
        var pipeline = new SwitchableStalePipeline(host.Pipeline, initial) { ReturnStaleResult = true };
        var scheduler = new SchedulerCore(
            host.UnitOfWork, host.ObservedSource, pipeline, host.Strategy, host.Decisions,
            [new FakeWorldConditionEvaluator()], host.Clock, host.Gate);
        var created = host.Clock.UtcNow;
        var schedule = await scheduler.AddAsync(new ScheduleDefinition(
            ScheduleId.New(), "retry one shot without fresh observation", ScheduleKind.OneShot, created,
            new UtcInstant(created.Value.AddSeconds(10)), null, null, true, ScheduleState.Active, true, null, 1));
        host.Clock.Advance(TimeSpan.FromSeconds(10));
        var due = host.Clock.UtcNow;

        Assert.Equal(1, await scheduler.RunAsync(due));

        var waiting = await scheduler.GetScheduleAsync(schedule.Id);
        Assert.NotNull(waiting);
        Assert.Equal(ScheduleState.Active, waiting.State);
        Assert.True(waiting.Enabled);
        Assert.NotNull(waiting.NextDueAt);
        var skipped = Assert.Single(await scheduler.ListOccurrencesAsync(schedule.Id));
        Assert.Equal(ScheduleOccurrenceStatus.Skipped, skipped.Status);
        Assert.Equal("NoNewObservation", skipped.ReasonCode);
        Assert.Empty(skipped.DecisionIds);

        pipeline.ReturnStaleResult = false;
        host.Clock.Advance(TimeSpan.FromMilliseconds(1));
        Assert.Equal(1, await scheduler.RunAsync(host.Clock.UtcNow));

        var completed = await scheduler.GetScheduleAsync(schedule.Id);
        Assert.NotNull(completed);
        Assert.Equal(ScheduleState.Completed, completed.State);
        Assert.False(completed.Enabled);
        Assert.Null(completed.NextDueAt);
        var occurrences = await scheduler.ListOccurrencesAsync(schedule.Id);
        Assert.Equal(2, occurrences.Count);
        Assert.Single(occurrences, static item => item.Status == ScheduleOccurrenceStatus.Skipped);
        var success = Assert.Single(occurrences, static item => item.Status == ScheduleOccurrenceStatus.Completed);
        Assert.Equal("TriggerEvaluated", success.ReasonCode);
        Assert.Equal(0, await scheduler.RunAsync(host.Clock.UtcNow));
    }
}
