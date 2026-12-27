using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using MyGardenWorld.Game.Achievements;
using MyGardenWorld.Host;
using MyGardenWorld.Rules.Achievements;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Adapters;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.Persistence;
using Synvanta.Automation.Contracts.Runtime;

namespace MyGardenWorld.Game.Tests;

public sealed class AchievementHostIntegrationTests
{
    private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(20);

    [Fact]
    public async Task Real_engine_host_confirms_one_explicit_claim_and_never_resends_after_restart()
    {
        var world = new TestAchievementWorld();
        var policy = new AchievementClaimPolicy(true, new long[] { 10001 });
        var configuration = MyGardenWorldHostComposition.CreateAchievementConfiguration(null, policy) with
        {
            Config = AchievementScanConfigReader.Create(ValidRows()),
        };
        var databasePath = Path.Combine(Path.GetTempPath(), $"mygarden-achievement-{Guid.NewGuid():N}.db");
        try
        {
            using (var host = BuildAchievementHost(databasePath, world, configuration))
            {
                await host.StartAsync(TestContext.Current.CancellationToken);
                var actionId = await WaitForAcceptedAsync(world, TestContext.Current.CancellationToken);
                var unitOfWork = host.Services.GetRequiredService<IUnitOfWork>();
                var status = await WaitForActionStatusAsync(unitOfWork, actionId, ActionStatus.Confirmed, TestContext.Current.CancellationToken);
                Assert.Equal(ActionStatus.Confirmed, status);
                Assert.Equal(1, world.DispatchCalls);
                Assert.Equal(1, world.State.RecvMap[1]);
                Assert.Equal(0, world.State.RecvMap[2]);
                await Task.Delay(300, TestContext.Current.CancellationToken);
                Assert.Equal(1, world.DispatchCalls);
                await host.StopAsync(TestContext.Current.CancellationToken);
            }

            using (var restarted = BuildAchievementHost(databasePath, world, configuration))
            {
                await restarted.StartAsync(TestContext.Current.CancellationToken);
                await Task.Delay(600, TestContext.Current.CancellationToken);
                Assert.Equal(1, world.DispatchCalls);
                Assert.Equal(1, world.State.RecvMap[1]);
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
    public async Task Real_engine_host_dispatches_nothing_when_claim_policy_is_disabled()
    {
        var world = new TestAchievementWorld();
        var configuration = new AchievementHostConfiguration(
            AchievementScanConfigReader.Create(ValidRows()), AchievementClaimPolicy.Disabled);
        var databasePath = Path.Combine(Path.GetTempPath(), $"mygarden-achievement-off-{Guid.NewGuid():N}.db");
        try
        {
            using (var host = BuildAchievementHost(databasePath, world, configuration))
            {
                await host.StartAsync(TestContext.Current.CancellationToken);
                await Task.Delay(600, TestContext.Current.CancellationToken);
                Assert.Equal(0, world.DispatchCalls);
                Assert.Equal(0, world.State.RecvMap[1]);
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
    public async Task Real_engine_host_keeps_an_unconfirmed_inflight_claim_durably_blocked_across_restart()
    {
        var world = new TestAchievementWorld { OmitConfirmation = true };
        var policy = new AchievementClaimPolicy(true, new long[] { 10001 });
        var configuration = new AchievementHostConfiguration(AchievementScanConfigReader.Create(ValidRows()), policy);
        var databasePath = Path.Combine(Path.GetTempPath(), $"mygarden-achievement-inflight-{Guid.NewGuid():N}.db");
        try
        {
            using (var host = BuildAchievementHost(databasePath, world, configuration))
            {
                await host.StartAsync(TestContext.Current.CancellationToken);
                var actionId = await WaitForAcceptedAsync(world, TestContext.Current.CancellationToken);
                var unitOfWork = host.Services.GetRequiredService<IUnitOfWork>();
                Assert.Equal(ActionStatus.AwaitingObservation, await WaitForActionStatusAsync(unitOfWork, actionId, ActionStatus.AwaitingObservation, TestContext.Current.CancellationToken));
                await Task.Delay(300, TestContext.Current.CancellationToken);
                Assert.Equal(1, world.DispatchCalls);
                await host.StopAsync(TestContext.Current.CancellationToken);
            }

            using (var restarted = BuildAchievementHost(databasePath, world, configuration))
            {
                await restarted.StartAsync(TestContext.Current.CancellationToken);
                await Task.Delay(600, TestContext.Current.CancellationToken);
                Assert.Equal(1, world.DispatchCalls);
                Assert.Equal(1, world.State.RecvMap[1]);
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
        new JsonObject { ["id"] = -1, ["$classifications"] = JsonNode.Parse("[[1,2]]") },
        new JsonObject { ["id"] = 10001, ["value"] = 10 },
        new JsonObject { ["id"] = 10002, ["value"] = 20 },
        new JsonObject { ["id"] = 20001, ["value"] = 5 },
        new JsonObject { ["id"] = 20002, ["value"] = 7 },
    ];

    private static IHost BuildAchievementHost(
        string databasePath,
        TestAchievementWorld world,
        AchievementHostConfiguration configuration) =>
        MyGardenWorldHostComposition.BuildAchievementHost(
            [
                "--database", databasePath,
                "--instance-name", "mygarden-achievement-integration-test",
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

    private static async Task<ActionId> WaitForAcceptedAsync(TestAchievementWorld world, CancellationToken cancellationToken)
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

        throw new TimeoutException("The achievement action was not dispatched before the test deadline.");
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

    /// <summary>Test-only in-memory achievement world, not a transport or a real game account.</summary>
    private sealed class TestAchievementWorld : IObservationSource, IActionExecutor
    {
        private readonly object _gate = new();
        private readonly Dictionary<long, long> _progress = new() { [1] = 15, [2] = 5 };
        private readonly Dictionary<long, long> _recvMap = new() { [1] = 0, [2] = 0 };
        private int _dispatchCalls;
        private long _position;
        private ActionId? _acceptedActionId;

        public bool OmitConfirmation { get; init; }

        public int DispatchCalls => Volatile.Read(ref _dispatchCalls);

        public ActionId? AcceptedActionId
        {
            get { lock (_gate) { return _acceptedActionId; } }
        }

        public AchievementSnapshot State
        {
            get
            {
                lock (_gate)
                {
                    return new AchievementSnapshot(new Dictionary<long, long>(_progress), new Dictionary<long, long>(_recvMap));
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
                if (request.ActionType != AchievementGameContracts.ClaimAction
                    || !AchievementGameValues.TryReadTaskId(request.Parameters, out var taskId, out _)
                    || taskId != 10001
                    || _recvMap[taskId / 10_000] != 0)
                {
                    return ValueTask.FromResult(new DispatchReceipt(DispatchReceiptKind.NotExecuted, "InvalidAchievementClaim", []));
                }

                _recvMap[taskId / 10_000]++;
                _position++;
                _acceptedActionId = request.ActionId;
                if (OmitConfirmation)
                {
                    return ValueTask.FromResult(new DispatchReceipt(DispatchReceiptKind.Accepted, "ServerAcceptedWithoutCorrelatedObservation", []));
                }

                var response = BuildEnvelopeLocked(request.ActionId, "achievement-" + request.ActionId.Value.ToString("N"));
                return ValueTask.FromResult(new DispatchReceipt(DispatchReceiptKind.Accepted, "ServerAcceptedAchievementClaim", [response]));
            }
        }

        private RawObservationEnvelope BuildEnvelopeLocked(ActionId? actionId, string? requestId)
        {
            var snapshot = new AchievementSnapshot(new Dictionary<long, long>(_progress), new Dictionary<long, long>(_recvMap));
            var json = AchievementGameStateMapper.ToSyncValue(snapshot).ToJsonString();
            return new RawObservationEnvelope(
                AchievementGameContracts.Source,
                AchievementGameContracts.ProtocolVersion,
                requestId,
                actionId,
                new RemotePosition("mygarden.sync", "P:" + _position.ToString(CultureInfo.InvariantCulture)),
                new RawPayload(AchievementGameContracts.PayloadContentType, Encoding.UTF8.GetBytes(json)));
        }
    }
}
