using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Scheduling;
using Synvanta.Automation.Simulation;
using Xunit;

namespace Synvanta.Automation.Integration.Tests;

/// <summary>Focused regressions for edge cases found while integrating Phase 4.</summary>
public sealed class Phase4RegressionTests
{
    [Fact]
    public async Task Recovery_accepts_unchanged_full_snapshot_after_a_checkpoint_exists()
    {
        using var host = new Phase4TestHost();
        host.Gate.IsReady = false;

        Assert.True(await host.Recovery.TryRecoverAsync());
        var first = await host.GetLatestRecoveryRunAsync();
        Assert.NotNull(first);
        Assert.Equal("Ready", first.Outcome);
        var firstR3 = Assert.Single(first.Phases, phase => phase.Phase == "R3");
        Assert.Contains("status=Applied", firstR3.Detail, StringComparison.Ordinal);

        // The second restart projects the same fictional world, so the authoritative snapshot is
        // legitimately AppliedNoChange. It must still reconcile instead of leaving the host gated.
        Assert.True(await host.Recovery.TryRecoverAsync());
        var second = await host.GetLatestRecoveryRunAsync();
        Assert.NotNull(second);
        Assert.NotEqual(first.Id, second.Id);
        Assert.Equal("Ready", second.Outcome);
        Assert.Equal(8, second.Phases.Count);
        var secondR3 = Assert.Single(second.Phases, phase => phase.Phase == "R3");
        Assert.Contains("status=AppliedNoChange", secondR3.Detail, StringComparison.Ordinal);
        Assert.False(host.Gate.IsReady);
    }

    [Fact]
    public async Task Scheduler_rejects_condition_watch_without_registered_evaluator_before_writing()
    {
        using var host = new Phase4TestHost();
        var contract = new DomainContractRef("fake.unregistered-condition", 1);
        var arguments = new DomainObject(contract, new ObjectValue([new DomainField("level", new IntegerValue(2))]));
        var definition = new ScheduleDefinition(
            ScheduleId.New(),
            "unregistered watch",
            ScheduleKind.ConditionWatch,
            host.Clock.UtcNow,
            null,
            null,
            new TriggerCondition(contract, arguments),
            true,
            ScheduleState.Active,
            true,
            null,
            99) { EvaluationWatermarkSequence = 42 };

        await Assert.ThrowsAsync<ArgumentException>(() => host.Scheduler.AddAsync(definition).AsTask());
        Assert.Empty(await host.Scheduler.ListSchedulesAsync());
    }

    [Fact]
    public async Task Scheduler_normalizes_new_schedule_and_counts_only_new_claims()
    {
        using var host = new Phase4TestHost();
        await host.IngestServerSnapshotAsync();
        var now = host.Clock.UtcNow;
        var contract = FakeConditionContracts.PlayerLevelBelow;
        var arguments = new DomainObject(contract, new ObjectValue([new DomainField("level", new IntegerValue(3))]));
        var definition = new ScheduleDefinition(
            ScheduleId.New(),
            "watch while below three",
            ScheduleKind.ConditionWatch,
            now,
            null,
            null,
            new TriggerCondition(contract, arguments),
            true,
            ScheduleState.Active,
            true,
            null,
            77) { EvaluationWatermarkSequence = 123 };

        var added = await host.Scheduler.AddAsync(definition);
        Assert.Equal(ScheduleState.Active, added.State);
        Assert.Equal(1, added.RowVersion);
        Assert.Equal(0, added.EvaluationWatermarkSequence);

        // Claim + trigger succeeds but the retry / reevaluation branches do not add to the claim count.
        Assert.Equal(1, await host.Scheduler.RunAsync(now));
        var afterFirst = await host.Scheduler.GetScheduleAsync(added.Id);
        Assert.NotNull(afterFirst);
        Assert.False(afterFirst.Armed);
        Assert.Null(afterFirst.NextDueAt);
        var occurrence = Assert.Single(await host.Scheduler.ListOccurrencesAsync(added.Id));
        Assert.Equal(ScheduleOccurrenceStatus.Completed, occurrence.Status);
        Assert.Single(occurrence.DecisionIds);

        Assert.Equal(0, await host.Scheduler.RunAsync(now));
        Assert.Equal(0, await host.Scheduler.RunAsync(new UtcInstant(now.Value.AddSeconds(1))));
        Assert.Single(await host.Scheduler.ListOccurrencesAsync(added.Id));
    }
}
