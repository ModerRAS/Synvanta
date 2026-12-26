using System.Text;
using Microsoft.Data.Sqlite;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Audit;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.Persistence;
using Synvanta.Automation.Contracts.State;
using Synvanta.Automation.Persistence.Sqlite;
using Synvanta.Automation.TestSupport;

namespace Synvanta.Automation.Persistence.Tests;

internal sealed class TestStore : IDisposable
{
    private readonly TemporaryDatabase _temporary = new();

    public TestStore()
    {
        Database = new SqliteDatabase(_temporary.Path);
        Database.EnsureCreated();
        UnitOfWork = new SqliteUnitOfWork(Database);
    }

    public SqliteDatabase Database { get; }

    public SqliteUnitOfWork UnitOfWork { get; }

    public SqliteConnection OpenRawConnection()
    {
        var connection = new SqliteConnection($"Data Source={_temporary.Path};Pooling=False;");
        connection.Open();
        return connection;
    }

    public void Dispose()
    {
        UnitOfWork.Dispose();
        _temporary.Dispose();
    }
}

internal static class TestData
{
    public static readonly StateSchemaRef Schema = new(new StateSchemaId("test.schema"), 1);
    public static readonly UtcInstant FixedTime = new(new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero));

    public static RemotePosition Position(string token = "P:1") => new("test", token);

    public static StateProjection Projection(long revision, long balance = 100, string? positionToken = "P:1")
    {
        var state = new GameState(
            Schema,
            new ObjectValue(
            [
                new DomainField("Balance", new IntegerValue(balance)),
                new DomainField("Items", new IntegerValue(2)),
            ]));
        var derived = new DerivedState("test.derived", 1, Schema, new IntegerValue(balance + 2));
        return new StateProjection(
            new ProjectionRevision(revision),
            positionToken is null ? null : Position(positionToken),
            ObservationId.New(),
            ObservationId.New(),
            ConsistencyStatus.Consistent,
            state,
            derived);
    }

    public static Observation Observation(
        string rawPayload = "{\"ok\":true}",
        SourceId? source = null,
        ObservationProcessingStatus status = ObservationProcessingStatus.Applied,
        ObservationId? id = null)
    {
        return new Observation(
            id ?? ObservationId.New(),
            0,
            source ?? new SourceId("test-source"),
            "req-17",
            new ActionId(Guid.Parse("11111111-1111-4111-8111-111111111111")),
            FixedTime,
            "protocol.v7",
            Position("P:9"),
            new RawPayload("application/json", Encoding.UTF8.GetBytes(rawPayload)),
            new NormalizerRef("test.normalizer", 3),
            Schema,
            [new AbsoluteSet(StatePath.ForField("Balance"), new IntegerValue(42))],
            status,
            status is ObservationProcessingStatus.Quarantined or ObservationProcessingStatus.InvalidNormalization
                ? new ProjectionConflict("TestConflict", "quarantined for test", [StatePath.ForField("Balance")], true)
                : null);
    }

    public static AuditEventDraft Audit(string eventType = "ObservationApplied", ObservationId? observationId = null)
    {
        return new AuditEventDraft(
            FixedTime,
            eventType,
            "tests",
            observationId?.ToString(),
            observationId,
            null,
            null,
            new DomainObject(
                new DomainContractRef("audit.test", 1),
                new ObjectValue([new DomainField("note", new TextValue("ok"))])));
    }

    public static OutboxMessageDraft Outbox(string eventType = "TestOutboxRequested")
    {
        return new OutboxMessageDraft(
            eventType,
            new DomainObject(
                new DomainContractRef("outbox.test", 1),
                new ObjectValue([new DomainField("what", new TextValue("recalibrate"))])),
            FixedTime);
    }
}
