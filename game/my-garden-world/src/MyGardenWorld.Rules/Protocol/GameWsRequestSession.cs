using System.Net.WebSockets;
using System.Text.Json.Nodes;

namespace MyGardenWorld.Rules.Protocol;

public enum GameWsRequestStatus
{
    Completed = 0,
    TimedOut = 1,
    Disconnected = 2,
    TransportError = 3,
    CancelledBeforeSend = 4,
}

/// <summary>Result of one prepared request. Only Completed carries an authoritative response payload.</summary>
public sealed record GameWsRequestOutcome(
    GameWsRequestStatus Status,
    string Key,
    GameWsResponsePayload? Response,
    string? Reason)
{
    public bool IsCompleted => Status == GameWsRequestStatus.Completed;
}

/// <summary>
/// Asynchronous request/response bridge over one already-connected <see cref="GameWebSocketConnection"/>.
/// It pumps inbound text on a background task, correlates responses by connection-local key, expires
/// timeouts, and resolves pending work as unknown TimedOut/Disconnected/TransportError outcomes without
/// ever retrying. The caller owns the underlying connection; disposal stops this session's pumps.
/// Inbound messages that arrive while a send is in flight are deferred until that send completes so an
/// unsolicited pre-send response can never complete a request.
/// </summary>
public sealed class GameWsRequestSession : IAsyncDisposable
{
    private readonly object _gate = new();
    private readonly GameWebSocketConnection _connection;
    private readonly GameWsConnectionCore _core;
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _requestTimeout;
    private readonly CancellationTokenSource _lifecycle = new();
    private readonly Dictionary<string, TaskCompletionSource<GameWsRequestOutcome>> _waiters = new(StringComparer.Ordinal);
    private readonly Queue<string> _deferredIncoming = new();

    private Task? _receiveLoop;
    private long _connectionId;
    private int _sendsInFlight;
    private bool _started;
    private bool _stopped;

    public GameWsRequestSession(
        GameWebSocketConnection connection,
        TimeSpan? requestTimeout = null,
        TimeProvider? timeProvider = null)
    {
        _connection = connection ?? throw new ArgumentNullException(nameof(connection));
        _timeProvider = timeProvider ?? TimeProvider.System;
        _requestTimeout = requestTimeout ?? GameWsConnectionCore.DefaultRequestTimeout;
        _core = new GameWsConnectionCore(_requestTimeout, _timeProvider);
    }

    public bool IsActive
    {
        get
        {
            lock (_gate)
            {
                return _started && !_stopped;
            }
        }
    }

    public GameWsConnectionMetrics Metrics
    {
        get
        {
            lock (_gate)
            {
                return _core.Metrics;
            }
        }
    }

    /// <summary>Opens the single connection epoch and starts the receive pump.</summary>
    public long Start()
    {
        long connectionId;
        lock (_gate)
        {
            if (_started)
            {
                throw new InvalidOperationException("This request session has already been started.");
            }

            _started = true;
            _stopped = false;
            connectionId = _core.OpenConnection().ConnectionId;
            _connectionId = connectionId;
        }

        _receiveLoop = Task.Run(ReceiveLoopAsync);
        return connectionId;
    }

    public async ValueTask<GameWsRequestOutcome> RequestAsync(
        string iface,
        JsonNode? arg,
        string? token,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(iface);
        if (cancellationToken.IsCancellationRequested)
        {
            return new GameWsRequestOutcome(
                GameWsRequestStatus.CancelledBeforeSend,
                string.Empty,
                null,
                "Cancelled before send; no request frame was prepared.");
        }

        GameWsOutboundRequest request;
        TaskCompletionSource<GameWsRequestOutcome> waiter;
        lock (_gate)
        {
            if (!_started)
            {
                throw new InvalidOperationException("Start the request session before sending a request.");
            }

            if (_stopped)
            {
                return new GameWsRequestOutcome(
                    GameWsRequestStatus.Disconnected,
                    string.Empty,
                    null,
                    "The request session is no longer active.");
            }

            request = _core.CreateRequest(iface, arg, token);
            waiter = new TaskCompletionSource<GameWsRequestOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);
            _waiters.Add(request.Key, waiter);
            _sendsInFlight++;
        }

