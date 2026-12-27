using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using MyGardenWorld.Game.BenefitBox;
using MyGardenWorld.Host;
using MyGardenWorld.Rules.BenefitBox;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Adapters;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.Persistence;
using Synvanta.Automation.Contracts.Runtime;

namespace MyGardenWorld.Game.Tests;

public sealed class BenefitBoxHostIntegrationTests
{
    private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(20);
    private static readonly long ResetMs = 1_700_000_000_000L;
    private static readonly UtcInstant Now = new(DateTimeOffset.FromUnixTimeMilliseconds(ResetMs + 150_000L));

    private static JsonObject RawConfig() => new()
    {
        ["c_benefitBox"] = new JsonArray(
            new JsonObject { ["id"] = -1, ["$boxMax"] = 4, ["$boxCd"] = 60, ["$rwdType"] = new JsonArray(1, 2) },
            new JsonObject { ["id"] = 1, ["type"] = 1 }),
    };

    [Fact]
    public async Task Real_engine_host_confirms_one_benefit_box_and_never_resends_after_restart()
    {
        var clock = new FixedClock(Now);
        var world = new TestWorld();
        var configuration = MyGardenWorldHostComposition.CreateBenefitBoxConfiguration(RawConfig(), new BenefitBoxClaimPolicy(true, 1), clock);
        var databasePath = Path.Combine(Path.GetTempPath(), $"mygarden-benefit-host-{Guid.NewGuid():N}.db");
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
                Assert.Equal(0, world.State.DrawCnt);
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
    public async Task Real_engine_host_dispatches_nothing_when_benefit_box_policy_is_disabled()
    {
        var world = new TestWorld();
        var configuration = MyGardenWorldHostComposition.CreateBenefitBoxConfiguration(RawConfig(), null, new FixedClock(Now));
        var databasePath = Path.Combine(Path.GetTempPath(), $"mygarden-benefit-off-{Guid.NewGuid():N}.db");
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
    public async Task Real_engine_host_keeps_accepted_unconfirmed_benefit_box_blocked_after_restart()
    {
        var world = new TestWorld { OmitConfirmation = true };
        var configuration = MyGardenWorldHostComposition.CreateBenefitBoxConfiguration(RawConfig(), new BenefitBoxClaimPolicy(true, 1), new FixedClock(Now));
        var databasePath = Path.Combine(Path.GetTempPath(), $"mygarden-benefit-inflight-{Guid.NewGuid():N}.db");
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

    private static IHost Build(string path, TestWorld world, BenefitBoxHostConfiguration configuration) =>
        MyGardenWorldHostComposition.BuildBenefitBoxHost(
            ["--database", path, "--instance-name", "mygarden-benefit-integration-test", "--health-interval", "00:00:00.100",
             "--poll-interval", "00:00:00.100", "--action-interval", "00:00:00.100", "--strategy-interval", "00:00:00.100",
             "--recovery-interval", "00:00:00.100"], configuration,
            services => { services.AddSingleton(world); services.AddSingleton<IObservationSource>(world); services.AddSingleton<IActionExecutor>(world); });
    private static async Task<ActionId> WaitAccepted(TestWorld world, CancellationToken token)
    {
        var deadline = DateTime.UtcNow + WaitTimeout;
        while (DateTime.UtcNow < deadline) { if (world.Accepted is { } id) return id; await Task.Delay(50, token); }
        throw new TimeoutException("Benefit box action was not accepted before deadline.");
    }
    private static async Task<ActionStatus?> WaitStatus(IUnitOfWork unitOfWork, ActionId id, ActionStatus expected, CancellationToken token)
    {
        var deadline = DateTime.UtcNow + WaitTimeout;
        while (DateTime.UtcNow < deadline)
        {
            var action = await unitOfWork.ReadAsync(async (c, t) => await c.Actions.GetAsync(id, t), token);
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
    { public UtcInstant UtcNow { get; } = now; public Task DelayAsync(TimeSpan d, CancellationToken t = default) => Task.Delay(d, t); }

    private sealed class TestWorld : IObservationSource, IActionExecutor
    {
        private readonly object _gate = new();
        private BenefitBoxLedgerSnapshot _state = new(1, ResetMs);
        private long _position;
        private int _dispatchCalls;
        private ActionId? _accepted;
        public bool OmitConfirmation { get; init; }
        public int DispatchCalls => Volatile.Read(ref _dispatchCalls);
        public ActionId? Accepted { get { lock (_gate) return _accepted; } }
        public BenefitBoxLedgerSnapshot State { get { lock (_gate) return _state; } }
        public ValueTask<RawObservationEnvelope> FetchSnapshotAsync(CancellationToken token = default)
        { token.ThrowIfCancellationRequested(); lock (_gate) return ValueTask.FromResult(Envelope(null, null)); }
        public ValueTask<IReadOnlyList<RawObservationEnvelope>> PullChangesAsync(RemotePosition? known, CancellationToken token = default) =>
            ValueTask.FromResult<IReadOnlyList<RawObservationEnvelope>>([]);
        public ValueTask<DispatchReceipt> DispatchAsync(ActionDispatchRequest request, CancellationToken token = default)
        {
            token.ThrowIfCancellationRequested(); ArgumentNullException.ThrowIfNull(request); Interlocked.Increment(ref _dispatchCalls);
            lock (_gate)
            {
                if (request.ActionType != BenefitBoxGameContracts.DrawAction || !BenefitBoxGameValues.TryReadArguments(request.Parameters)
                    || _state.DrawCnt <= 0)
                    return ValueTask.FromResult(new DispatchReceipt(DispatchReceiptKind.NotExecuted, "InvalidBenefitBoxDraw", []));
                _state = _state with { DrawCnt = _state.DrawCnt - 1 }; _position++; _accepted = request.ActionId;
                if (OmitConfirmation)
                    return ValueTask.FromResult(new DispatchReceipt(DispatchReceiptKind.Accepted, "AcceptedWithoutCorrelatedObservation", []));
                return ValueTask.FromResult(new DispatchReceipt(DispatchReceiptKind.Accepted, "ServerAcceptedBenefitBoxDraw",
                    [Envelope(request.ActionId, "benefit-" + request.ActionId.Value.ToString("N"))]));
            }
        }
        private RawObservationEnvelope Envelope(ActionId? actionId, string? requestId)
        {
            var json = BenefitBoxStatusReader.ToSyncValue(_state).ToJsonString();
            return new RawObservationEnvelope(BenefitBoxGameContracts.Source, BenefitBoxGameContracts.ProtocolVersion,
                requestId, actionId, new RemotePosition("mygarden.sync", "P:" + _position.ToString(CultureInfo.InvariantCulture)),
                new RawPayload(BenefitBoxGameContracts.PayloadContentType, Encoding.UTF8.GetBytes(json)));
        }
    }
}
