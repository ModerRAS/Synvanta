using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Adapters;
using Synvanta.Automation.Contracts.Decisions;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.Recovery;
using Synvanta.Automation.Contracts.Runtime;
using Synvanta.Automation.Contracts.Scheduling;
using Synvanta.Automation.Contracts.State;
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

namespace Synvanta.Automation.CrashTestHost;

/// <summary>Test-only executable with a durable file-backed fictional world. No production project references it or exposes fault hooks.</summary>
internal static class Program
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    public static async Task<int> Main(string[] args)
    {
        try
        {
            if (args.Length < 6)
            {
                Console.Error.WriteLine("usage: CrashTestHost <live|crash-after-apply|recover> --database <db> --world <json> --result <json> [--signal <json>]");
                return 64;
            }

            var mode = args[0];
            var options = Parse(args.AsSpan(1));
            var databasePath = Required(options, "--database");
            var worldPath = Required(options, "--world");
            var resultPath = Required(options, "--result");
            var signalPath = options.GetValueOrDefault("--signal");
            var adapter = new DurableFileAdapter(worldPath, mode == "crash-after-apply", signalPath);
            using var service = new CrashService(databasePath, adapter);
            switch (mode)
            {
                case "live":
                    await service.RunLiveAsync();
                    break;
                case "crash-after-apply":
                    if (string.IsNullOrWhiteSpace(signalPath))
                    {
                        throw new ArgumentException("--signal is required for crash-after-apply.");
                    }

                    await service.RunCrashAsync();
                    break;
                case "recover":
                    var summary = await service.RunRecoverAsync();
                    WriteJson(resultPath, summary);
                    Console.WriteLine($"recovery={summary.RecoveryReady} beforePoll={summary.StatusBeforePoll} afterPoll={summary.StatusAfterPoll} dispatchAfterRecovery={summary.DispatchesAfterRecovery}");
                    break;
                default:
                    throw new ArgumentException($"Unknown mode '{mode}'.");
            }

            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception.ToString());
            return 1;
        }
    }

    private static Dictionary<string, string> Parse(ReadOnlySpan<string> args)
    {
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var index = 0; index < args.Length; index++)
        {
            var key = args[index];
            if (!key.StartsWith("--", StringComparison.Ordinal) || index + 1 >= args.Length)
            {
                throw new ArgumentException($"Invalid option '{key}'.");
            }

            options[key] = args[++index];
        }

        return options;
    }

    private static string Required(Dictionary<string, string> options, string key)
        => options.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value)
            ? value
            : throw new ArgumentException($"Missing required option '{key}'.");

    private static void WriteJson<T>(string path, T value)
    {
        var full = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(full);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var temporary = full + ".tmp-" + Environment.ProcessId.ToString(CultureInfo.InvariantCulture);
        File.WriteAllText(temporary, JsonSerializer.Serialize(value, Json), new UTF8Encoding(false));
        File.Move(temporary, full, overwrite: true);
    }
}

internal sealed class HarnessClock : IClock
{
    public UtcInstant UtcNow => new(DateTimeOffset.UtcNow);

    public Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(delay, TimeSpan.Zero);
        return Task.Delay(delay, cancellationToken);
    }
}

internal sealed class HarnessGate : IRuntimeGate
{
    private volatile bool _ready;

    public bool IsReady => _ready;
    public bool IsRecovering => !_ready;
    public void MarkReady() => _ready = true;
    public void BeginRecovery() => _ready = false;
}

internal sealed record DurableEvent(
    string ActionId,
    string Operation,
    long Position,
    long AccountBalance,
    long ItemCount,
    long PlayerLevel);

internal sealed class DurableWorld
{
    public long AccountBalance { get; set; } = 1000;
    public long ItemCount { get; set; } = 3;
    public long PlayerLevel { get; set; } = 1;
    public long Position { get; set; }
    public DurableEvent? LastEvent { get; set; }
}

