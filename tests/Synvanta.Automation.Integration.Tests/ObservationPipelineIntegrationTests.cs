using System.Text;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Audit;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.State;
using Synvanta.Automation.FakeAdapter;
using Synvanta.Automation.Host;
using Synvanta.Automation.Persistence.Sqlite;
using Synvanta.Automation.Simulation;
using Synvanta.Automation.TestSupport;
using Synvanta.Automation.Contracts.Persistence;
using Synvanta.Automation.Runtime;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Synvanta.Automation.Integration.Tests;

public sealed class ObservationPipelineIntegrationTests
{
    [Fact]
    public async Task Full_snapshot_initializes_projection_and_persists_observation_audit()
    {
        using var host = new ObservationTestHost(new FakeWorldState(1000, 3, 1));
        var envelope = await host.Fake.FetchSnapshotAsync();
        var result = await host.IngestAsync(envelope);

        Assert.Equal(ObservationProcessingStatus.Applied, result.Observation.Status);
        Assert.Equal(1, result.Observation.IngestSequence);
        var projection = Assert.IsType<StateProjection>(result.Projection);
        Assert.Equal(1, projection.Revision.Value);
        Assert.Equal(ConsistencyStatus.Consistent, projection.Consistency);
        Assert.Equal(Position("P:0"), projection.RemotePosition);
        Assert.Equal(result.Observation.Id, projection.LastSnapshotId);
        Assert.Equal(result.Observation.Id, projection.LastObservationId);
        Assert.Equal(1000, Field(projection.GameState!, FakeWorldNames.AccountBalance));
        Assert.Equal(3, Field(projection.GameState!, FakeWorldNames.ItemCount));
        Assert.Equal(1, Field(projection.GameState!, FakeWorldNames.PlayerLevel));
        Assert.Equal(1030, ((IntegerValue)projection.DerivedState!.Root).Value);

        var persisted = await host.ProjectionAsync();
        Assert.NotNull(persisted);
        Assert.Equal(projection.Revision, persisted!.Revision);
        Assert.Equal(projection.RemotePosition, persisted.RemotePosition);
        Assert.Equal(result.Observation.Id, persisted.LastSnapshotId);
        Assert.True(persisted.GameState!.Root.ValueEquals(projection.GameState!.Root));

        var storedObservation = await host.UnitOfWork.ReadAsync(
            (context, token) => context.Observations.GetAsync(result.Observation.Id, token)).AsTask();
        Assert.NotNull(storedObservation);
        Assert.Equal(envelope.Payload.Bytes, storedObservation!.RawPayload.Bytes);
        Assert.Equal("application/json", storedObservation.RawPayload.ContentType);

        var audit = await host.AuditAsync();
        Assert.Equal(
            [AuditEventTypes.ObservationReceived, AuditEventTypes.ObservationApplied, AuditEventTypes.ProjectionConsistencyChanged],
            audit.Select(entry => entry.EventType).ToArray());
        Assert.All(audit, entry => Assert.Equal(result.Observation.Id, entry.ObservationId));
        Assert.True(audit.Zip(audit.Skip(1), (left, right) => left.Sequence.Value < right.Sequence.Value).All(static ordered => ordered));
        Assert.Empty(await host.PendingOutboxAsync());

        var repeated = await host.IngestAsync(envelope);
        Assert.Equal(ObservationProcessingStatus.AppliedNoChange, repeated.Observation.Status);
        Assert.Equal(2, repeated.Observation.IngestSequence);
        var afterRepeat = await host.ProjectionAsync();
        Assert.Equal(1, afterRepeat!.Revision.Value);
        Assert.Equal(result.Observation.Id, afterRepeat.LastObservationId);
        Assert.Equal(
            [AuditEventTypes.ObservationReceived, AuditEventTypes.ObservationApplied, AuditEventTypes.ProjectionConsistencyChanged, AuditEventTypes.ObservationReceived, AuditEventTypes.ObservationAppliedNoChange],
            (await host.AuditAsync()).Select(entry => entry.EventType).ToArray());
    }

