using Xunit;
using System.Text;
using Microsoft.Data.Sqlite;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Audit;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.Persistence;
using Synvanta.Automation.Contracts.State;
using Synvanta.Automation.Persistence.Sqlite;

namespace Synvanta.Automation.Persistence.Tests;

public sealed class SqlitePersistenceTests
{
    [Fact]
    public async Task EnsureCreated_is_idempotent_and_creates_expected_tables()
    {
        using var store = new TestStore();
        store.Database.EnsureCreated();

        using var connection = store.OpenRawConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table' ORDER BY name;";
        using var reader = await command.ExecuteReaderAsync();
        var tables = new List<string>();
        while (await reader.ReadAsync())
        {
            tables.Add(reader.GetString(0));
        }

        Assert.Contains("observations", tables);
        Assert.Contains("state_projections", tables);
        Assert.Contains("audit_events", tables);
        Assert.Contains("outbox_events", tables);
        Assert.Contains("schema_migrations", tables);
        Assert.Contains("actions", tables);
        Assert.Contains("action_transitions", tables);
        Assert.Contains("action_slot", tables);
        Assert.Contains("decisions", tables);
        Assert.Contains("verification_records", tables);
        Assert.Contains("dispatch_receipts", tables);
        Assert.Contains("inbound_observations", tables);
        Assert.Contains("action_evidence", tables);

        using var count = connection.CreateCommand();
        count.CommandText = "SELECT COUNT(*) FROM schema_migrations;";
        Assert.Equal(4L, (long)(await count.ExecuteScalarAsync())!);
        foreach (var phase4Table in new[] { "state_checkpoints", "recovery_runs", "schedules", "schedule_occurrences" })
        {
            Assert.Contains(phase4Table, tables);
        }
    }

    [Fact]
    public async Task Observation_round_trips_raw_payload_schema_updates_and_sequence()
    {
        using var store = new TestStore();
        var raw = "{\"message\":\"x\"}";
        var inserted = await store.UnitOfWork.ExecuteAsync(async (context, ct) =>
        {
            var first = await context.Observations.AddAsync(TestData.Observation(raw, status: ObservationProcessingStatus.Quarantined), ct);
            var second = await context.Observations.AddAsync(TestData.Observation("{\"message\":\"y\"}"), ct);
            return (first, second);
        });

        Assert.Equal(1, inserted.first.IngestSequence);
        Assert.Equal(2, inserted.second.IngestSequence);

        var loaded = await store.UnitOfWork.ReadAsync(async (context, ct) => await context.Observations.GetAsync(inserted.first.Id, ct));
        Assert.NotNull(loaded);
        Assert.Equal(inserted.first.Id, loaded!.Id);
        Assert.Equal(1, loaded.IngestSequence);
        Assert.Equal("test-source", loaded.Source.Value);
        Assert.Equal("req-17", loaded.RequestId);
        Assert.Equal(TestData.FixedTime, loaded.ReceivedAt);
        Assert.Equal("protocol.v7", loaded.ProtocolVersion);
        Assert.Equal(TestData.Position("P:9"), loaded.RemotePosition);
        Assert.Equal("application/json", loaded.RawPayload.ContentType);
        Assert.Equal(Encoding.UTF8.GetBytes(raw), loaded.RawPayload.Bytes);
        Assert.Equal(new NormalizerRef("test.normalizer", 3), loaded.Normalizer);
        Assert.Equal(TestData.Schema, loaded.Schema);
        Assert.Equal(ObservationProcessingStatus.Quarantined, loaded.Status);
        Assert.NotNull(loaded.Conflict);
        Assert.Equal("TestConflict", loaded.Conflict!.Code);
        var update = Assert.IsType<AbsoluteSet>(Assert.Single(loaded.NormalizedUpdates));
        Assert.Equal(StatePath.ForField("Balance"), update.Path);
        Assert.Equal(42, ((IntegerValue)update.Value).Value);

        var listed = await store.UnitOfWork.ReadAsync(async (context, ct) => await context.Observations.ListAsync(1, 10, ct));
        Assert.Single(listed);
        Assert.Equal(inserted.second.Id, listed[0].Id);
    }

