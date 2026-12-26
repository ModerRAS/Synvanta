using Microsoft.Data.Sqlite;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Audit;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.Persistence;
using Synvanta.Automation.Contracts.State;
using Synvanta.Automation.Core.Observation;
using Synvanta.Automation.Core.State;
using Synvanta.Automation.FakeAdapter;
using Synvanta.Automation.Persistence.Sqlite;
using Synvanta.Automation.Simulation;
using Synvanta.Automation.TestSupport;

namespace Synvanta.Automation.Integration.Tests;

internal sealed class ObservationTestHost : IDisposable
{
    private readonly TemporaryDatabase _temporaryDatabase = new();

    public ObservationTestHost(FakeWorldState? initial = null)
    {
        DatabasePath = _temporaryDatabase.Path;
        Database = new SqliteDatabase(DatabasePath);
        Database.EnsureCreated();
        UnitOfWork = new SqliteUnitOfWork(Database);
        Clock = new ManualClock(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        Fake = new FakeExternalSystem(initial);
        Schema = new FakeWorldSchema();
        Projector = new StateProjector(Schema, new PortfolioScoreProjector());
        Pipeline = new ObservationPipeline([new FakeWorldNormalizer()], Projector, UnitOfWork, Clock);
    }

    public string DatabasePath { get; }

    public SqliteDatabase Database { get; }

    public SqliteUnitOfWork UnitOfWork { get; }

    public ManualClock Clock { get; }

    public FakeExternalSystem Fake { get; }

    public FakeWorldSchema Schema { get; }

    public StateProjector Projector { get; }

    public ObservationPipeline Pipeline { get; }

    public async Task<IngestResult> IngestSnapshotAsync()
    {
        return await Pipeline.IngestAsync(await Fake.FetchSnapshotAsync());
    }

    public async Task<IngestResult> IngestNextChangeAsync()
    {
        var changes = await Fake.PullChangesAsync(null);
        var envelope = Assert.Single(changes);
        return await Pipeline.IngestAsync(envelope);
    }

    public async Task<RawObservationEnvelope> PullOneEnvelopeAsync()
    {
        return Assert.Single(await Fake.PullChangesAsync(null));
    }

    public Task<IngestResult> IngestAsync(RawObservationEnvelope envelope) => Pipeline.IngestAsync(envelope).AsTask();

    public Task<StateProjection?> ProjectionAsync()
    {
        return UnitOfWork.ReadAsync(static (context, token) => context.States.GetCurrentAsync(token)).AsTask();
    }

    public Task<IReadOnlyList<Observation>> ObservationsAsync()
    {
        return UnitOfWork.ReadAsync(static (context, token) => context.Observations.ListAsync(0, 1000, token)).AsTask();
    }

    public Task<IReadOnlyList<AuditEvent>> AuditAsync()
    {
        return UnitOfWork.ReadAsync(static (context, token) => context.Audit.ReadAsync(0, 1000, token)).AsTask();
    }

    public Task<IReadOnlyList<OutboxMessage>> PendingOutboxAsync()
    {
        return UnitOfWork.ReadAsync(static (context, token) => context.Outbox.ReadPendingAsync(100, token)).AsTask();
    }

    public void ExecuteControlSql(string sql)
    {
        using var connection = new SqliteConnection($"Data Source={DatabasePath};Pooling=False;Default Timeout=5;");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        _ = command.ExecuteNonQuery();
    }

    public void Dispose()
    {
        UnitOfWork.Dispose();
        SqliteConnection.ClearAllPools();
        _temporaryDatabase.Dispose();
    }
}
