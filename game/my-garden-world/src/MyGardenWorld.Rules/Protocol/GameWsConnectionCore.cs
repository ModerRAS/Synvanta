using System.Globalization;
using System.Text.Json.Nodes;

namespace MyGardenWorld.Rules.Protocol;

/// <summary>Prepared request frame and its connection-scoped correlation metadata. It does not prove send.</summary>
public sealed record GameWsOutboundRequest(
    long ConnectionId,
    string Key,
    string Iface,
    string Frame,
    DateTimeOffset SentAt);

/// <summary>A matching response payload correlated to its prepared request.</summary>
public sealed record GameWsCompletedResponse(GameWsOutboundRequest Request, GameWsResponsePayload Payload);

public sealed record GameWsConnectionOpened(long ConnectionId, IReadOnlyList<GameWsOutboundRequest> Abandoned);

public sealed record GameWsReceiveResult(
    IReadOnlyList<GameWsCompletedResponse> Responses,
    int MalformedChunks,
    int NonObjectChunks,
    int UnknownKeyResponses,
    int LateOrDuplicateResponses,
    int LateConnectionFrames);

public sealed record GameWsConnectionMetrics(
    int OutboundRequests,
    int MatchedResponses,
    int MalformedChunks,
    int NonObjectChunks,
    int UnknownKeyResponses,
    int LateOrDuplicateResponses,
    int LateConnectionFrames,
    int TimedOutRequests,
    int AbandonedRequests,
    int RejectedWhenClosed);

/// <summary>
/// Pure request/response correlation core for one game WebSocket. It tracks connection epochs, a
/// connection-local sequence, pending keys, timeouts and observable ignored-response classes.
/// It performs no network I/O and never retries; timeout/disconnect return requests as unknown to
/// the caller rather than resending them.
/// </summary>
public sealed class GameWsConnectionCore
{
    public static readonly TimeSpan DefaultRequestTimeout = TimeSpan.FromSeconds(20);
    public static readonly TimeSpan MinimumRequestTimeout = TimeSpan.FromMilliseconds(1000);

    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _requestTimeout;
    private readonly Dictionary<string, GameWsOutboundRequest> _pending = new(StringComparer.Ordinal);
    private readonly HashSet<string> _settledKeys = new(StringComparer.Ordinal);
    private long? _connectionId;
    private long _nextConnectionId;
    private long _nextSequence = 1;

    private int _outboundRequests;
    private int _matchedResponses;
    private int _malformedChunks;
    private int _nonObjectChunks;
    private int _unknownKeyResponses;
    private int _lateOrDuplicateResponses;
    private int _lateConnectionFrames;
    private int _timedOutRequests;
    private int _abandonedRequests;
    private int _rejectedWhenClosed;