    [Fact]
    public async Task Set_and_delta_updates_apply_with_monotonic_revisions_and_positions()
    {
        using var host = new ObservationTestHost(new FakeWorldState(1000, 3, 1));
        await host.IngestSnapshotAsync();

        host.Fake.SetField(FakeWorldField.AccountBalance, 900);
        var setResult = await host.IngestNextChangeAsync();
        Assert.Equal(ObservationProcessingStatus.Applied, setResult.Observation.Status);
        Assert.IsType<AbsoluteSet>(Assert.Single(setResult.Observation.NormalizedUpdates));
        Assert.Equal(2, setResult.Projection!.Revision.Value);
        Assert.Equal(Position("P:1"), setResult.Projection.RemotePosition);
        Assert.Equal(900, Field(setResult.Projection.GameState!, FakeWorldNames.AccountBalance));

        host.Fake.AddToField(FakeWorldField.ItemCount, 2);
        var deltaResult = await host.IngestNextChangeAsync();
        var delta = Assert.IsType<RelativeDelta>(Assert.Single(deltaResult.Observation.NormalizedUpdates));
        Assert.Equal(Position("P:1"), delta.RequiredBase);
        Assert.Equal(3, deltaResult.Projection!.Revision.Value);
        Assert.Equal(Position("P:2"), deltaResult.Projection.RemotePosition);
        Assert.Equal(5, Field(deltaResult.Projection.GameState!, FakeWorldNames.ItemCount));
        Assert.Equal(950, ((IntegerValue)deltaResult.Projection.DerivedState!.Root).Value);
        Assert.Equal(deltaResult.Observation.Id, deltaResult.Projection.LastObservationId);
        Assert.Equal(setResult.Projection.LastSnapshotId, deltaResult.Projection.LastSnapshotId);

        var stored = await host.ProjectionAsync();
        Assert.Equal(3, stored!.Revision.Value);
        Assert.Equal(Position("P:2"), stored.RemotePosition);
        Assert.Equal(5, Field(stored.GameState!, FakeWorldNames.ItemCount));
    }

    [Fact]
    public async Task Duplicate_delta_is_quarantined_without_double_apply_and_requests_one_recalibration()
    {
        using var host = new ObservationTestHost(new FakeWorldState(1000, 3, 1));
        await host.IngestSnapshotAsync();
        host.Fake.AddToField(FakeWorldField.ItemCount, 2);
        var deltaEnvelope = await host.PullOneEnvelopeAsync();

        var first = await host.IngestAsync(deltaEnvelope);
        Assert.Equal(ObservationProcessingStatus.Applied, first.Observation.Status);
        Assert.Equal(5, Field(first.Projection!.GameState!, FakeWorldNames.ItemCount));
        var consistentRevision = first.Projection.Revision;

        var duplicate = await host.IngestAsync(deltaEnvelope);
        Assert.Equal(ObservationProcessingStatus.Quarantined, duplicate.Observation.Status);
        Assert.Equal(ProjectionConflictCodes.DeltaBaseMismatch, duplicate.Observation.Conflict!.Code);
        var quarantined = Assert.IsType<StateProjection>(duplicate.Projection);
        Assert.Equal(ConsistencyStatus.RecalibrationRequired, quarantined.Consistency);
        Assert.Equal(consistentRevision.Value + 1, quarantined.Revision.Value);
        Assert.Equal(5, Field(quarantined.GameState!, FakeWorldNames.ItemCount));
        Assert.Equal(Position("P:1"), quarantined.RemotePosition);
        Assert.Equal(first.Projection.LastObservationId, quarantined.LastObservationId);
        Assert.Single(await host.PendingOutboxAsync());

        var repeatedConflict = await host.IngestAsync(deltaEnvelope);
        Assert.Equal(ObservationProcessingStatus.Quarantined, repeatedConflict.Observation.Status);
        var stillQuarantined = repeatedConflict.Projection!;
        Assert.Equal(ConsistencyStatus.RecalibrationRequired, stillQuarantined.Consistency);
        Assert.Equal(quarantined.Revision.Value, stillQuarantined.Revision.Value);
        Assert.Equal(5, Field(stillQuarantined.GameState!, FakeWorldNames.ItemCount));
        Assert.Single(await host.PendingOutboxAsync());

        var recovered = await host.IngestSnapshotAsync();
        Assert.Equal(ObservationProcessingStatus.Applied, recovered.Observation.Status);
        Assert.Equal(ConsistencyStatus.Consistent, recovered.Projection!.Consistency);
        Assert.Equal(quarantined.Revision.Value + 1, recovered.Projection.Revision.Value);
        Assert.Equal(5, Field(recovered.Projection.GameState!, FakeWorldNames.ItemCount));
        Assert.Equal(Position("P:1"), recovered.Projection.RemotePosition);
        Assert.Single(await host.PendingOutboxAsync());

        var audit = await host.AuditAsync();
        Assert.Equal(2, audit.Count(entry => entry.EventType == AuditEventTypes.ObservationQuarantined));
        Assert.Equal(1, audit.Count(entry => entry.EventType == AuditEventTypes.RecalibrationRequested));
        var stored = await host.ObservationsAsync();
        Assert.Equal(5, stored.Count);
        Assert.Equal(deltaEnvelope.Payload.Bytes, stored[1].RawPayload.Bytes);
        Assert.Equal(deltaEnvelope.Payload.Bytes, stored[2].RawPayload.Bytes);
    }

