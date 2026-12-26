using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.State;
using Synvanta.Automation.Core.Actions;
using Synvanta.Automation.Core.Observation;
using Synvanta.Automation.Core.State;
using Synvanta.Automation.Persistence.Sqlite;
using Synvanta.Automation.Simulation;
using Xunit;

namespace Synvanta.Automation.Integration.Tests;

public sealed class Phase4RecoveryTests
{
    [Fact]
    public async Task Recovery_converts_dispatched_action_to_indeterminate_and_never_resends_it()
    {
        using var host = new Phase4TestHost();
        await host.IngestServerSnapshotAsync();
        var decision = await host.SubmitBuyItemAsync();
        var actionId = Assert.NotNull(decision.ActionId);
        var before = await host.GetActionAsync(actionId);
        Assert.NotNull(before);
        Assert.Equal(ActionStatus.Dispatched, before.Status);
        Assert.Equal(0, host.Server.DispatchCount);

        host.Gate.IsReady = false;
        Assert.True(await host.Recovery.TryRecoverAsync());

        var after = await host.GetActionAsync(actionId);
        Assert.NotNull(after);
        Assert.False(ActionStateMachine.IsTerminal(after.Status));
        Assert.Null(after.FinalStatus);
        var transitions = await host.UnitOfWork.ReadAsync((context, token) => context.Actions.ListTransitionsAsync(actionId, token));
        Assert.Contains(transitions, transition => transition.From == ActionStatus.Dispatched && transition.To == ActionStatus.Indeterminate && transition.ReasonCode == "RecoveryDispatchedUnconfirmed");
        Assert.Equal(actionId, await host.GetSlotHolderAsync());
        Assert.Equal(0, host.Server.DispatchCount);
        Assert.Equal(0, await host.Dispatcher.DispatchPendingAsync());
        Assert.Equal(0, host.Server.DispatchCount);

        var run = await host.GetLatestRecoveryRunAsync();
        Assert.NotNull(run);
        Assert.Equal("Ready", run.Outcome);
        Assert.NotNull(run.CompletedAt);
        Assert.Equal(["R0", "R1", "R2", "R3", "R4", "R5", "R6", "R7"], run.Phases.Select(static phase => phase.Phase));
        Assert.All(run.Phases, static phase => Assert.Equal("Completed", phase.Outcome));
        var checkpoint = await host.UnitOfWork.ReadAsync(static (context, token) => context.Checkpoints.GetLatestAsync(token));
        Assert.NotNull(checkpoint);
        Assert.Equal(StateCheckpointHasher.Compute(checkpoint.Projection), checkpoint.ContentSha256);
    }

    [Fact]
    public async Task Recovery_reconsiders_receipt_observation_committed_before_crash_without_rerunning_handler()
    {
        using var host = new Phase4TestHost();
        await host.IngestServerSnapshotAsync();
        var decision = await host.SubmitBuyItemAsync();
        var actionId = Assert.NotNull(decision.ActionId);

        // Simulate the crash window after the receipt-and-inbound transaction committed and the
        // observation was applied, but before the post-commit verification handler ran. Inbound is
        // already consumed, so R3 cannot discover this observation through the pending queue.
        var silentPipeline = new ObservationPipeline(
            [new FakeWorldNormalizer()], host.StateProjector, new SqliteUnitOfWork(host.Database), host.Clock, []);
        var silentDispatcher = new ActionDispatcher(new SqliteUnitOfWork(host.Database), host.Server, silentPipeline, host.Clock);
        Assert.Equal(1, await silentDispatcher.DispatchPendingAsync());
        Assert.Equal(1, host.Server.DispatchCount);
        var awaiting = await host.GetActionAsync(actionId);
        Assert.NotNull(awaiting);
        Assert.Equal(ActionStatus.AwaitingObservation, awaiting.Status);
        Assert.Empty(await host.ListVerificationsAsync(actionId));

        host.Gate.IsReady = false;
        Assert.True(await host.Recovery.TryRecoverAsync());

        var confirmed = await host.GetActionAsync(actionId);
        Assert.NotNull(confirmed);
        Assert.Equal(ActionStatus.Confirmed, confirmed.Status);
        Assert.Equal(ActionStatus.Confirmed, confirmed.FinalStatus);
        Assert.Null(await host.GetSlotHolderAsync());
        Assert.Equal(1, host.Server.DispatchCount);
        Assert.Equal(0, await host.Dispatcher.DispatchPendingAsync());
        Assert.Equal(1, host.Server.DispatchCount);
        Assert.NotEmpty(await host.ListVerificationsAsync(actionId));

        var run = await host.GetLatestRecoveryRunAsync();
        Assert.NotNull(run);
        Assert.Equal("Ready", run.Outcome);
        Assert.Equal(8, run.Phases.Count);
    }