/// <summary>File-backed fictional authority used only by the crash acceptance child. It never calls the production FakeExternalSystem.</summary>
internal sealed class DurableFileAdapter : IExternalSystemAdapter
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly object _lock = new();
    private readonly string _statePath;
    private readonly bool _crashAfterApply;
    private readonly string? _signalPath;
    private DurableWorld _world;

    public DurableFileAdapter(string statePath, bool crashAfterApply, string? signalPath = null)
    {
        _statePath = Path.GetFullPath(statePath);
        _crashAfterApply = crashAfterApply;
        _signalPath = signalPath;
        if (File.Exists(_statePath))
        {
            _world = JsonSerializer.Deserialize<DurableWorld>(File.ReadAllText(_statePath), Json)
                ?? throw new InvalidOperationException("Durable world file is empty.");
        }
        else
        {
            _world = new DurableWorld();
            SaveLocked();
        }
    }

    public ValueTask<RawObservationEnvelope> FetchSnapshotAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_lock)
        {
            return ValueTask.FromResult(Envelope(
                FakeWirePayloads.Updates(FakeWirePayloads.SnapshotUpdate(StateOf(_world))),
                token: Position(_world.Position),
                requestId: Guid.NewGuid().ToString("N"),
                actionId: null));
        }
    }

    public ValueTask<IReadOnlyList<RawObservationEnvelope>> PullChangesAsync(
        RemotePosition? knownPosition,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_lock)
        {
            if (_world.LastEvent is not { } last || knownPosition?.Token == Position(_world.Position).Token)
            {
                return ValueTask.FromResult<IReadOnlyList<RawObservationEnvelope>>([]);
            }

            return ValueTask.FromResult<IReadOnlyList<RawObservationEnvelope>>([EventEnvelope(last)]);
        }
    }

    public async ValueTask<DispatchReceipt> DispatchAsync(
        ActionDispatchRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        bool block;
        DispatchReceipt receipt;
        lock (_lock)
        {
            var next = new DurableWorld
            {
                AccountBalance = _world.AccountBalance,
                ItemCount = _world.ItemCount,
                PlayerLevel = _world.PlayerLevel,
                Position = _world.Position + 1,
            };
            var operation = request.ActionType.Value;
            if (operation == FakeActionContracts.BuyItemAction)
            {
                var quantity = ReadParameter(request, "quantity");
                if (quantity <= 0 || next.AccountBalance < checked(quantity * 10) || next.ItemCount > long.MaxValue - quantity)
                {
                    return new DispatchReceipt(DispatchReceiptKind.NotExecuted, "durable.buy-not-executed", []);
                }

                next.AccountBalance -= checked(quantity * 10);
                next.ItemCount += quantity;
            }
            else if (operation == FakeActionContracts.GainExperienceAction)
            {
                var amount = ReadParameter(request, "amount");
                if (amount <= 0 || next.PlayerLevel > long.MaxValue - amount)
                {
                    return new DispatchReceipt(DispatchReceiptKind.NotExecuted, "durable.gain-not-executed", []);
                }

                next.PlayerLevel += amount;
            }
            else
            {
                return new DispatchReceipt(DispatchReceiptKind.NotExecuted, "durable.unknown-action", []);
            }

            next.LastEvent = new DurableEvent(
                request.ActionId.ToString(),
                operation,
                next.Position,
                next.AccountBalance,
                next.ItemCount,
                next.PlayerLevel);
            _world = next;
            SaveLocked();
            block = _crashAfterApply;
            if (block)
            {
                WriteSignalLocked();
            }
            receipt = new DispatchReceipt(DispatchReceiptKind.Accepted, "durable.applied", [EventEnvelope(next.LastEvent)]);
        }

        if (block)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(false);
        }

        return receipt;
    }

    private static long ReadParameter(ActionDispatchRequest request, string name)
    {
        foreach (var field in request.Parameters.Values.Fields)
        {
            if (field.Name == name && field.Value is IntegerValue integer)
            {
                return integer.Value;
            }
        }

        return 1;
    }

    private static FakeWorldState StateOf(DurableWorld world)
        => new(world.AccountBalance, world.ItemCount, world.PlayerLevel);

    private static RemotePosition Position(long position)
        => new(FakeWorldNames.RemoteNamespace, string.Create(CultureInfo.InvariantCulture, $"P:{position}"));

    private static RawObservationEnvelope EventEnvelope(DurableEvent applied)
    {
        var eventData = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["actionId"] = applied.ActionId,
            ["operation"] = applied.Operation,
            ["success"] = true,
        };
        var wire = FakeWirePayloads.Updates(
            FakeWirePayloads.EventUpdate("actionSucceeded", eventData),
            FakeWirePayloads.SetUpdate(FakeWorldField.AccountBalance, applied.AccountBalance),
            FakeWirePayloads.SetUpdate(FakeWorldField.ItemCount, applied.ItemCount),
            FakeWirePayloads.SetUpdate(FakeWorldField.PlayerLevel, applied.PlayerLevel));
        return Envelope(wire, Position(applied.Position), applied.ActionId, new ActionId(Guid.Parse(applied.ActionId)));
    }

    private static RawObservationEnvelope Envelope(string wirePayload, RemotePosition token, string requestId, ActionId? actionId)
        => new(
            new SourceId(FakeWorldNames.SourceId),
            "1.0",
            requestId,
            actionId,
            token,
            new RawPayload("application/json", Encoding.UTF8.GetBytes(wirePayload)));

    private void SaveLocked()
    {
        var directory = Path.GetDirectoryName(_statePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var temporary = _statePath + ".tmp-" + Environment.ProcessId.ToString(CultureInfo.InvariantCulture);
        using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(stream, _world, Json);
            stream.Flush(flushToDisk: true);
        }

        File.Move(temporary, _statePath, overwrite: true);
    }

    private void WriteSignalLocked()
    {
        if (string.IsNullOrWhiteSpace(_signalPath))
        {
            throw new InvalidOperationException("A signal path is required in crash-after-apply mode.");
        }

        var full = Path.GetFullPath(_signalPath);
        var directory = Path.GetDirectoryName(full);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        File.WriteAllText(full, "durable-applied-before-receipt", new UTF8Encoding(false));
    }
}