    [Fact]
    public async Task Mixed_snapshot_and_delta_batch_is_quarantined_and_snapshot_recovers()
    {
        using var host = new ObservationTestHost(new FakeWorldState(1000, 3, 1));
        await host.IngestSnapshotAsync();
        host.Fake.SetField(FakeWorldField.AccountBalance, 850);
        var currentToken = host.Fake.CurrentPosition.Token;
        var payload = FakeWirePayloads.Updates(
            FakeWirePayloads.SnapshotUpdate(host.Fake.State),
            FakeWirePayloads.DeltaUpdate(FakeWorldField.ItemCount, FakeDeltaOperation.Add, 2, currentToken));
        var conflictEnvelope = host.Fake.InjectRawObservation(payload);

        var result = await host.IngestAsync(conflictEnvelope);
        Assert.Equal(ObservationProcessingStatus.Quarantined, result.Observation.Status);
        Assert.Equal(ProjectionConflictCodes.FullSnapshotNotExclusive, result.Observation.Conflict!.Code);
        Assert.Equal(ConsistencyStatus.RecalibrationRequired, result.Projection!.Consistency);
        Assert.Equal(2, result.Projection.Revision.Value);
        Assert.Equal(1000, Field(result.Projection.GameState!, FakeWorldNames.AccountBalance));
        Assert.Equal(3, Field(result.Projection.GameState!, FakeWorldNames.ItemCount));
        Assert.Equal(Position("P:0"), result.Projection.RemotePosition);
        Assert.IsType<FullSnapshot>(result.Observation.NormalizedUpdates[0]);
        Assert.IsType<RelativeDelta>(result.Observation.NormalizedUpdates[1]);
        Assert.Single(await host.PendingOutboxAsync());

        var recovered = await host.IngestSnapshotAsync();
        Assert.Equal(ObservationProcessingStatus.Applied, recovered.Observation.Status);
        Assert.Equal(ConsistencyStatus.Consistent, recovered.Projection!.Consistency);
        Assert.Equal(3, recovered.Projection.Revision.Value);
        Assert.Equal(850, Field(recovered.Projection.GameState!, FakeWorldNames.AccountBalance));
        Assert.Equal(Position("P:1"), recovered.Projection.RemotePosition);
    }

