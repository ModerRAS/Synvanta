using MyGardenWorld.Rules.Protocol;
using System.Text.Json.Nodes;

namespace MyGardenWorld.Host;

/// <summary>Host-side session over one <see cref="GameWebSocketConnection"/> and one
/// <see cref="GameWsRequestSession"/>. Owns connect/close, serializes requests, classifies
/// outcomes for the caller, and stops permanently once <see cref="StopAsync"/> runs: no new
/// request is sent after stop. A fresh session is required for every reconnect.
/// Connect, Stop and Request are serialized on one gate: Stop sets the stopped flag
/// before waiting for the gate, so a request waiting on the gate re-checks the flag
/// and returns Disconnected without sending, and a connect in flight is closed by
/// Stop instead of being assigned after it returns.</summary>
public sealed class GameSessionService : IAsyncDisposable
{
    private readonly TimeSpan _requestTimeout;
    private readonly TimeSpan _connectTimeout;
    private readonly TimeProvider _timeProvider;
    private readonly IRunnerLog _log;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly object _flagLock = new();
    private GameWebSocketConnection? _connection;
    private GameWsRequestSession? _session;
    private volatile bool _stopped;
    private Task? _stopTask;
    private long _generation;

    public GameSessionService(RunnerConfig config, IRunnerLog log, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(log);
        _requestTimeout = TimeSpan.FromMilliseconds(config.RequestTimeoutMs);
        _connectTimeout = TimeSpan.FromMilliseconds(config.ConnectTimeoutMs);
        _timeProvider = timeProvider ?? TimeProvider.System;
        _log = log;
    }

    public bool IsStopped => _stopped;
    public long Generation => _generation;
    public bool IsActive => _session?.IsActive ?? false;
    public GameWsConnectionMetrics Metrics => _session?.Metrics ?? new GameWsConnectionMetrics(0, 0, 0, 0, 0, 0, 0, 0, 0, 0);

    public async ValueTask<long> ConnectAsync(Uri endpoint, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        if (_stopped) throw new InvalidOperationException("Session is stopped; a new session instance is required.");
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_stopped) throw new InvalidOperationException("Session is stopped; a new session instance is required.");
            if (_connection is not null) throw new InvalidOperationException("Session already has a connection; close it before reconnecting.");
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(_connectTimeout);
            GameWebSocketConnection connection;
            try
            {
                connection = await GameWebSocketConnection.ConnectAsync(endpoint, cancellationToken: timeoutCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (OperationCanceledException)
            {
                _log.Write("error", "session-connect-timeout", RunnerLogFields.Of(("endpointScheme", endpoint.Scheme), ("connectTimeoutMs", _connectTimeout.TotalMilliseconds.ToString(System.Globalization.CultureInfo.InvariantCulture))));
                throw new TimeoutException($"WebSocket connect to {endpoint.Scheme}://{endpoint.Host} timed out after {_connectTimeout}.");
            }
            _connection = connection;
            _session = new GameWsRequestSession(connection, _requestTimeout, _timeProvider);
            _generation = _session.Start();
            _log.Write("info", "session-connected", RunnerLogFields.Of(("generation", _generation.ToString(System.Globalization.CultureInfo.InvariantCulture))));
            return _generation;
        }
        finally { _gate.Release(); }
    }

    public async ValueTask<GameWsRequestOutcome> RequestAsync(string iface, JsonNode? arg, string? token, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(iface);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_stopped || _session is null)
            {
                return new GameWsRequestOutcome(GameWsRequestStatus.Disconnected, string.Empty, null, "Session is stopped or not connected; no request was sent.");
            }
            var outcome = await _session.RequestAsync(iface, arg, token, cancellationToken).ConfigureAwait(false);
            _log.Write(outcome.IsCompleted ? "info" : "warn", "request", RunnerLogFields.Of(
                ("iface", iface), ("key", outcome.Key), ("status", outcome.Status.ToString())));
            return outcome;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new GameWsRequestOutcome(GameWsRequestStatus.CancelledBeforeSend, string.Empty, null, "Cancelled before send.");
        }
        finally { _gate.Release(); }
    }

    public async ValueTask StopAsync()
    {
        Task stopTask;
        lock (_flagLock)
        {
            if (_stopTask is not null) { stopTask = _stopTask; }
            else
            {
                _stopped = true;
                stopTask = DoStopAsync();
                _stopTask = stopTask;
            }
        }
        await stopTask.ConfigureAwait(false);
    }

    private async Task DoStopAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_session is not null) await _session.StopAsync().ConfigureAwait(false);
            if (_connection is not null)
            {
                try { await _connection.CloseAsync().ConfigureAwait(false); } catch { /* close errors are not retried */ }
                await _connection.DisposeAsync().ConfigureAwait(false);
                _connection = null;
            }
            _session = null;
            _log.Write("info", "session-stopped", RunnerLogFields.Of(("generation", _generation.ToString(System.Globalization.CultureInfo.InvariantCulture))));
        }
        finally { _gate.Release(); }
    }

    public async ValueTask DisposeAsync() => await StopAsync().ConfigureAwait(false);
}