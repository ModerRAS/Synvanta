using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using MyGardenWorld.Game.Collection;
using MyGardenWorld.Host;
using MyGardenWorld.Rules.Collection;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Adapters;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.Persistence;
using Synvanta.Automation.Contracts.Runtime;

namespace MyGardenWorld.Game.Tests;

public sealed class CollectionHostIntegrationTests
{
    private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(20);

    [Fact]
    public async Task Real_engine_host_confirms_one_explicit_collection_claim_and_never_resends_after_restart()
    {
        var world = new TestCollectionWorld();
        var configuration = new CollectionHostConfiguration(
            CollectionStaticConfigReader.Create(ValidRows()),
            new CollectionClaimPolicy(true));
        var databasePath = Path.Combine(Path.GetTempPath(), $"mygarden-collection-host-{Guid.NewGuid():N}.db");
        try
        {
            using (var host = BuildCollectionHost(databasePath, world, configuration))
            {
                await host.StartAsync(TestContext.Current.CancellationToken);
                var actionId = await WaitForAcceptedAsync(world, TestContext.Current.CancellationToken);
                var unitOfWork = host.Services.GetRequiredService<IUnitOfWork>();
                var status = await WaitForActionStatusAsync(unitOfWork, actionId, ActionStatus.Confirmed, TestContext.Current.CancellationToken);
                Assert.Equal(ActionStatus.Confirmed, status);
                Assert.Equal(1, world.DispatchCalls);
                Assert.Equal([110001L, 110002L], world.State.Line(11).RecvIds);
                Assert.Empty(world.State.Line(12).RecvIds);
                await Task.Delay(300, TestContext.Current.CancellationToken);
                Assert.Equal(1, world.DispatchCalls);
                await host.StopAsync(TestContext.Current.CancellationToken);
            }

            using (var restarted = BuildCollectionHost(databasePath, world, configuration))
            {
                await restarted.StartAsync(TestContext.Current.CancellationToken);
                await Task.Delay(600, TestContext.Current.CancellationToken);
                Assert.Equal(1, world.DispatchCalls);
                Assert.Equal([110001L, 110002L], world.State.Line(11).RecvIds);
                await restarted.StopAsync(TestContext.Current.CancellationToken);
            }
        }
        finally
        {
            TryDelete(databasePath);
            TryDelete(databasePath + "-wal");
            TryDelete(databasePath + "-shm");
        }
    }

    [Fact]
    public async Task Real_engine_host_dispatches_nothing_when_collection_policy_is_disabled()
    {
        var world = new TestCollectionWorld();
        var configuration = new CollectionHostConfiguration(
            CollectionStaticConfigReader.Create(ValidRows()), CollectionClaimPolicy.Disabled);
        var databasePath = Path.Combine(Path.GetTempPath(), $"mygarden-collection-off-{Guid.NewGuid():N}.db");
        try
        {
            using (var host = BuildCollectionHost(databasePath, world, configuration))
            {
                await host.StartAsync(TestContext.Current.CancellationToken);
                await Task.Delay(600, TestContext.Current.CancellationToken);
                Assert.Equal(0, world.DispatchCalls);
                Assert.Empty(world.State.Line(11).RecvIds);
                await host.StopAsync(TestContext.Current.CancellationToken);
            }
        }
        finally
        {
            TryDelete(databasePath);
            TryDelete(databasePath + "-wal");
            TryDelete(databasePath + "-shm");
        }
    }