    [Fact]
    public async Task Out_of_order_deltas_are_quarantined_and_raw_observations_are_retained()
    {
        using var host = new ObservationTestHost(new FakeWorldState(1000, 3, 1));
        await host.IngestSnapshotAsync();
        host.Fake.AddToField(FakeWorldField.ItemCount, 2);
        host.Fake.AddToField(FakeWorldField.ItemCount, 3);
        var envelopes = await host.Fake.PullChangesAsync(null);
        Assert.Equal(2, envelopes.Count);

        var newerFirst = await host.IngestAsync(envelopes[1]);
        Assert.Equal(ObservationProcessingStatus.Quarantined, newerFirst.Observation.Status);
        Assert.Equal(ProjectionConflictCodes.DeltaBaseMismatch, newerFirst.Observation.Conflict!.Code);
        Assert.Equal(ConsistencyStatus.RecalibrationRequired, newerFirst.Projection!.Consistency);
        Assert.Equal(2, newerFirst.Projection.Revision.Value);
        Assert.Equal(3, Field(newerFirst.Projection.GameState!, FakeWorldNames.ItemCount));
        Assert.Equal(Position("P:0"), newerFirst.Projection.RemotePosition);

        var lateOlder = await host.IngestAsync(envelopes[0]);
        Assert.Equal(ObservationProcessingStatus.Quarantined, lateOlder.Observation.Status);
        Assert.Equal(ProjectionConflictCodes.ProjectionRequiresRecalibration, lateOlder.Observation.Conflict!.Code);
        Assert.Equal(2, lateOlder.Projection!.Revision.Value);
        Assert.Equal(3, Field(lateOlder.Projection.GameState!, FakeWorldNames.ItemCount));
        Assert.Single(await host.PendingOutboxAsync());

        var observations = await host.ObservationsAsync();
        Assert.Equal(3, observations.Count);
        Assert.Equal(1, observations[0].IngestSequence);
        Assert.Equal(2, observations[1].IngestSequence);
        Assert.Equal(3, observations[2].IngestSequence);
        Assert.Equal(envelopes[1].Payload.Bytes, observations[1].RawPayload.Bytes);
        Assert.Equal(envelopes[0].Payload.Bytes, observations[2].RawPayload.Bytes);

        var recovered = await host.IngestSnapshotAsync();
        Assert.Equal(ConsistencyStatus.Consistent, recovered.Projection!.Consistency);
        Assert.Equal(8, Field(recovered.Projection.GameState!, FakeWorldNames.ItemCount));
        Assert.Equal(Position("P:2"), recovered.Projection.RemotePosition);
        Assert.Equal(3, recovered.Projection.Revision.Value);
    }

    [Fact]
    public async Task Invalid_normalization_is_retained_and_requires_recalibration()
    {
        using var host = new ObservationTestHost(new FakeWorldState(1000, 3, 1));
        await host.IngestSnapshotAsync();
        var malformedEnvelope = host.Fake.InjectRawObservation("{not-valid-json");

        var result = await host.IngestAsync(malformedEnvelope);
        Assert.Equal(ObservationProcessingStatus.InvalidNormalization, result.Observation.Status);
        Assert.Equal(ProjectionConflictCodes.NormalizationFailed, result.Observation.Conflict!.Code);
        Assert.Empty(result.Observation.NormalizedUpdates);
        Assert.Null(result.Observation.Schema);
        Assert.Equal(ConsistencyStatus.RecalibrationRequired, result.Projection!.Consistency);
        Assert.Equal(1000, Field(result.Projection.GameState!, FakeWorldNames.AccountBalance));
        Assert.Single(await host.PendingOutboxAsync());

        var stored = (await host.ObservationsAsync())[1];
        Assert.Equal(Encoding.UTF8.GetBytes("{not-valid-json"), stored.RawPayload.Bytes);
        Assert.Equal("application/json", stored.RawPayload.ContentType);
        Assert.Equal(ObservationProcessingStatus.InvalidNormalization, stored.Status);

        var audit = await host.AuditAsync();
        Assert.Equal(1, audit.Count(entry => entry.EventType == AuditEventTypes.RecalibrationRequested));
        Assert.Equal(2, audit.Count(entry => entry.EventType == AuditEventTypes.ObservationQuarantined || entry.EventType == AuditEventTypes.ObservationApplied));
    }