    public GameWsConnectionCore(TimeSpan? requestTimeout = null, TimeProvider? timeProvider = null)
    {
        _requestTimeout = requestTimeout ?? DefaultRequestTimeout;
        if (_requestTimeout < MinimumRequestTimeout)
        {
            throw new ArgumentOutOfRangeException(nameof(requestTimeout), "Request timeout must be at least 1000 ms.");
        }

        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public bool IsConnected => _connectionId is not null;

    public long? ConnectionId => _connectionId;

    public TimeSpan RequestTimeout => _requestTimeout;

    public GameWsConnectionMetrics Metrics => new(
        _outboundRequests,
        _matchedResponses,
        _malformedChunks,
        _nonObjectChunks,
        _unknownKeyResponses,
        _lateOrDuplicateResponses,
        _lateConnectionFrames,
        _timedOutRequests,
        _abandonedRequests,
        _rejectedWhenClosed);

    /// <summary>Starts a fresh connection epoch, abandoning any pending requests from the previous one.</summary>
    public GameWsConnectionOpened OpenConnection()
    {
        IReadOnlyList<GameWsOutboundRequest> abandoned = _connectionId is not null
            ? DisconnectInternal()
            : Array.Empty<GameWsOutboundRequest>();
        _connectionId = ++_nextConnectionId;
        _nextSequence = 1;
        _pending.Clear();
        _settledKeys.Clear();
        return new GameWsConnectionOpened(_connectionId.Value, abandoned);
    }

    /// <summary>Builds and registers a request frame. The caller owns actually transmitting Frame.</summary>
    public GameWsOutboundRequest CreateRequest(string iface, JsonNode? arg, string? token)
    {
        ArgumentNullException.ThrowIfNull(iface);
        if (_connectionId is not { } connectionId)
        {
            _rejectedWhenClosed++;
            throw new InvalidOperationException("No open game connection is available for a request.");
        }

        var key = _nextSequence.ToString(CultureInfo.InvariantCulture);
        var frame = GameRequestSigner.CreateWebSocketRequest(key, iface, arg, token);
        _nextSequence++;
        var request = new GameWsOutboundRequest(connectionId, key, iface, frame, _timeProvider.GetUtcNow());
        _pending.Add(key, request);
        _outboundRequests++;
        return request;
    }

    /// <summary>Correlates response frames for the active connection; other epochs are counted and ignored.</summary>
    public GameWsReceiveResult ReceiveText(long connectionId, string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (_connectionId != connectionId)
        {
            _lateConnectionFrames++;
            return new GameWsReceiveResult(
                Array.Empty<GameWsCompletedResponse>(),
                0,
                0,
                0,
                0,
                1);
        }

        var batch = GameWebSocketProtocol.AnalyzeIncoming(text);
        _malformedChunks += batch.MalformedChunks;
        _nonObjectChunks += batch.NonObjectChunks;

        var completed = new List<GameWsCompletedResponse>();
        var unknown = 0;
        var lateOrDuplicate = 0;
        foreach (var payload in GameWebSocketProtocol.ExtractResponses(batch.Messages))
        {
            if (_pending.Remove(payload.Key, out var request))
            {
                _settledKeys.Add(payload.Key);
                _matchedResponses++;
                completed.Add(new GameWsCompletedResponse(request, payload));
            }
            else if (_settledKeys.Contains(payload.Key))
            {
                lateOrDuplicate++;
            }
            else
            {
                unknown++;
            }
        }

        _unknownKeyResponses += unknown;
        _lateOrDuplicateResponses += lateOrDuplicate;
        return new GameWsReceiveResult(
            completed,
            batch.MalformedChunks,
            batch.NonObjectChunks,
            unknown,
            lateOrDuplicate,
            0);
    }

    /// <summary>Returns requests whose response deadline elapsed and marks their keys settled.</summary>
    public IReadOnlyList<GameWsOutboundRequest> ExpireTimedOutRequests()
    {
        if (_connectionId is null)
        {
            return Array.Empty<GameWsOutboundRequest>();
        }

        var now = _timeProvider.GetUtcNow();
        var expired = _pending.Values
            .Where(request => now - request.SentAt >= _requestTimeout)
            .OrderBy(request => long.Parse(request.Key, CultureInfo.InvariantCulture))
            .ToList();
        foreach (var request in expired)
        {
            _pending.Remove(request.Key);
            _settledKeys.Add(request.Key);
            _timedOutRequests++;
        }

        return expired;
    }

    /// <summary>Closes the active epoch and returns unresolved requests as unknown outcomes.</summary>
    public IReadOnlyList<GameWsOutboundRequest> Disconnect(long connectionId)
    {
        return _connectionId == connectionId
            ? DisconnectInternal()
            : Array.Empty<GameWsOutboundRequest>();
    }

    private List<GameWsOutboundRequest> DisconnectInternal()
    {
        var abandoned = _pending.Values
            .OrderBy(request => long.Parse(request.Key, CultureInfo.InvariantCulture))
            .ToList();
        _pending.Clear();
        _settledKeys.Clear();
        _connectionId = null;
        _abandonedRequests += abandoned.Count;
        return abandoned;
    }
}