    [Fact]
    public async Task Recovery_fails_closed_when_snapshot_is_unavailable_then_succeeds_after_retry()
    {
        using var host = new Phase4TestHost();
        host.Gate.IsReady = false;
        Assert.True(await host.Recovery.TryRecoverAsync());
        var before = await host.GetProjectionAsync();

        host.ObservedSource.SnapshotOverride = static _ => ValueTask.FromException<RawObservationEnvelope>(new IOException("snapshot source offline"));
        Assert.False(await host.Recovery.TryRecoverAsync());
        var failed = await host.GetLatestRecoveryRunAsync();
        Assert.NotNull(failed);
        Assert.Equal("NotReady", failed.Outcome);
        Assert.NotNull(failed.CompletedAt);
        Assert.Equal(["R0", "R1", "R2", "R3"], failed.Phases.Select(static phase => phase.Phase));
        Assert.Equal("NotReady", failed.Phases[^1].Outcome);
        Assert.Contains("snapshot source offline", failed.Phases[^1].Detail, StringComparison.Ordinal);
        Assert.False(host.Gate.IsReady);
        Assert.Equal(before.Revision, (await host.GetProjectionAsync()).Revision);

        host.ObservedSource.SnapshotOverride = null;
        Assert.True(await host.Recovery.TryRecoverAsync());
        var retried = await host.GetLatestRecoveryRunAsync();
        Assert.NotNull(retried);
        Assert.NotEqual(failed.Id, retried.Id);
        Assert.Equal("Ready", retried.Outcome);
        Assert.Equal(8, retried.Phases.Count);
        Assert.Equal(0, host.Server.DispatchCount);
    }

    [Fact]
    public async Task Recovery_rejects_a_newer_checkpoint_with_mismatched_content_hash()
    {
        using var host = new Phase4TestHost();
        host.Gate.IsReady = false;
        Assert.True(await host.Recovery.TryRecoverAsync());
        var projection = await host.GetProjectionAsync();
        var corrupt = new StateCheckpoint(
            CheckpointId.New(),
            projection.Revision,
            projection.Revision.Value,
            projection,
            new string('0', 64),
            new UtcInstant(host.Clock.UtcNow.Value.AddSeconds(1)),
            "deliberately-corrupt-test-checkpoint");
        await host.UnitOfWork.ExecuteAsync((context, token) => context.Checkpoints.AddAsync(corrupt, token));

        var snapshotsBefore = host.ObservedSource.SnapshotCalls;
        Assert.False(await host.Recovery.TryRecoverAsync());
        var run = await host.GetLatestRecoveryRunAsync();
        Assert.NotNull(run);
        Assert.Equal("NotReady", run.Outcome);
        Assert.Equal(2, run.Phases.Count);
        Assert.Equal("R0", run.Phases[0].Phase);
        Assert.Equal("R1", run.Phases[1].Phase);
        Assert.Equal("NotReady", run.Phases[1].Outcome);
        Assert.Contains("content hash mismatch", run.Phases[1].Detail, StringComparison.Ordinal);
        Assert.Equal(snapshotsBefore, host.ObservedSource.SnapshotCalls);
        Assert.False(host.Gate.IsReady);
    }
}