    [Fact]
    public async Task Projection_and_remote_position_round_trip_while_stale_revision_is_rejected()
    {
        using var store = new TestStore();
        var initial = TestData.Projection(1, 100, "P:1");
        var second = TestData.Projection(2, 85, "P:2");

        await store.UnitOfWork.ExecuteAsync(async (context, ct) =>
        {
            await context.States.SaveProjectionAsync(null, initial, ct);
            await context.States.SaveProjectionAsync(initial, second, ct);
        });

        var loaded = await store.UnitOfWork.ReadAsync(async (context, ct) => await context.States.GetCurrentAsync(ct));
        Assert.NotNull(loaded);
        Assert.Equal(2, loaded!.Revision.Value);
        Assert.Equal(TestData.Position("P:2"), loaded.RemotePosition);
        Assert.Equal(ConsistencyStatus.Consistent, loaded.Consistency);
        Assert.Equal(85, ((IntegerValue)loaded.GameState!.Root.Fields[0].Value).Value);
        Assert.Equal(87, ((IntegerValue)loaded.DerivedState!.Root).Value);

        var stale = TestData.Projection(2, 1, "P:3");
        await Assert.ThrowsAsync<PersistenceConcurrencyException>(async () =>
            await store.UnitOfWork.ExecuteAsync(async (context, ct) =>
            {
                await context.States.SaveProjectionAsync(initial, stale, ct);
                return 0;
            }));

        await Assert.ThrowsAsync<PersistenceConcurrencyException>(async () =>
            await store.UnitOfWork.ExecuteAsync(async (context, ct) =>
            {
                await context.States.SaveProjectionAsync(null, TestData.Projection(1, 999), ct);
                return 0;
            }));

        var after = await store.UnitOfWork.ReadAsync(async (context, ct) => await context.States.GetCurrentAsync(ct));
        Assert.Equal(85, ((IntegerValue)after!.GameState!.Root.Fields[0].Value).Value);
        Assert.Equal(2, after.Revision.Value);
    }

    [Fact]
    public async Task Transaction_rolls_back_observation_projection_audit_and_outbox_on_exception()
    {
        using var store = new TestStore();
        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await store.UnitOfWork.ExecuteAsync(async (context, ct) =>
            {
                var observation = await context.Observations.AddAsync(TestData.Observation(), ct);
                await context.States.SaveProjectionAsync(null, TestData.Projection(1), ct);
                await context.Audit.AppendAsync(TestData.Audit(observationId: observation.Id), ct);
                await context.Outbox.AppendAsync(TestData.Outbox(), ct);
                throw new InvalidOperationException("simulated caller failure after all writes");
            }));

        var snapshot = await store.UnitOfWork.ReadAsync(async (context, ct) =>
        {
            var observations = await context.Observations.ListAsync(0, 100, ct);
            var projection = await context.States.GetCurrentAsync(ct);
            var audit = await context.Audit.ReadAsync(0, 100, ct);
            var outbox = await context.Outbox.ReadPendingAsync(100, ct);
            return (ObservationCount: observations.Count, projection, AuditCount: audit.Count, OutboxCount: outbox.Count);
        });
        Assert.Equal(0, snapshot.ObservationCount);
        Assert.Null(snapshot.projection);
        Assert.Equal(0, snapshot.AuditCount);
        Assert.Equal(0, snapshot.OutboxCount);

