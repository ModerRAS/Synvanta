using Microsoft.Data.Sqlite;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Audit;
using Synvanta.Automation.Contracts.Decisions;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.Persistence;
using Synvanta.Automation.Contracts.State;
using Synvanta.Automation.Contracts.Verification;
using Synvanta.Automation.Core.Actions;
using Synvanta.Automation.Core.Decisions;
using Synvanta.Automation.Core.Observation;
using Synvanta.Automation.Core.State;
using Synvanta.Automation.Core.Verification;
using Synvanta.Automation.FakeAdapter;
using Synvanta.Automation.Persistence.Sqlite;
using Synvanta.Automation.Simulation;
using Synvanta.Automation.TestSupport;

namespace Synvanta.Automation.Integration.Tests;

/// <summary>Manually driven Phase 3 composition. No hosted workers run, so tests control every dispatch and tick.</summary>
internal sealed class ActionTestHost : IDisposable
{
    private static readonly DateTimeOffset Start = new(2026, 3, 4, 5, 6, 7, TimeSpan.Zero);
    private readonly TemporaryDatabase _temporary = new();
    private readonly SqliteDatabase _database;
    private readonly Func<StateProjection, ActionProposal, bool>? _acceptProposal;

    public ActionTestHost(
        FakeWorldState? initial = null,
        TimeSpan? verificationTimeout = null,
        DateTimeOffset? start = null,
        Func<StateProjection, ActionProposal, bool>? acceptProposal = null,
        IEnumerable<IPreconditionEvaluator>? preconditionEvaluators = null,
        IActionVerifier? verifier = null)
    {
        _acceptProposal = acceptProposal;
        _database = new SqliteDatabase(_temporary.Path);
        _database.EnsureCreated();
        UnitOfWork = new SqliteUnitOfWork(_database);
        Clock = new ManualClock(start ?? Start);
        Server = new FakeExternalSystem(initial);
        Projector = new StateProjector(new FakeWorldSchema(), new PortfolioScoreProjector());
        Verifier = verifier ?? new FakeGameVerifier();
        Coordinator = new VerificationCoordinator(UnitOfWork, Verifier, Clock);
        Pipeline = new ObservationPipeline([new FakeWorldNormalizer()], Projector, UnitOfWork, Clock, [Coordinator]);
        Catalog = new FakeActionCatalog(verificationTimeout ?? TimeSpan.FromSeconds(5));
        Decisions = new DecisionPipeline(Catalog, preconditionEvaluators ?? [new FakeBalanceAtLeastEvaluator()], UnitOfWork, Clock);
        Dispatcher = new ActionDispatcher(UnitOfWork, Server, Pipeline, Clock);
        Strategy = new FakeGameStrategy();
    }

    public string DatabasePath => _temporary.Path;
    public SqliteUnitOfWork UnitOfWork { get; }
    public ManualClock Clock { get; }
    public FakeExternalSystem Server { get; }
    public StateProjector Projector { get; }
    public IActionVerifier Verifier { get; }
    public VerificationCoordinator Coordinator { get; }
    public ObservationPipeline Pipeline { get; }
    public FakeActionCatalog Catalog { get; }
    public DecisionPipeline Decisions { get; }
    public ActionDispatcher Dispatcher { get; }
    public FakeGameStrategy Strategy { get; }

    public async Task<StateProjection> IngestInitialSnapshotAsync()
    {
        var envelope = await Server.FetchSnapshotAsync();
        var result = await Pipeline.IngestAsync(envelope);
        return result.Projection ?? throw new InvalidOperationException("Initial snapshot did not produce a projection.");
    }

    public async Task<DecisionRecord> ProposeNextAsync()
    {
        var projection = await GetProjectionAsync();
        var proposals = await Strategy.ProposeAsync(new StrategyContext(projection, Clock.UtcNow, 0));
        foreach (var proposal in proposals)
        {
            if (_acceptProposal is null || _acceptProposal(projection, proposal))
            {
                return await Decisions.SubmitAsync(proposal, Strategy.Policy, 0);
            }
        }

        throw new InvalidOperationException("The fake strategy proposed no acceptable action.");
    }