internal sealed record RecoverySummary(
    bool RecoveryReady,
    string? RunOutcome,
    string[] CompletedPhases,
    string StatusBeforePoll,
    string StatusAfterPoll,
    long DispatchesAfterRecovery,
    bool SlotFree,
    long AccountBalance,
    long ItemCount,
    long PlayerLevel,
    int PolledEvents);

internal sealed class CrashService : IDisposable
{
    private readonly SqliteDatabase _database;
    private readonly SqliteUnitOfWork _unitOfWork;
    private readonly DurableFileAdapter _adapter;
    private readonly HarnessClock _clock = new();
    private readonly HarnessGate _gate = new();
    private readonly StateProjector _projector;
    private readonly FakeActionCatalog _catalog;
    private readonly DecisionPipeline _decisions;
    private readonly ActionDispatcher _dispatcher;
    private readonly RecoveryManager _recovery;

    public CrashService(string databasePath, DurableFileAdapter adapter)
    {
        _adapter = adapter;
        _database = new SqliteDatabase(databasePath);
        _database.EnsureCreated();
        _unitOfWork = new SqliteUnitOfWork(_database);
        var verifier = new FakeGameVerifier();
        var coordinator = new VerificationCoordinator(_unitOfWork, verifier, _clock, _gate);
        _projector = new StateProjector(new FakeWorldSchema(), new PortfolioScoreProjector());
        var pipeline = new ObservationPipeline([new FakeWorldNormalizer()], _projector, _unitOfWork, _clock, [coordinator]);
        _catalog = new FakeActionCatalog(TimeSpan.FromSeconds(10));
        _decisions = new DecisionPipeline(_catalog, [new FakeBalanceAtLeastEvaluator()], _unitOfWork, _clock);
        _dispatcher = new ActionDispatcher(_unitOfWork, _adapter, pipeline, _clock);
        var scheduler = new SchedulerCore(
            _unitOfWork,
            _adapter,
            pipeline,
            new FakeGameStrategy(),
            _decisions,
            [new FakeWorldConditionEvaluator()],
            _clock,
            _gate);
        _recovery = new RecoveryManager(_unitOfWork, pipeline, _adapter, coordinator, scheduler, _clock);
    }

    public void Dispose() => _unitOfWork.Dispose();

    public async Task RunLiveAsync()
    {
        _gate.MarkReady();
        var initial = await _adapter.FetchSnapshotAsync();
        var ingested = await IngestThroughPipelineAsync(initial);
        var projection = ingested.Projection ?? throw new InvalidOperationException("Initial snapshot did not produce a projection.");
        var proposal = FakeActionProposalFactory.CreateBuyItemProposal(projection, quantity: 1);
        var decision = await _decisions.SubmitAsync(proposal, new FakeGameStrategy().Policy, 17);
        if (decision.ActionId is null)
        {
            throw new InvalidOperationException("Fictional buy proposal was rejected: " + string.Join("; ", decision.Reasons.Select(static reason => reason.Code)));
        }

        var dispatched = await _dispatcher.DispatchPendingAsync();
        var drained = await _dispatcher.DrainPendingInboundAsync();
        var action = await _unitOfWork.ReadAsync((context, token) => context.Actions.GetAsync(decision.ActionId.Value, token));
        Console.WriteLine($"live dispatched={dispatched} drained={drained} action={action?.Status}/{action?.FinalStatus}");
    }

