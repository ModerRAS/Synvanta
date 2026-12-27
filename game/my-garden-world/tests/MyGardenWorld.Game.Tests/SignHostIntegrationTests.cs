using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using MyGardenWorld.Game.SignIn;
using MyGardenWorld.Host;
using MyGardenWorld.Rules.SignIn;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Decisions;
using Synvanta.Automation.Contracts.Verification;
using Synvanta.Automation.Contracts.Adapters;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.Persistence;
using Synvanta.Automation.Contracts.Runtime;
using Synvanta.Automation.Contracts.State;
using Synvanta.Automation.Host;
using ObservationRecord = Synvanta.Automation.Contracts.Observation.Observation;

namespace MyGardenWorld.Game.Tests;

public sealed class SignHostIntegrationTests
{
    private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(20);
    private static readonly SignClaimSettings Enabled = new(EnableDailySign: true, EnableGradeRewards: true);

    [Fact]
    public async Task Real_engine_host_confirms_one_daily_sign_and_never_dispatches_it_twice()
    {
        var now = new UtcInstant(new DateTimeOffset(2026, 12, 27, 10, 0, 0, TimeSpan.Zero));
        var clock = new FixedTestClock(now);
        var calendar = new FixedOffsetSignBusinessCalendar(TimeSpan.Zero);
        var world = new TestSignWorld(clock, calendar);
        var databasePath = Path.Combine(Path.GetTempPath(), $"mygarden-sign-{Guid.NewGuid():N}.db");
        try
        {
            var configuration = MyGardenWorldHostComposition.CreateSignConfiguration(SignTestStaticConfig.ValidNode(), Enabled, calendar, clock);
            using (var host = BuildSignHost(databasePath, world, configuration))
            {
                await host.StartAsync(TestContext.Current.CancellationToken);

                var actionId = await WaitForAsync(() => world.AcceptedActionId, TestContext.Current.CancellationToken);
                var unitOfWork = host.Services.GetRequiredService<IUnitOfWork>();
                var status = await WaitForActionStatusAsync(unitOfWork, actionId, ActionStatus.Confirmed, TestContext.Current.CancellationToken);
                Assert.Equal(ActionStatus.Confirmed, status);
                Assert.Equal(1, world.DispatchCalls);
                Assert.Equal(1, world.State.DoneCount);
                Assert.Equal(new SignLastSignTime.SignedAt(now.Value.ToUnixTimeMilliseconds()), world.State.LastSign);

                await Task.Delay(300, TestContext.Current.CancellationToken);
                Assert.Equal(1, world.DispatchCalls);
                Assert.Equal(ActionStatus.Confirmed, await ReadActionStatusAsync(unitOfWork, actionId, TestContext.Current.CancellationToken));

                await host.StopAsync(TestContext.Current.CancellationToken);
            }

            // Restart with the same database and already-signed external state: the engine must not send again.
            using (var restarted = BuildSignHost(databasePath, world, configuration))
            {
                await restarted.StartAsync(TestContext.Current.CancellationToken);
                await Task.Delay(500, TestContext.Current.CancellationToken);
                Assert.Equal(1, world.DispatchCalls);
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
    public async Task Host_with_missing_sign_configuration_does_not_dispatch_even_when_settings_are_enabled()
    {
        var now = new UtcInstant(new DateTimeOffset(2026, 12, 27, 10, 0, 0, TimeSpan.Zero));
        var clock = new FixedTestClock(now);
        var calendar = new FixedOffsetSignBusinessCalendar(TimeSpan.Zero);
        var world = new TestSignWorld(clock, calendar);
        var configuration = MyGardenWorldHostComposition.CreateSignConfiguration(
            System.Text.Json.Nodes.JsonNode.Parse("{}"), Enabled, calendar, clock);
        var databasePath = Path.Combine(Path.GetTempPath(), $"mygarden-sign-noconfig-{Guid.NewGuid():N}.db");
        try
        {
            Assert.False(configuration.Config.IsValid);
            using (var host = BuildSignHost(databasePath, world, configuration))
            {
                await host.StartAsync(TestContext.Current.CancellationToken);
                await Task.Delay(600, TestContext.Current.CancellationToken);
                Assert.Equal(0, world.DispatchCalls);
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

    private static IHost BuildSignHost(
        string databasePath,
        TestSignWorld world,
        SignHostConfiguration configuration) =>
        MyGardenWorldHostComposition.BuildSignHost(
            [
                "--database", databasePath,
                "--instance-name", "mygarden-sign-integration-test",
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

    private static async Task<T> WaitForAsync<T>(Func<T?> read, CancellationToken cancellationToken)
        where T : struct
    {
        var deadline = DateTime.UtcNow + WaitTimeout;
        while (DateTime.UtcNow < deadline)
        {
            if (read() is { } value)
            {
                return value;
            }

            await Task.Delay(50, cancellationToken);
        }

        throw new TimeoutException("The sign action was not dispatched before the test deadline.");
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
            // SQLite may keep pooled handles until process exit; a temp-file cleanup failure is not a test failure.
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

    /// <summary>
    /// Test-only external world for the sign schema. It is not a game transport: it mutates an in-memory
    /// sign ledger and returns a full whitelisted snapshot correlated to the dispatched ActionId.
    /// </summary>
    private sealed class TestSignWorld : IObservationSource, IActionExecutor
    {
        private readonly object _gate = new();
        private readonly FixedTestClock _clock;
        private readonly ISignBusinessCalendar _calendar;
        private int _dispatchCalls;
        private long _position;
        private ActionId? _acceptedActionId;
        private SignLedgerSnapshot _state = new(0, 0, new SignLastSignTime.SignedAt(0), new HashSet<int>());

        public TestSignWorld(FixedTestClock clock, ISignBusinessCalendar calendar)
        {
            _clock = clock;
            _calendar = calendar;
        }

        public int DispatchCalls => Volatile.Read(ref _dispatchCalls);

        public ActionId? AcceptedActionId
        {
            get
            {
                lock (_gate)
                {
                    return _acceptedActionId;
                }
            }
        }

        public SignLedgerSnapshot State
        {
            get
            {
                lock (_gate)
                {
                    return _state;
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
            if (cancellationToken.IsCancellationRequested)
            {
                return ValueTask.FromCanceled<IReadOnlyList<RawObservationEnvelope>>(cancellationToken);
            }

            return ValueTask.FromResult<IReadOnlyList<RawObservationEnvelope>>([]);
        }

        public ValueTask<DispatchReceipt> DispatchAsync(ActionDispatchRequest request, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(request);
            if (cancellationToken.IsCancellationRequested)
            {
                return ValueTask.FromCanceled<DispatchReceipt>(cancellationToken);
            }

            Interlocked.Increment(ref _dispatchCalls);
            lock (_gate)
            {
                if (!SignGameValues.TryReadCommand(request.ActionType, request.Parameters, out var command, out _)
                    || command is null)
                {
                    return ValueTask.FromResult(new DispatchReceipt(DispatchReceiptKind.NotExecuted, "InvalidSignCommand", []));
                }

                if (command.Kind == SignActionKind.DailySign)
                {
                    var today = _calendar.BusinessDayOf(_clock.UtcNow);
                    if (_state.LastSign is SignLastSignTime.SignedAt signedAt
                        && _calendar.BusinessDayOfUnixMilliseconds(signedAt.UnixMilliseconds) == today)
                    {
                        return ValueTask.FromResult(new DispatchReceipt(DispatchReceiptKind.NotExecuted, "AlreadySignedToday", []));
                    }

                    _state = _state with
                    {
                        DoneCount = _state.DoneCount + 1,
                        LastSign = new SignLastSignTime.SignedAt(_clock.UtcNow.Value.ToUnixTimeMilliseconds()),
                    };
                    _position++;
                    _acceptedActionId = request.ActionId;
                    var response = BuildEnvelopeLocked(request.ActionId, "sign-" + request.ActionId.Value.ToString("N"));
                    return ValueTask.FromResult(new DispatchReceipt(DispatchReceiptKind.Accepted, "ServerAcceptedSign", [response]));
                }

                return ValueTask.FromResult(new DispatchReceipt(DispatchReceiptKind.NotExecuted, "UnsupportedSignAction", []));
            }
        }

        private RawObservationEnvelope BuildEnvelopeLocked(ActionId? actionId, string? requestId)
        {
            var payload = new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["$usrTot"] = new Dictionary<string, object?>(StringComparer.Ordinal)
                {
                    ["sign"] = new Dictionary<string, object?>(StringComparer.Ordinal)
                    {
                        ["doneCount"] = _state.DoneCount,
                        ["patches"] = Array.Empty<object>(),
                        ["lTime"] = _state.LastSign is SignLastSignTime.SignedAt at ? at.UnixMilliseconds : null,
                        ["gradeRecord"] = _state.ClaimedGradeIndexes?.Order().ToArray(),
                    },
                },
            };
            var json = JsonSerializer.Serialize(payload);
            return new RawObservationEnvelope(
                SignGameContracts.Source,
                SignGameContracts.ProtocolVersion,
                requestId,
                actionId,
                new RemotePosition("mygarden.sync", "P:" + _position.ToString(CultureInfo.InvariantCulture)),
                new RawPayload(SignGameContracts.PayloadContentType, Encoding.UTF8.GetBytes(json)));
        }
    }
}