    public async Task<StateProjection> GetProjectionAsync()
    {
        return await UnitOfWork.ReadAsync(static async (context, token) =>
            await context.States.GetCurrentAsync(token) ?? throw new InvalidOperationException("No projection."));
    }

    public async Task<ActionRecord?> GetActionAsync(ActionId actionId)
    {
        return await UnitOfWork.ReadAsync((context, token) => context.Actions.GetAsync(actionId, token));
    }

    public async Task<ActionRecord?> GetSlotHolderActionAsync()
    {
        return await UnitOfWork.ReadAsync(async (context, token) =>
        {
            var holder = await context.Actions.GetSlotHolderAsync(token);
            return holder is null ? null : await context.Actions.GetAsync(holder.Value, token);
        });
    }

    public async Task<IReadOnlyList<ActionRecord>> ListActionsAsync()
    {
        return await UnitOfWork.ReadAsync(static (context, token) => context.Actions.ListAsync(token));
    }

    public Task<IReadOnlyList<ActionRecord>> ActionsAsync() => ListActionsAsync();

    public async Task<ActionId?> GetSlotHolderAsync()
    {
        return await UnitOfWork.ReadAsync(static (context, token) => context.Actions.GetSlotHolderAsync(token));
    }

    public async Task<IReadOnlyList<AuditEvent>> AuditAsync()
    {
        return await UnitOfWork.ReadAsync(static (context, token) => context.Audit.ReadAsync(0, 2000, token));
    }

    public async Task<IReadOnlyList<ActionTransition>> ListTransitionsAsync(ActionId actionId)
    {
        return await UnitOfWork.ReadAsync((context, token) => context.Actions.ListTransitionsAsync(actionId, token));
    }

    public async Task<IReadOnlyList<VerificationRecord>> ListVerificationsAsync(ActionId actionId)
    {
        return await UnitOfWork.ReadAsync((context, token) => context.Actions.ListVerificationsAsync(actionId, token));
    }

    public async Task<DispatchReceiptRecord?> GetReceiptAsync(ActionId actionId)
    {
        return await UnitOfWork.ReadAsync((context, token) => context.Actions.GetDispatchReceiptAsync(actionId, token));
    }

    public async Task<DecisionRecord?> GetDecisionAsync(DecisionId decisionId)
    {
        return await UnitOfWork.ReadAsync((context, token) => context.Decisions.GetAsync(decisionId, token));
    }

    public IReadOnlyList<(InboundObservationId Id, ObservationId? ConsumedObservationId)> ReadInboundRows()
    {
        using var connection = new SqliteConnection($"Data Source={DatabasePath};Pooling=False;");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT inbound_id, consumed_observation_id FROM inbound_observations ORDER BY inbound_sequence";
        using var reader = command.ExecuteReader();
        var rows = new List<(InboundObservationId, ObservationId?)>();
        while (reader.Read())
        {
            var id = new InboundObservationId(Guid.Parse(reader.GetString(0)));
            ObservationId? consumed = reader.IsDBNull(1) ? null : new ObservationId(Guid.Parse(reader.GetString(1)));
            rows.Add((id, consumed));
        }

        return rows;
    }

    public async Task ExecuteSqlAsync(string sql)
    {
        using var connection = new SqliteConnection($"Data Source={DatabasePath};Pooling=False;");
        await connection.OpenAsync();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    public async Task<long> QueryScalarLongAsync(string sql)
    {
        using var connection = new SqliteConnection($"Data Source={DatabasePath};Pooling=False;");
        await connection.OpenAsync();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(await command.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture);
    }

    public async Task<int> DrainPolledAsync()
    {
        var envelopes = await Server.PullChangesAsync(null);
        foreach (var envelope in envelopes)
        {
            await Pipeline.IngestAsync(envelope);
        }

        return envelopes.Count;
    }

    public static long ReadField(StateProjection projection, string field)
    {
        var state = projection.GameState ?? throw new InvalidOperationException("Projection has no game state.");
        foreach (var item in state.Root.Fields)
        {
            if (item.Name == field && item.Value is IntegerValue integer)
            {
                return integer.Value;
            }
        }

        throw new InvalidOperationException($"Field '{field}' not found.");
    }

    public void Dispose()
    {
        UnitOfWork.Dispose();
        _temporary.Dispose();
    }
}