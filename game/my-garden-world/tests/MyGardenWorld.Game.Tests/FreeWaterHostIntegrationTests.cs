using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using MyGardenWorld.Game.FreeWater;
using MyGardenWorld.Host;
using MyGardenWorld.Rules.GardenWater;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Adapters;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.Persistence;
using Synvanta.Automation.Contracts.Runtime;

namespace MyGardenWorld.Game.Tests;

public sealed class FreeWaterHostIntegrationTests
{
    private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(20);
    private static readonly TimeZoneInfo Utc8 = TimeZoneInfo.CreateCustomTimeZone("free-water-host-utc8", TimeSpan.FromHours(8), "UTC+8", "UTC+8");
    private static readonly UtcInstant Now = new(DateTimeOffset.Parse("2026-12-31T03:30:00Z", CultureInfo.InvariantCulture));
    private static long Unix(string iso) => DateTimeOffset.Parse(iso, CultureInfo.InvariantCulture).ToUnixTimeMilliseconds();
    private static readonly long Previous = Unix("2026-12-30T03:30:00Z");
    private static readonly long Today = Unix("2026-12-31T03:30:00Z");
    private static readonly FreeWaterGameSnapshot Initial = new(10, Previous, []);
    private static readonly FreeWaterGameSnapshot Received = new(11, Today, [0]);