    public async Task RunCrashAsync()
    {
        _gate.MarkReady();
        var initial = await _adapter.FetchSnapshotAsync();
        var ingested = await IngestThroughPipelineAsync(initial);
        var projection = ingested.Projection ?? throw new InvalidOperationException("Initial snapshot did not produce a projection.");
        var proposal = FakeActionProposalFactory.CreateBuyItemProposal(projection, quantity: 1);
        var decision = await _decisions.SubmitAsync(proposal, new FakeGameStrategy().Policy, 17);
        if (decision.ActionId is null)
        {
            throw new InvalidOperationException("Fictional buy proposal was rejected.");
        }

        Console.WriteLine($"armed action={decision.ActionId}");
        Console.Out.Flush();
        // This blocks inside the fictional adapter after its durable apply and before a receipt exists in SQLite.
        _ = await _dispatcher.DispatchPendingAsync();
        throw new InvalidOperationException("Crash mode unexpectedly returned from dispatch.");
    }

    public async Task<RecoverySummary> RunRecoverAsync()
    {
        _gate.BeginRecovery();
        var recovered = await _recovery.TryRecoverAsync();
        var run = await _recovery.GetLatestRunAsync();
        var nonTerminal = await _unitOfWork.ReadAsync(static (context, token) => context.Actions.ListNonTerminalAsync(token));
        if (nonTerminal.Count > 1)
        {
            throw new InvalidOperationException("More than one non-terminal action was persisted; the serial slot invariant is broken.");
        }

        // A repeated recovery after the action already confirmed has zero non-terminal actions.
        // Inspect the latest action rather than dropping out of the summary early.
        ActionId? actionId = nonTerminal.Count == 1 ? nonTerminal[0].Id : await ReadLatestActionIdAsync();
        _gate.MarkReady();
        if (actionId is null)
        {
            var emptyProjection = await _unitOfWork.ReadAsync(static (context, token) => context.States.GetCurrentAsync(token));
            var emptyFields = ReadWorldFields(emptyProjection);
            return new RecoverySummary(recovered, run?.Outcome, run?.Phases.Select(static phase => phase.Phase).ToArray() ?? [], "none", "none", 0, true, emptyFields.AccountBalance, emptyFields.ItemCount, emptyFields.PlayerLevel, 0);
        }

        var resolvedActionId = actionId.Value;
        var before = (await _unitOfWork.ReadAsync((context, token) => context.Actions.GetAsync(resolvedActionId, token)))?.Status.ToString() ?? "missing";
        var polled = await _adapter.PullChangesAsync(null);
        foreach (var envelope in polled)
        {
            _ = await IngestThroughPipelineAsync(envelope);
        }

        var after = await _unitOfWork.ReadAsync((context, token) => context.Actions.GetAsync(resolvedActionId, token));
        var dispatchesAfter = await _dispatcher.DispatchPendingAsync();
        var holder = await _unitOfWork.ReadAsync(static (context, token) => context.Actions.GetSlotHolderAsync(token));
        var projection = await _unitOfWork.ReadAsync(static (context, token) => context.States.GetCurrentAsync(token));
        var fields = ReadWorldFields(projection);
        return new RecoverySummary(
            recovered,
            run?.Outcome,
            run?.Phases.Select(static phase => phase.Phase).ToArray() ?? [],
            before,
            after?.Status.ToString() ?? "missing",
            dispatchesAfter,
            holder is null,
            fields.AccountBalance,
            fields.ItemCount,
            fields.PlayerLevel,
            polled.Count);
    }

    private async Task<ActionId?> ReadLatestActionIdAsync()
    {
        await using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = _database.DatabasePath,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false,
        }.ToString());
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT action_id FROM actions ORDER BY created_at DESC, action_id DESC LIMIT 1;";
        var value = await command.ExecuteScalarAsync();
        return value is string text && Guid.TryParse(text, out var id) ? new ActionId(id) : null;
    }

    private async Task<IngestResult> IngestThroughPipelineAsync(RawObservationEnvelope envelope)
    {
        var verifier = new FakeGameVerifier();
        var coordinator = new VerificationCoordinator(_unitOfWork, verifier, _clock, _gate);
        var pipeline = new ObservationPipeline([new FakeWorldNormalizer()], _projector, _unitOfWork, _clock, [coordinator]);
        return await pipeline.IngestAsync(envelope);
    }

    private static (long AccountBalance, long ItemCount, long PlayerLevel) ReadWorldFields(StateProjection? projection)
    {
        if (projection?.GameState is not { } state)
        {
            return (0, 0, 0);
        }

        long Read(string name)
        {
            foreach (var field in state.Root.Fields)
            {
                if (field.Name == name && field.Value is IntegerValue integer)
                {
                    return integer.Value;
                }
            }

            return -1;
        }

        return (Read(FakeWorldNames.AccountBalance), Read(FakeWorldNames.ItemCount), Read(FakeWorldNames.PlayerLevel));
    }
}