    [Fact]
    public async Task Real_engine_host_keeps_an_unconfirmed_inflight_collection_claim_durably_blocked_across_restart()
    {
        var world = new TestCollectionWorld { OmitConfirmation = true };
        var configuration = new CollectionHostConfiguration(
            CollectionStaticConfigReader.Create(ValidRows()), new CollectionClaimPolicy(true));
        var databasePath = Path.Combine(Path.GetTempPath(), $"mygarden-collection-inflight-{Guid.NewGuid():N}.db");
        try
        {
            using (var host = BuildCollectionHost(databasePath, world, configuration))
            {
                await host.StartAsync(TestContext.Current.CancellationToken);
                var actionId = await WaitForAcceptedAsync(world, TestContext.Current.CancellationToken);
                var unitOfWork = host.Services.GetRequiredService<IUnitOfWork>();
                Assert.Equal(ActionStatus.AwaitingObservation,
                    await WaitForActionStatusAsync(unitOfWork, actionId, ActionStatus.AwaitingObservation, TestContext.Current.CancellationToken));
                await Task.Delay(300, TestContext.Current.CancellationToken);
                Assert.Equal(1, world.DispatchCalls);
                await host.StopAsync(TestContext.Current.CancellationToken);
            }

            using (var restarted = BuildCollectionHost(databasePath, world, configuration))
            {
                await restarted.StartAsync(TestContext.Current.CancellationToken);
                await Task.Delay(600, TestContext.Current.CancellationToken);
                Assert.Equal(1, world.DispatchCalls);
                Assert.Equal([110001L, 110002L], world.State.Line(11).RecvIds);
                await restarted.StopAsync(TestContext.Current.CancellationToken);
            }
        }
        finally
        {
            TryDelete(databasePath);
            TryDelete(databasePath + "-wal");
            TryDelete(databasePath + "-shm");
        }
    }

    private static List<JsonObject> ValidRows() =>
    [
        new JsonObject { ["id"] = -1 },
        new JsonObject { ["type"] = 11, ["id"] = 110000, ["lvl"] = 0, ["exp"] = 0 },
        new JsonObject { ["type"] = 11, ["id"] = 110001, ["lvl"] = 1, ["exp"] = 10 },
        new JsonObject { ["type"] = 11, ["id"] = 110002, ["lvl"] = 2, ["exp"] = 20 },
        new JsonObject { ["type"] = 12, ["id"] = 120001, ["lvl"] = 1, ["exp"] = 5 },
        new JsonObject { ["type"] = 12, ["id"] = 120002, ["lvl"] = 2, ["exp"] = 10 },
        new JsonObject { ["type"] = 13, ["id"] = 130001, ["lvl"] = 1, ["exp"] = 30 },
    ];

    private static IHost BuildCollectionHost(
        string databasePath,
        TestCollectionWorld world,
        CollectionHostConfiguration configuration) =>
        MyGardenWorldHostComposition.BuildCollectionHost(
            [
                "--database", databasePath,
                "--instance-name", "mygarden-collection-integration-test",
                "--health-interval", "00:00:00.100",
                "--poll-interval", "00:00:00.100",
                "--action-interval", "00:00:00.100",
                "--strategy-interval", "00:00:00.100",
                "--recovery-interval", "00:00:00.100",
            ],
            configuration,
            services =>
            {
                services.AddSingleton(world);
                services.AddSingleton<IObservationSource>(world);
                services.AddSingleton<IActionExecutor>(world);
            });

    private static async Task<ActionId> WaitForAcceptedAsync(TestCollectionWorld world, CancellationToken cancellationToken)
    {
        var deadline = DateTime.UtcNow + WaitTimeout;
        while (DateTime.UtcNow < deadline)
        {
            if (world.AcceptedActionId is { } actionId)
            {
                return actionId;
            }

            await Task.Delay(50, cancellationToken);
        }

        throw new TimeoutException("The collection action was not dispatched before the test deadline.");
    }

    private static async Task<ActionStatus?> WaitForActionStatusAsync(IUnitOfWork unitOfWork, ActionId actionId, ActionStatus expected, CancellationToken cancellationToken)
    {
        var deadline = DateTime.UtcNow + WaitTimeout;
        while (DateTime.UtcNow < deadline)
        {
            var status = await ReadActionStatusAsync(unitOfWork, actionId, cancellationToken);
            if (status == expected)
            {
                return status;
            }

            await Task.Delay(50, cancellationToken);
        }

        return await ReadActionStatusAsync(unitOfWork, actionId, cancellationToken);
    }

