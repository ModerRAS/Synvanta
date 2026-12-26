using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Adapters;
using Synvanta.Automation.Contracts.Decisions;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.Recovery;
using Synvanta.Automation.Contracts.Runtime;
using Synvanta.Automation.Contracts.Scheduling;
using Synvanta.Automation.Contracts.State;
using Synvanta.Automation.Contracts.Verification;
using Synvanta.Automation.Core.Actions;
using Synvanta.Automation.Core.Decisions;
using Synvanta.Automation.Core.Observation;
using Synvanta.Automation.Core.Recovery;
using Synvanta.Automation.Core.Scheduling;
using Synvanta.Automation.Core.State;
using Synvanta.Automation.Core.Verification;
using Synvanta.Automation.FakeAdapter;
using Synvanta.Automation.Persistence.Sqlite;
using Synvanta.Automation.Simulation;
using Synvanta.Automation.TestSupport;

namespace Synvanta.Automation.Integration.Tests;

internal sealed class TestRuntimeGate : IRuntimeGate
{
    public bool IsReady { get; set; } = true;
    public bool IsRecovering => !IsReady;
}

internal sealed class DelegatingObservationSource(IObservationSource inner) : IObservationSource
{
    public Func<CancellationToken, ValueTask<RawObservationEnvelope>>? SnapshotOverride { get; set; }
    public int SnapshotCalls { get; private set; }

    public ValueTask<IReadOnlyList<RawObservationEnvelope>> PullChangesAsync(RemotePosition? knownPosition, CancellationToken cancellationToken = default)
        => inner.PullChangesAsync(knownPosition, cancellationToken);

    public ValueTask<RawObservationEnvelope> FetchSnapshotAsync(CancellationToken cancellationToken = default)
    {
        SnapshotCalls++;
        return SnapshotOverride is { } custom ? custom(cancellationToken) : inner.FetchSnapshotAsync(cancellationToken);
    }
}

internal sealed class Phase4TestHost : IDisposable
{
    public static readonly DateTimeOffset DefaultStart = new(2026, 4, 5, 6, 7, 8, TimeSpan.Zero);
    private readonly TemporaryDatabase _temporary = new();
    private readonly FakeWorldSchema _schema = new();

    public Phase4TestHost(
        FakeWorldState? initial = null,
        TimeSpan? verificationTimeout = null,
        DateTimeOffset? start = null,
        IObservationSource? source = null)
    {
        Start = start ?? DefaultStart;
        Clock = new ManualClock(Start);
        Database = new SqliteDatabase(_temporary.Path);
        Database.EnsureCreated();
        UnitOfWork = new SqliteUnitOfWork(Database);
        Server = new FakeExternalSystem(initial);
        ObservedSource = new DelegatingObservationSource(source ?? Server);
        Gate = new TestRuntimeGate();
        Catalog = new FakeActionCatalog(verificationTimeout ?? TimeSpan.FromSeconds(5));
        Verifier = new FakeGameVerifier();
        Coordinator = new VerificationCoordinator(UnitOfWork, Verifier, Clock, Gate);
        StateProjector = new StateProjector(_schema, new PortfolioScoreProjector());
        Pipeline = new ObservationPipeline([new FakeWorldNormalizer()], StateProjector, UnitOfWork, Clock, [Coordinator]);
        Decisions = new DecisionPipeline(Catalog, [new FakeBalanceAtLeastEvaluator()], UnitOfWork, Clock);
        Dispatcher = new ActionDispatcher(UnitOfWork, Server, Pipeline, Clock);
        Strategy = new FakeGameStrategy();
        Scheduler = new SchedulerCore(UnitOfWork, ObservedSource, Pipeline, Strategy, Decisions, [new FakeWorldConditionEvaluator()], Clock, Gate);
        Recovery = new RecoveryManager(UnitOfWork, Pipeline, ObservedSource, Coordinator, Scheduler, Clock);
    }

    public DateTimeOffset Start { get; }
    public ManualClock Clock { get; }
    public TemporaryDatabase Temporary => _temporary;
    public string DatabasePath => _temporary.Path;
    public SqliteDatabase Database { get; }
    public SqliteUnitOfWork UnitOfWork { get; }
    public FakeExternalSystem Server { get; }
    public DelegatingObservationSource ObservedSource { get; }
    public TestRuntimeGate Gate { get; }
    public FakeActionCatalog Catalog { get; }
    public FakeGameVerifier Verifier { get; }
    public VerificationCoordinator Coordinator { get; }
    public StateProjector StateProjector { get; }
    public ObservationPipeline Pipeline { get; }
    public DecisionPipeline Decisions { get; }
    public ActionDispatcher Dispatcher { get; }
    public FakeGameStrategy Strategy { get; }
    public SchedulerCore Scheduler { get; }
    public RecoveryManager Recovery { get; }

    public async Task<IngestResult> IngestServerSnapshotAsync()
        => await Pipeline.IngestAsync(await Server.FetchSnapshotAsync());

    public async Task<int> DrainPolledAsync()
    {
        var count = 0;
        foreach (var envelope in await Server.PullChangesAsync(null))
        {
            await Pipeline.IngestAsync(envelope);
            count++;
        }

        return count;
    }

    public async Task<StateProjection> GetProjectionAsync()
        => await UnitOfWork.ReadAsync(static (context, token) => context.States.GetCurrentAsync(token))
            ?? throw new InvalidOperationException("Projection is not initialized.");

    public async Task<ActionRecord?> GetActionAsync(ActionId id)
        => await UnitOfWork.ReadAsync((context, token) => context.Actions.GetAsync(id, token));

    public async Task<ActionId?> GetSlotHolderAsync()
        => await UnitOfWork.ReadAsync(static (context, token) => context.Actions.GetSlotHolderAsync(token));

    public async Task<IReadOnlyList<ActionTransition>> ListTransitionsAsync(ActionId id)
        => await UnitOfWork.ReadAsync((context, token) => context.Actions.ListTransitionsAsync(id, token));

    public async Task<IReadOnlyList<VerificationRecord>> ListVerificationsAsync(ActionId id)
        => await UnitOfWork.ReadAsync((context, token) => context.Actions.ListVerificationsAsync(id, token));

    public async Task<IReadOnlyList<ActionRecord>> ListNonTerminalAsync()
        => await UnitOfWork.ReadAsync(static (context, token) => context.Actions.ListNonTerminalAsync(token));

    public async Task<DecisionRecord> SubmitBuyItemAsync(ActionProposal? proposal = null, int quantity = 1)
    {
        var projection = await GetProjectionAsync();
        var chosen = proposal ?? FakeActionProposalFactory.CreateBuyItemProposal(projection, quantity);
        return await Decisions.SubmitAsync(chosen, new PolicyRef("test", 1), 0);
    }

    public async Task<RecoveryRun?> GetLatestRecoveryRunAsync()
        => await UnitOfWork.ReadAsync(static (context, token) => context.Recovery.GetLatestAsync(token));

    public static long Field(StateProjection projection, string name)
    {
        var state = projection.GameState ?? throw new InvalidOperationException("No game state.");
        foreach (var field in state.Root.Fields)
        {
            if (field.Name == name && field.Value is IntegerValue integer)
            {
                return integer.Value;
            }
        }

        throw new InvalidOperationException($"Field '{name}' not found.");
    }

    public void Dispose()
    {
        UnitOfWork.Dispose();
        _temporary.Dispose();
    }
}