    [Fact]
    public async Task Real_engine_host_confirms_one_free_water_receipt_and_never_resends_after_restart()
    {
        var world = new TestWorld();
        var staticConfig = FreeWaterConfigReader.Create([JsonNode.Parse("""{"id":-1,"$freeWaterNum":[7,30],"$freeWaterTime":[[10,12]]}""")!.AsObject()]);
        var configuration = MyGardenWorldHostComposition.CreateFreeWaterConfiguration(staticConfig, enabled: true, Utc8, new FixedClock(new UtcInstant(Now.Value.AddHours(-1))));
        Assert.True(configuration.Policy.Enabled);
        Assert.Equal([new FreeWaterWindow(10, 12)], configuration.Policy.Windows);
        var databasePath = Path.Combine(Path.GetTempPath(), $"mygarden-freewater-host-{Guid.NewGuid():N}.db");
        try
        {
            using (var host = Build(databasePath, world, configuration))
            {
                await host.StartAsync(TestContext.Current.CancellationToken);
                var actionId = await WaitAccepted(world, TestContext.Current.CancellationToken);
                var unitOfWork = host.Services.GetRequiredService<IUnitOfWork>();
                Assert.Equal(ActionStatus.Confirmed, await WaitStatus(unitOfWork, actionId, ActionStatus.Confirmed, TestContext.Current.CancellationToken));
                Assert.Equal(1, world.DispatchCalls);
                Assert.Equal(Received, world.State);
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
    public async Task Real_engine_host_dispatches_nothing_when_free_water_policy_is_disabled()
    {
        var world = new TestWorld();
        var configuration = new FreeWaterHostConfiguration(new FreeWaterGamePolicy(false), Utc8, new FixedClock(Now));
        var databasePath = Path.Combine(Path.GetTempPath(), $"mygarden-freewater-off-{Guid.NewGuid():N}.db");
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
    public async Task Real_engine_host_keeps_accepted_unconfirmed_free_water_durably_blocked_after_restart()
    {
        var world = new TestWorld { OmitConfirmation = true };
        var configuration = new FreeWaterHostConfiguration(new FreeWaterGamePolicy(true, 16, [new Rules.GardenWater.FreeWaterWindow(11, 14)]), Utc8, new FixedClock(Now));
        var databasePath = Path.Combine(Path.GetTempPath(), $"mygarden-freewater-inflight-{Guid.NewGuid():N}.db");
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

    [Fact]
    public void Host_factory_uses_only_strict_config_windows_and_invalid_config_never_becomes_enabled()
    {
        var valid = FreeWaterConfigReader.Create([JsonNode.Parse("""{"id":-1,"$freeWaterNum":[7,30],"$freeWaterTime":[[10,12]]}""")!.AsObject()]);
        var configured = MyGardenWorldHostComposition.CreateFreeWaterConfiguration(valid, enabled: true, Utc8, new FixedClock(Now), threshold: 20);
        Assert.True(configured.Policy.Enabled); Assert.Equal([new FreeWaterWindow(10, 12)], configured.Policy.Windows);
        Assert.Equal(20, configured.Policy.Threshold); Assert.Same(valid, configured.StaticConfig);
        var invalid = FreeWaterStaticConfig.Invalid("free-water-config-windows-invalid");
        var refused = MyGardenWorldHostComposition.CreateFreeWaterConfiguration(invalid, enabled: true, Utc8, new FixedClock(Now));
        Assert.False(refused.Policy.Enabled); Assert.Empty(refused.Policy.Windows!); Assert.Same(invalid, refused.StaticConfig);
        var missing = MyGardenWorldHostComposition.CreateFreeWaterConfiguration((JsonNode?)null, enabled: true, Utc8, new FixedClock(Now));
        Assert.False(missing.Policy.Enabled); Assert.Empty(missing.Policy.Windows!); Assert.Equal("free-water-config-table-missing", missing.StaticConfig?.Error);
    }

    [Fact]
    public async Task Real_engine_host_dispatches_nothing_when_requested_enable_has_invalid_config()
    {
        var world = new TestWorld();
        var configuration = MyGardenWorldHostComposition.CreateFreeWaterConfiguration(FreeWaterStaticConfig.Invalid("free-water-config-windows-invalid"), enabled: true, Utc8, new FixedClock(Now));
        var databasePath = Path.Combine(Path.GetTempPath(), $"mygarden-freewater-badconfig-{Guid.NewGuid():N}.db");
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

    private static IHost Build(string path, TestWorld world, FreeWaterHostConfiguration configuration) =>
        MyGardenWorldHostComposition.BuildFreeWaterHost(
            ["--database", path, "--instance-name", "mygarden-freewater-integration-test", "--health-interval", "00:00:00.100",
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
        throw new TimeoutException("Free-water action was not accepted before deadline.");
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
        private FreeWaterGameSnapshot _state = Initial;
        private long _position;
        private int _dispatchCalls;
        private ActionId? _accepted;
        public bool OmitConfirmation { get; init; }
        public int DispatchCalls => Volatile.Read(ref _dispatchCalls);
        public ActionId? Accepted { get { lock (_gate) return _accepted; } }
        public FreeWaterGameSnapshot State { get { lock (_gate) return _state; } }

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
                if (request.ActionType != FreeWaterGameContracts.RecvAction
                    || !FreeWaterGameValues.TryReadArguments(request.Parameters, out var idx, out _) || idx != 0
                    || _state != Initial)
                    return ValueTask.FromResult(new DispatchReceipt(DispatchReceiptKind.NotExecuted, "InvalidFreeWater", []));
                _state = Received;
                _position++;
                _accepted = request.ActionId;
                if (OmitConfirmation)
                    return ValueTask.FromResult(new DispatchReceipt(DispatchReceiptKind.Accepted, "AcceptedWithoutCorrelatedObservation", []));
                return ValueTask.FromResult(new DispatchReceipt(DispatchReceiptKind.Accepted, "ServerAcceptedFreeWater",
                    [Envelope(request.ActionId, "freewater-" + request.ActionId.Value.ToString("N"))]));
            }
        }
        private RawObservationEnvelope Envelope(ActionId? actionId, string? requestId)
        {
            var ledger = FreeWaterGameStateMapper.ToSyncValue(_state).ToJsonString();
            var json = ledger[..^1] + ",\"$usrTot\":{\"data\":{\"bag\":{\"7\":" + _state.AuthoritativeWater.ToString(CultureInfo.InvariantCulture) + "}}}}";
            return new RawObservationEnvelope(FreeWaterGameContracts.Source, FreeWaterGameContracts.ProtocolVersion,
                requestId, actionId, new RemotePosition("mygarden.sync", "P:" + _position.ToString(CultureInfo.InvariantCulture)),
                new RawPayload(FreeWaterGameContracts.PayloadContentType, Encoding.UTF8.GetBytes(json)));
        }
    }
}