    private static async Task<ActionStatus?> ReadActionStatusAsync(IUnitOfWork unitOfWork, ActionId actionId, CancellationToken cancellationToken)
    {
        var action = await unitOfWork.ReadAsync(
            async (context, token) => await context.Actions.GetAsync(actionId, token),
            cancellationToken);
        return action?.Status;
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    /// <summary>Test-only in-memory collection world, not a transport or real game account.</summary>
    private sealed class TestCollectionWorld : IObservationSource, IActionExecutor
    {
        private readonly object _gate = new();
        private readonly Dictionary<long, CollectionLineState> _lines = new()
        {
            [11] = new CollectionLineState(25, []),
            [12] = new CollectionLineState(0, []),
            [13] = new CollectionLineState(0, []),
        };
        private int _dispatchCalls;
        private long _position;
        private ActionId? _acceptedActionId;

        public bool OmitConfirmation { get; init; }

        public int DispatchCalls => Volatile.Read(ref _dispatchCalls);

        public ActionId? AcceptedActionId
        {
            get { lock (_gate) { return _acceptedActionId; } }
        }

        public CollectionSnapshot State
        {
            get
            {
                lock (_gate)
                {
                    return new CollectionSnapshot(new Dictionary<long, CollectionLineState>(_lines));
                }
            }
        }

        public ValueTask<RawObservationEnvelope> FetchSnapshotAsync(CancellationToken cancellationToken = default)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return ValueTask.FromCanceled<RawObservationEnvelope>(cancellationToken);
            }

            lock (_gate)
            {
                return ValueTask.FromResult(BuildEnvelopeLocked(actionId: null, requestId: null));
            }
        }

        public ValueTask<IReadOnlyList<RawObservationEnvelope>> PullChangesAsync(RemotePosition? knownPosition, CancellationToken cancellationToken = default)
        {
            _ = knownPosition;
            return ValueTask.FromResult<IReadOnlyList<RawObservationEnvelope>>([]);
        }

        public ValueTask<DispatchReceipt> DispatchAsync(ActionDispatchRequest request, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(request);
            Interlocked.Increment(ref _dispatchCalls);
            lock (_gate)
            {
                if (request.ActionType != CollectionGameContracts.ClaimAction
                    || !CollectionGameValues.TryReadType(request.Parameters, out var type, out _)
                    || type != 11
                    || _lines[type].RecvIds.Count != 0)
                {
                    return ValueTask.FromResult(new DispatchReceipt(DispatchReceiptKind.NotExecuted, "InvalidCollectionClaim", []));
                }

                _lines[type] = _lines[type] with { RecvIds = [110001, 110002] };
                _position++;
                _acceptedActionId = request.ActionId;
                if (OmitConfirmation)
                {
                    return ValueTask.FromResult(new DispatchReceipt(DispatchReceiptKind.Accepted, "ServerAcceptedWithoutCorrelatedObservation", []));
                }

                var response = BuildEnvelopeLocked(request.ActionId, "collection-" + request.ActionId.Value.ToString("N"));
                return ValueTask.FromResult(new DispatchReceipt(DispatchReceiptKind.Accepted, "ServerAcceptedCollectionClaim", [response]));
            }
        }

        private RawObservationEnvelope BuildEnvelopeLocked(ActionId? actionId, string? requestId)
        {
            var snapshot = new CollectionSnapshot(new Dictionary<long, CollectionLineState>(_lines));
            var json = CollectionGameStateMapper.ToSyncValue(snapshot).ToJsonString();
            return new RawObservationEnvelope(
                CollectionGameContracts.Source,
                CollectionGameContracts.ProtocolVersion,
                requestId,
                actionId,
                new RemotePosition("mygarden.sync", "P:" + _position.ToString(CultureInfo.InvariantCulture)),
                new RawPayload(CollectionGameContracts.PayloadContentType, Encoding.UTF8.GetBytes(json)));
        }
    }
}