        var committed = await store.UnitOfWork.ExecuteAsync(async (context, ct) =>
        {
            var observation = await context.Observations.AddAsync(TestData.Observation(), ct);
            await context.States.SaveProjectionAsync(null, TestData.Projection(1), ct);
            await context.Audit.AppendAsync(TestData.Audit(observationId: observation.Id), ct);
            await context.Outbox.AppendAsync(TestData.Outbox(), ct);
            return observation.IngestSequence;
        });
        Assert.True(committed >= 1);
    }

    [Fact]
    public async Task Audit_write_failure_rolls_back_every_earlier_write_in_the_same_unit_of_work()
    {
        using var store = new TestStore();
        using (var connection = store.OpenRawConnection())
        using (var trigger = connection.CreateCommand())
        {
            trigger.CommandText = """
                CREATE TRIGGER fail_audit BEFORE INSERT ON audit_events
                WHEN NEW.event_type = 'fail-here'
                BEGIN SELECT RAISE(ABORT, 'injected audit failure'); END;
                """;
            _ = await trigger.ExecuteNonQueryAsync();
        }

        await Assert.ThrowsAsync<PersistenceException>(async () =>
            await store.UnitOfWork.ExecuteAsync(async (context, ct) =>
            {
                var observation = await context.Observations.AddAsync(TestData.Observation(), ct);
                await context.States.SaveProjectionAsync(null, TestData.Projection(1), ct);
                await context.Audit.AppendAsync(TestData.Audit("fail-here", observation.Id), ct);
                await context.Outbox.AppendAsync(TestData.Outbox(), ct);
                return 0;
            }));

        var counts = await store.UnitOfWork.ReadAsync(async (context, ct) =>
            (
                (await context.Observations.ListAsync(0, 100, ct)).Count,
                await context.States.GetCurrentAsync(ct),
                (await context.Audit.ReadAsync(0, 100, ct)).Count,
                (await context.Outbox.ReadPendingAsync(100, ct)).Count));
        Assert.Equal(0, counts.Item1);
        Assert.Null(counts.Item2);
        Assert.Equal(0, counts.Item3);
        Assert.Equal(0, counts.Item4);
    }

    [Fact]
    public async Task Audit_and_observation_tables_reject_updates_and_deletes()
    {
        using var store = new TestStore();
        _ = await store.UnitOfWork.ExecuteAsync(async (context, ct) =>
        {
            var observation = await context.Observations.AddAsync(TestData.Observation(), ct);
            return await context.Audit.AppendAsync(TestData.Audit(observationId: observation.Id), ct);
        });

        using var connection = store.OpenRawConnection();
        foreach (var sql in new[]
        {
            "UPDATE observations SET source = 'tampered';",
            "DELETE FROM observations;",
            "UPDATE audit_events SET actor = 'tampered';",
            "DELETE FROM audit_events;",
        })
        {
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            var exception = await Assert.ThrowsAsync<SqliteException>(async () => await command.ExecuteNonQueryAsync());
            Assert.Contains("immutable", exception.Message, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task Outbox_lists_pending_messages_and_marks_only_the_requested_message()
    {
        using var store = new TestStore();
        var messages = await store.UnitOfWork.ExecuteAsync(async (context, ct) =>
        {
            var first = await context.Outbox.AppendAsync(TestData.Outbox("FirstRequested"), ct);
            var second = await context.Outbox.AppendAsync(TestData.Outbox("SecondRequested"), ct);
            return (first, second);
        });

        await store.UnitOfWork.ExecuteAsync(async (context, ct) =>
        {
            await context.Outbox.MarkDispatchedAsync(messages.first.Sequence, TestData.FixedTime, ct);
            return 0;
        });

        var pending = await store.UnitOfWork.ReadAsync(async (context, ct) => await context.Outbox.ReadPendingAsync(100, ct));
        var remaining = Assert.Single(pending);
        Assert.Equal(messages.second.Sequence, remaining.Sequence);
        Assert.Equal("SecondRequested", remaining.EventType);
        Assert.Equal("recalibrate", ((TextValue)((ObjectValue)remaining.Payload.Values).Fields[0].Value).Value);
    }

    [Fact]
    public async Task Projection_integrity_hash_detects_out_of_band_tampering()
    {
        using var store = new TestStore();
        await store.UnitOfWork.ExecuteAsync(async (context, ct) =>
        {
            await context.States.SaveProjectionAsync(null, TestData.Projection(1, 100), ct);
            return 0;
        });

        using (var connection = store.OpenRawConnection())
        using (var tamper = connection.CreateCommand())
        {
            tamper.CommandText = "UPDATE state_projections SET projection_sha256 = '0000' WHERE scope_id = 'default';";
            Assert.Equal(1, await tamper.ExecuteNonQueryAsync());
        }

        await Assert.ThrowsAsync<PersistenceException>(async () =>
            await store.UnitOfWork.ReadAsync(async (context, ct) => await context.States.GetCurrentAsync(ct)));
    }
}