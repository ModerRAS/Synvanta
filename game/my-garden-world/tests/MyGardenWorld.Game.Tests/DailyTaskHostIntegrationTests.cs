using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using MyGardenWorld.Game.DailyTasks;
using MyGardenWorld.Host;
using MyGardenWorld.Rules.DailyTasks;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Adapters;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.Persistence;
using Synvanta.Automation.Contracts.Runtime;

namespace MyGardenWorld.Game.Tests;

public sealed class DailyTaskHostIntegrationTests
{
    private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(20);
    private static readonly UtcInstant Now = new(new DateTimeOffset(2026, 12, 27, 12, 0, 0, TimeSpan.Zero));

    [Fact]
    public async Task Real_engine_host_confirms_one_explicit_daily_task_and_never_resends_after_restart()
    {
        var clock = new FixedTestClock(Now);
        var world = new TestDailyTaskWorld();
        var configuration = Configuration(clock, new DailyTaskClaimPolicy(true));
        var databasePath = Path.Combine(Path.GetTempPath(), $"mygarden-dailytask-host-{Guid.NewGuid():N}.db");
        try
        {
            using (var host = BuildDailyTaskHost(databasePath, world, configuration))
            {
                await host.StartAsync(TestContext.Current.CancellationToken);
                var actionId = await WaitForAcceptedAsync(world, TestContext.Current.CancellationToken);
                var unitOfWork = host.Services.GetRequiredService<IUnitOfWork>();
                var status = await WaitForActionStatusAsync(unitOfWork, actionId, ActionStatus.Confirmed, TestContext.Current.CancellationToken);
                Assert.Equal(ActionStatus.Confirmed, status);
                Assert.Equal(1, world.DispatchCalls);
                Assert.Contains(4L, world.State.RecvMapKeys);
                Assert.Equal(50d, world.State.StateScore);
                await Task.Delay(300, TestContext.Current.CancellationToken);
                Assert.Equal(1, world.DispatchCalls);
                await host.StopAsync(TestContext.Current.CancellationToken);
            }

            using (var restarted = BuildDailyTaskHost(databasePath, world, configuration))
            {
                await restarted.StartAsync(TestContext.Current.CancellationToken);
                await Task.Delay(600, TestContext.Current.CancellationToken);
                Assert.Equal(1, world.DispatchCalls);
                Assert.Contains(4L, world.State.RecvMapKeys);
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
    public async Task Real_engine_host_dispatches_nothing_when_daily_task_policy_is_disabled()
    {
        var clock = new FixedTestClock(Now);
        var world = new TestDailyTaskWorld();
        var configuration = Configuration(clock, DailyTaskClaimPolicy.Disabled);
        var databasePath = Path.Combine(Path.GetTempPath(), $"mygarden-dailytask-off-{Guid.NewGuid():N}.db");
        try
        {
            using (var host = BuildDailyTaskHost(databasePath, world, configuration))
            {
                await host.StartAsync(TestContext.Current.CancellationToken);
                await Task.Delay(600, TestContext.Current.CancellationToken);
                Assert.Equal(0, world.DispatchCalls);
                Assert.Empty(world.State.RecvMapKeys);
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
    public async Task Real_engine_host_keeps_an_unconfirmed_inflight_daily_task_durably_blocked_across_restart()
    {
        var clock = new FixedTestClock(Now);
        var world = new TestDailyTaskWorld { OmitConfirmation = true };
        var configuration = Configuration(clock, new DailyTaskClaimPolicy(true));
        var databasePath = Path.Combine(Path.GetTempPath(), $"mygarden-dailytask-inflight-{Guid.NewGuid():N}.db");
        try
        {
            using (var host = BuildDailyTaskHost(databasePath, world, configuration))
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

            using (var restarted = BuildDailyTaskHost(databasePath, world, configuration))
            {
                await restarted.StartAsync(TestContext.Current.CancellationToken);
                await Task.Delay(600, TestContext.Current.CancellationToken);
                Assert.Equal(1, world.DispatchCalls);
                Assert.Contains(4L, world.State.RecvMapKeys);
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

    private static DailyTaskHostConfiguration Configuration(FixedTestClock clock, DailyTaskClaimPolicy policy) =>
        new(ValidConfig(), policy, TimeZoneInfo.Utc, clock);

    private static DailyTaskStaticConfig ValidConfig() => DailyTaskStaticConfigReader.Create([
        new JsonObject { ["id"] = -1, ["$refreshTime"] = new JsonArray(JsonValue.Create(0)) },
        new JsonObject { ["id"] = 40001, ["type"] = 4, ["score"] = 15, ["rewards"] = new JsonArray(new JsonArray(JsonValue.Create(2), JsonValue.Create(10))) },
        new JsonObject { ["id"] = 30060001, ["type"] = 3006, ["score"] = 20, ["rewards"] = new JsonArray(new JsonArray(JsonValue.Create(2), JsonValue.Create(10))) },
    ]);

    private static IHost BuildDailyTaskHost(
        string databasePath,
        TestDailyTaskWorld world,
        DailyTaskHostConfiguration configuration) =>
        MyGardenWorldHostComposition.BuildDailyTaskHost(
            [
                "--database", databasePath,
                "--instance-name", "mygarden-dailytask-integration-test",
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

    private static async Task<ActionId> WaitForAcceptedAsync(TestDailyTaskWorld world, CancellationToken cancellationToken)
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

        throw new TimeoutException("The daily task action was not dispatched before the test deadline.");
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

    private sealed class FixedTestClock(UtcInstant now) : IClock
    {
        public UtcInstant UtcNow { get; } = now;

        public Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken = default) => Task.Delay(delay, cancellationToken);
    }

    /// <summary>Test-only in-memory daily task world, not a game transport.</summary>
    private sealed class TestDailyTaskWorld : IObservationSource, IActionExecutor
    {
        private readonly object _gate = new();
        private DailyTaskSnapshot _snapshot = new(
            new Dictionary<long, DailyTaskMapEntry>
            {
                [40001] = new(40001, 500, 40001, 1, null),
                [30060001] = new(30060001, 30, null, 1, null),
            },
            new Dictionary<long, double> { [4] = 500, [3006] = 10 },
            new HashSet<long>(),
            35,
            Now.Value.ToUnixTimeMilliseconds());
        private int _dispatchCalls;
        private long _position;
        private ActionId? _acceptedActionId;

        public bool OmitConfirmation { get; init; }

        public int DispatchCalls => Volatile.Read(ref _dispatchCalls);

        public ActionId? AcceptedActionId
        {
            get { lock (_gate) { return _acceptedActionId; } }
        }

        public DailyTaskSnapshot State
        {
            get { lock (_gate) { return _snapshot; } }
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
                if (request.ActionType != DailyTaskGameContracts.ClaimAction
                    || !DailyTaskGameValues.TryReadTaskId(request.Parameters, out var taskId, out _)
                    || taskId != 40001
                    || _snapshot.RecvMapKeys.Contains(4))
                {
                    return ValueTask.FromResult(new DispatchReceipt(DispatchReceiptKind.NotExecuted, "InvalidDailyTaskClaim", []));
                }

                var entries = new Dictionary<long, DailyTaskMapEntry>(_snapshot.TaskMap)
                {
                    [40001] = _snapshot.TaskMap[40001] with { Status = 3 },
                };
                _snapshot = _snapshot with
                {
                    TaskMap = entries,
                    RecvMapKeys = new HashSet<long> { 4 },
                    StateScore = 50,
                };
                _position++;
                _acceptedActionId = request.ActionId;
                if (OmitConfirmation)
                {
                    return ValueTask.FromResult(new DispatchReceipt(DispatchReceiptKind.Accepted, "ServerAcceptedWithoutCorrelatedObservation", []));
                }

                var response = BuildEnvelopeLocked(request.ActionId, "dailytask-" + request.ActionId.Value.ToString("N"));
                return ValueTask.FromResult(new DispatchReceipt(DispatchReceiptKind.Accepted, "ServerAcceptedDailyTaskClaim", [response]));
            }
        }

        private RawObservationEnvelope BuildEnvelopeLocked(ActionId? actionId, string? requestId)
        {
            var json = DailyTaskGameStateMapper.ToSyncValue(_snapshot).ToJsonString();
            return new RawObservationEnvelope(
                DailyTaskGameContracts.Source,
                DailyTaskGameContracts.ProtocolVersion,
                requestId,
                actionId,
                new RemotePosition("mygarden.sync", "P:" + _position.ToString(CultureInfo.InvariantCulture)),
                new RawPayload(DailyTaskGameContracts.PayloadContentType, Encoding.UTF8.GetBytes(json)));
        }
    }
}