    [Fact]
    public async Task Parallel_absolute_observations_serialize_without_lost_updates()
    {
        using var host = new ObservationTestHost(new FakeWorldState(1000, 3, 1));
        await host.IngestSnapshotAsync();
        const int count = 20;
        var envelopes = Enumerable.Range(0, count)
            .Select(index =>
            {
                var payload = FakeWirePayloads.Updates(
                    FakeWirePayloads.SetUpdate(FakeWorldField.AccountBalance, 500 + index));
                return new RawObservationEnvelope(
                    new SourceId(FakeWorldNames.SourceId),
                    "fake.v1",
                    $"parallel-{index}",
                    null,
                    Position($"Q:{index + 1}"),
                    new RawPayload("application/json", Encoding.UTF8.GetBytes(payload)));
            })
            .ToArray();

        var results = await Task.WhenAll(envelopes.Select(host.IngestAsync));

        Assert.All(results, static result => Assert.Equal(ObservationProcessingStatus.Applied, result.Observation.Status));
        var observations = await host.ObservationsAsync();
        Assert.Equal(count + 1, observations.Count);
        Assert.Equal(Enumerable.Range(1, count + 1).Select(static value => (long)value), observations.Select(static item => item.IngestSequence));
        var projection = await host.ProjectionAsync();
        Assert.Equal(count + 1, projection!.Revision.Value);
        Assert.Equal(ConsistencyStatus.Consistent, projection.Consistency);
        var last = observations[^1];
        var lastSet = Assert.IsType<AbsoluteSet>(Assert.Single(last.NormalizedUpdates));
        Assert.Equal(((IntegerValue)lastSet.Value).Value, Field(projection.GameState!, FakeWorldNames.AccountBalance));
        Assert.Equal(Position($"Q:{count}"), projection.RemotePosition);
        Assert.Equal(last.Id, projection.LastObservationId);
        var audit = await host.AuditAsync();
        Assert.Equal(3 + (count * 2), audit.Count);
        Assert.Equal(Enumerable.Range(1, audit.Count).Select(static value => (long)value), audit.Select(static entry => entry.Sequence.Value));
        Assert.Empty(await host.PendingOutboxAsync());
    }

    [Fact]
    public async Task Audit_write_failure_rolls_back_observation_projection_and_outbox_then_retry_succeeds()
    {
        using var host = new ObservationTestHost(new FakeWorldState(1000, 3, 1));
        await host.IngestSnapshotAsync();
        host.ExecuteControlSql("""
            CREATE TRIGGER fail_applied_audit BEFORE INSERT ON audit_events
            WHEN NEW.event_type = 'ObservationApplied'
            BEGIN
                SELECT RAISE(ABORT, 'injected audit failure');
            END;
            """);
        host.Fake.SetField(FakeWorldField.AccountBalance, 777);
        var pendingEnvelope = await host.PullOneEnvelopeAsync();

        await Assert.ThrowsAsync<PersistenceException>(() => host.IngestAsync(pendingEnvelope));

        var projectionAfterFailure = await host.ProjectionAsync();
        Assert.Equal(1, projectionAfterFailure!.Revision.Value);
        Assert.Equal(1000, Field(projectionAfterFailure.GameState!, FakeWorldNames.AccountBalance));
        Assert.Equal(Position("P:0"), projectionAfterFailure.RemotePosition);
        Assert.Single(await host.ObservationsAsync());
        Assert.Equal(3, (await host.AuditAsync()).Count);
        Assert.Empty(await host.PendingOutboxAsync());

        host.ExecuteControlSql("DROP TRIGGER fail_applied_audit;");
        var retried = await host.IngestAsync(pendingEnvelope);
        Assert.Equal(ObservationProcessingStatus.Applied, retried.Observation.Status);
        Assert.Equal(2, retried.Observation.IngestSequence);
        Assert.Equal(2, (await host.ProjectionAsync())!.Revision.Value);
        Assert.Equal(777, Field((await host.ProjectionAsync())!.GameState!, FakeWorldNames.AccountBalance));
        Assert.Equal(2, (await host.ObservationsAsync()).Count);
        Assert.Equal(5, (await host.AuditAsync()).Count);
    }

