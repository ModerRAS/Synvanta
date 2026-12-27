using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using MyGardenWorld.Game.Pearl;
using MyGardenWorld.Host;
using MyGardenWorld.Rules.Pearl;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Adapters;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.Persistence;
using Synvanta.Automation.Contracts.Runtime;

namespace MyGardenWorld.Game.Tests;

public sealed class PearlDailyFreeHostIntegrationTests
{
    private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(20);
    private static readonly TimeZoneInfo Utc8 = TimeZoneInfo.CreateCustomTimeZone("test-utc8", TimeSpan.FromHours(8), "UTC+8", "UTC+8");
    private static readonly UtcInstant Now = new(DateTimeOffset.Parse("2026-12-31T16:30:00Z", CultureInfo.InvariantCulture));
    private static long Unix(string iso) => DateTimeOffset.Parse(iso, CultureInfo.InvariantCulture).ToUnixTimeMilliseconds();
    private static readonly long Previous = Unix("2026-12-31T15:00:00Z");
    private static readonly long After = Unix("2026-12-31T16:05:00Z");
    private const string Day = "2027-01-01";

    [Fact]
    public async Task Real_engine_host_confirms_one_daily_free_observation_and_never_resends_after_restart()
    {
        var clock = new FixedClock(Now);
        var world = new TestWorld();
        var configuration = new PearlDailyFreeHostConfiguration(new PearlDailyFreePolicy(true), Utc8, clock);
        var databasePath = Path.Combine(Path.GetTempPath(), $"mygarden-pearl-host-{Guid.NewGuid():N}.db");
        try
        {
            using (var host = Build(databasePath, world, configuration))
            {
                await host.StartAsync(TestContext.Current.CancellationToken);
                var actionId = await WaitAccepted(world, TestContext.Current.CancellationToken);
                var unitOfWork = host.Services.GetRequiredService<IUnitOfWork>();
                var status = await WaitStatus(unitOfWork, actionId, ActionStatus.Confirmed, TestContext.Current.CancellationToken);
                Assert.Equal(ActionStatus.Confirmed, status);
                Assert.Equal(1, world.DispatchCalls);
                Assert.Equal(After, world.State.RecvDailyDateUnixMs);
                await Task.Delay(300, TestContext.Current.CancellationToken);
                Assert.Equal(1, world.DispatchCalls);
                await host.StopAsync(TestContext.Current.CancellationToken);
            }

            using (var restarted = Build(databasePath, world, configuration))
            {
                await restarted.StartAsync(TestContext.Current.CancellationToken);
                await Task.Delay(600, TestContext.Current.CancellationToken);
                Assert.Equal(1, world.DispatchCalls);
                await restarted.StopAsync(TestContext.Current.CancellationToken);
            }
        }
        finally { Cleanup(databasePath); }
    }

    [Fact]
    public async Task Real_engine_host_dispatches_nothing_when_pearl_daily_free_policy_is_disabled()
    {
        var world = new TestWorld();
        var configuration = new PearlDailyFreeHostConfiguration(new PearlDailyFreePolicy(false), Utc8, new FixedClock(Now));
        var databasePath = Path.Combine(Path.GetTempPath(), $"mygarden-pearl-off-{Guid.NewGuid():N}.db");
        try
        {
            using var host = Build(databasePath, world, configuration);
            await host.StartAsync(TestContext.Current.CancellationToken);
            await Task.Delay(600, TestContext.Current.CancellationToken);
            Assert.Equal(0, world.DispatchCalls);
            await host.StopAsync(TestContext.Current.CancellationToken);
        }
        finally { Cleanup(databasePath); }
    }

    [Fact]
    public async Task Real_engine_host_keeps_accepted_unconfirmed_daily_free_durably_blocked_after_restart()
    {
        var world = new TestWorld { OmitConfirmation = true };
        var configuration = new PearlDailyFreeHostConfiguration(new PearlDailyFreePolicy(true), Utc8, new FixedClock(Now));
        var databasePath = Path.Combine(Path.GetTempPath(), $"mygarden-pearl-inflight-{Guid.NewGuid():N}.db");
        try
        {
            using (var host = Build(databasePath, world, configuration))
            {
                await host.StartAsync(TestContext.Current.CancellationToken);
                _ = await WaitAccepted(world, TestContext.Current.CancellationToken);
                await Task.Delay(400, TestContext.Current.CancellationToken);
                Assert.Equal(1, world.DispatchCalls);
                await host.StopAsync(TestContext.Current.CancellationToken);
            }
            using (var restarted = Build(databasePath, world, configuration))
            {
                await restarted.StartAsync(TestContext.Current.CancellationToken);
                await Task.Delay(600, TestContext.Current.CancellationToken);
                Assert.Equal(1, world.DispatchCalls);
                await restarted.StopAsync(TestContext.Current.CancellationToken);
            }
        }
        finally { Cleanup(databasePath); }
    }

    private static PearlDailyFreeHostConfiguration Make(FixedClock clock, PearlDailyFreePolicy policy) =>
        MyGardenWorldHostComposition.CreatePearlDailyFreeConfiguration(policy, Utc8, clock);