        using var timerCts = CancellationTokenSource.CreateLinkedTokenSource(_lifecycle.Token);
        var timeoutTask = Task.Delay(_requestTimeout, _timeProvider, timerCts.Token);
        var sendSucceeded = false;
        try
        {
            await _connection.SendTextAsync(request.Frame, _lifecycle.Token).ConfigureAwait(false);
            sendSucceeded = true;
        }
        catch (Exception exception) when (exception is WebSocketException or InvalidDataException or IOException
            or ObjectDisposedException or InvalidOperationException or OperationCanceledException)
        {
            lock (_gate)
            {
                _sendsInFlight = Math.Max(0, _sendsInFlight - 1);
                FailAllPendingLocked(
                    GameWsRequestStatus.TransportError,
                    "Sending the request did not complete normally; the outcome is unknown.");
            }
        }

        if (sendSucceeded)
        {
            lock (_gate)
            {
                _sendsInFlight = Math.Max(0, _sendsInFlight - 1);
                if (!_stopped && _sendsInFlight == 0)
                {
                    DrainDeferredIncomingLocked();
                }
            }
        }

        var winner = await Task.WhenAny(waiter.Task, timeoutTask).ConfigureAwait(false);
        if (winner == timeoutTask && timeoutTask.IsCompletedSuccessfully)
        {
            lock (_gate)
            {
                ExpireTimedOutRequestsLocked();
            }
        }
        else
        {
            timerCts.Cancel();
        }

        return await waiter.Task.ConfigureAwait(false);
    }

    public async ValueTask StopAsync()
    {
        Task? receiveLoop;
        lock (_gate)
        {
            if (!_started)
            {
                return;
            }

            receiveLoop = _receiveLoop;
            FailAllPendingLocked(GameWsRequestStatus.Disconnected, "The request session was stopped; pending outcomes are unknown.");
        }

        if (receiveLoop is not null)
        {
            try
            {
                await receiveLoop.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
        }
    }

    public ValueTask DisposeAsync() => StopAsync();

    private async Task ReceiveLoopAsync()
    {
        try
        {
            while (!_lifecycle.IsCancellationRequested)
            {
                string? text;
                try
                {
                    text = await _connection.ReceiveTextAsync(_lifecycle.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (_lifecycle.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception exception) when (exception is WebSocketException or InvalidDataException
                    or IOException or ObjectDisposedException or InvalidOperationException)
                {
                    lock (_gate)
                    {
                        FailAllPendingLocked(GameWsRequestStatus.Disconnected, "The WebSocket failed while receiving; pending outcomes are unknown.");
                    }

                    return;
                }

                if (text is null)
                {
                    lock (_gate)
                    {
                        FailAllPendingLocked(GameWsRequestStatus.Disconnected, "The peer closed the WebSocket; pending outcomes are unknown.");
                    }

                    return;
                }

                lock (_gate)
                {
                    if (_stopped)
                    {
                        return;
                    }

                    if (_sendsInFlight > 0)
                    {
                        _deferredIncoming.Enqueue(text);
                    }
                    else
                    {
                        ProcessIncomingLocked(text);
                    }
                }
            }
        }
        catch (Exception)
        {
            lock (_gate)
            {
                FailAllPendingLocked(GameWsRequestStatus.Disconnected, "The receive pump stopped unexpectedly; pending outcomes are unknown.");
            }
        }
    }

    private void DrainDeferredIncomingLocked()
    {
        while (_deferredIncoming.Count > 0 && !_stopped)
        {
            ProcessIncomingLocked(_deferredIncoming.Dequeue());
        }
    }

    private void ProcessIncomingLocked(string text)
    {
        var result = _core.ReceiveText(_connectionId, text);
        foreach (var response in result.Responses)
        {
            if (_waiters.Remove(response.Request.Key, out var waiter))
            {
                waiter.TrySetResult(new GameWsRequestOutcome(
                    GameWsRequestStatus.Completed,
                    response.Request.Key,
                    response.Payload,
                    null));
            }
        }
    }

    private void ExpireTimedOutRequestsLocked()
    {
        foreach (var expired in _core.ExpireTimedOutRequests())
        {
            if (_waiters.Remove(expired.Key, out var waiter))
            {
                waiter.TrySetResult(new GameWsRequestOutcome(
                    GameWsRequestStatus.TimedOut,
                    expired.Key,
                    null,
                    "No matching response arrived before the request timeout."));
            }
        }
    }

    private void FailAllPendingLocked(GameWsRequestStatus status, string reason)
    {
        if (_stopped)
        {
            return;
        }

        _stopped = true;
        if (_core.ConnectionId is long connectionId)
        {
            _ = _core.Disconnect(connectionId);
        }

        foreach (var pair in _waiters)
        {
            pair.Value.TrySetResult(new GameWsRequestOutcome(status, pair.Key, null, reason));
        }

        _waiters.Clear();
        _deferredIncoming.Clear();
        try
        {
            _lifecycle.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }
}