    [Fact]
    public async Task Host_initializes_snapshot_from_fake_adapter_and_polls_later_updates_into_sqlite()
    {
        using var database = new TemporaryDatabase();
        using var host = HostApplication.Build(
        [
            "--database", database.Path,
            "--poll-interval", "00:00:00.100",
            "--health-interval", "00:00:00.100",
            "--instance-name", "phase2-host-test",
        ]);

        var fake = host.Services.GetRequiredService<FakeExternalSystem>();
        var unitOfWork = host.Services.GetRequiredService<IUnitOfWork>();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await host.StartAsync(cts.Token);
        try
        {
            var projection = await WaitForProjectionAsync(
                unitOfWork,
                static current => current is not null && current.Consistency == ConsistencyStatus.Consistent && current.Revision.Value == 1,
                cts.Token);
            Assert.Equal(1000, Field(projection.GameState!, FakeWorldNames.AccountBalance));
            Assert.Equal(3, Field(projection.GameState!, FakeWorldNames.ItemCount));

            fake.SetField(FakeWorldField.AccountBalance, 800);
            fake.AddToField(FakeWorldField.ItemCount, 2);
            var updated = await WaitForProjectionAsync(
                unitOfWork,
                static current => current is not null && current.Revision.Value >= 3,
                cts.Token);
            Assert.Equal(800, Field(updated.GameState!, FakeWorldNames.AccountBalance));
            Assert.Equal(5, Field(updated.GameState!, FakeWorldNames.ItemCount));
            Assert.Equal(Position("P:2"), updated.RemotePosition);
            Assert.Equal(ConsistencyStatus.Consistent, updated.Consistency);
        }
        finally
        {
            await host.StopAsync(CancellationToken.None);
        }

        var reopenedDatabase = new SqliteDatabase(database.Path);
        using var reopenedUnitOfWork = new SqliteUnitOfWork(reopenedDatabase);
        var persisted = await reopenedUnitOfWork.ReadAsync(static (context, token) => context.States.GetCurrentAsync(token));
        Assert.NotNull(persisted);
        Assert.Equal(3, persisted!.Revision.Value);
        Assert.Equal(800, Field(persisted.GameState!, FakeWorldNames.AccountBalance));
        Assert.Equal(5, Field(persisted.GameState!, FakeWorldNames.ItemCount));
        var observations = await reopenedUnitOfWork.ReadAsync(static (context, token) => context.Observations.ListAsync(0, 100, token));
        Assert.Equal(3, observations.Count);
    }

    private static RemotePosition Position(string token) => new(FakeWorldNames.RemoteNamespace, token);

    private static long Field(GameState state, string name)
    {
        return ((IntegerValue)state.Root.Fields.Single(field => field.Name == name).Value).Value;
    }

    private static async Task<StateProjection> WaitForProjectionAsync(
        IUnitOfWork unitOfWork,
        Func<StateProjection?, bool> predicate,
        CancellationToken cancellationToken)
    {
        var deadline = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(10);
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var projection = await unitOfWork.ReadAsync(
                static (context, token) => context.States.GetCurrentAsync(token),
                cancellationToken);
            if (predicate(projection))
            {
                return projection!;
            }

            if (DateTimeOffset.UtcNow >= deadline)
            {
                throw new TimeoutException($"Projection did not reach the expected state. Last revision: {projection?.Revision.Value}, consistency: {projection?.Consistency}.");
            }

            await Task.Delay(50, cancellationToken);
        }
    }
}