    private static IHost Build(string path, TestWorld world, PearlDailyFreeHostConfiguration configuration) =>
        MyGardenWorldHostComposition.BuildPearlDailyFreeHost(
            ["--database", path, "--instance-name", "mygarden-pearl-integration-test", "--health-interval", "00:00:00.100",
             "--poll-interval", "00:00:00.100", "--action-interval", "00:00:00.100", "--strategy-interval", "00:00:00.100",
             "--recovery-interval", "00:00:00.100"], configuration,
            services => { services.AddSingleton(world); services.AddSingleton<IObservationSource>(world); services.AddSingleton<IActionExecutor>(world); });

    private static async Task<ActionId> WaitAccepted(TestWorld world, CancellationToken token)
    {
        var deadline = DateTime.UtcNow + WaitTimeout;
        while (DateTime.UtcNow < deadline)
        {
            if (world.Accepted is { } id) return id;
            await Task.Delay(50, token);
        }
        throw new TimeoutException("Pearl daily-free action was not accepted before deadline.");
    }

    private static async Task<ActionStatus?> WaitStatus(IUnitOfWork unitOfWork, ActionId id, ActionStatus expected, CancellationToken token)
    {
        var deadline = DateTime.UtcNow + WaitTimeout;
        while (DateTime.UtcNow < deadline)
        {
            var action = await unitOfWork.ReadAsync(async (context, ct) => await context.Actions.GetAsync(id, ct), token);
            if (action?.Status == expected) return action.Status;
            await Task.Delay(50, token);
        }
        return null;
    }

    private static void Cleanup(string path)
    {
        foreach (var suffix in new[] { "", "-wal", "-shm" })
        {
            var candidate = path + suffix;
            try { if (File.Exists(candidate)) File.Delete(candidate); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private sealed class FixedClock(UtcInstant now) : IClock
    {
        public UtcInstant UtcNow { get; } = now;
        public Task DelayAsync(TimeSpan delay, CancellationToken token = default) => Task.Delay(delay, token);
    }

    private sealed class TestWorld : IObservationSource, IActionExecutor
    {
        private readonly object _gate = new();
        private PearlDailyFreeGameSnapshot _state = new(Previous);
        private long _position;
        private int _dispatchCalls;
        private ActionId? _accepted;
        public bool OmitConfirmation { get; init; }
        public int DispatchCalls => Volatile.Read(ref _dispatchCalls);
        public ActionId? Accepted { get { lock (_gate) return _accepted; } }
        public PearlDailyFreeGameSnapshot State { get { lock (_gate) return _state; } }

        public ValueTask<RawObservationEnvelope> FetchSnapshotAsync(CancellationToken token = default)
        {
            token.ThrowIfCancellationRequested();
            lock (_gate) return ValueTask.FromResult(Envelope(null, null));
        }
        public ValueTask<IReadOnlyList<RawObservationEnvelope>> PullChangesAsync(RemotePosition? known, CancellationToken token = default) =>
            ValueTask.FromResult<IReadOnlyList<RawObservationEnvelope>>([]);
        public ValueTask<DispatchReceipt> DispatchAsync(ActionDispatchRequest request, CancellationToken token = default)
        {
            token.ThrowIfCancellationRequested();
            ArgumentNullException.ThrowIfNull(request);
            Interlocked.Increment(ref _dispatchCalls);
            lock (_gate)
            {
                if (request.ActionType != PearlDailyFreeGameContracts.ClaimAction
                    || !PearlDailyFreeGameValues.TryReadArguments(request.Parameters)
                    || _state.RecvDailyDateUnixMs != Previous)
                    return ValueTask.FromResult(new DispatchReceipt(DispatchReceiptKind.NotExecuted, "InvalidPearlDailyFree", []));
                _state = new PearlDailyFreeGameSnapshot(After);
                _position++;
                _accepted = request.ActionId;
                if (OmitConfirmation)
                    return ValueTask.FromResult(new DispatchReceipt(DispatchReceiptKind.Accepted, "AcceptedWithoutCorrelatedObservation", []));
                return ValueTask.FromResult(new DispatchReceipt(DispatchReceiptKind.Accepted, "ServerAcceptedPearlDailyFree",
                    [Envelope(request.ActionId, "pearl-" + request.ActionId.Value.ToString("N"))]));
            }
        }
        private RawObservationEnvelope Envelope(ActionId? actionId, string? requestId)
        {
            var json = PearlDailyFreeGameStateMapper.ToSyncValue(_state).ToJsonString();
            return new RawObservationEnvelope(PearlDailyFreeGameContracts.Source, PearlDailyFreeGameContracts.ProtocolVersion,
                requestId, actionId, new RemotePosition("mygarden.sync", "P:" + _position.ToString(CultureInfo.InvariantCulture)),
                new RawPayload(PearlDailyFreeGameContracts.PayloadContentType, Encoding.UTF8.GetBytes(json)));
        }
    }
}
