using System.Globalization;
using System.Text;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Adapters;
using Synvanta.Automation.Contracts.Observation;

namespace Synvanta.Automation.FakeAdapter;

/// <summary>A completely fictional external world used only to test framework contracts.</summary>
public sealed class FakeExternalSystem : IObservationSource
{
    public const string SourceName = "fake-game";
    public const string ProtocolVersionValue = "fake.v1";
    public const string RemoteNamespaceValue = "fake-world";

    private readonly object _gate = new();
    private readonly Queue<RawObservationEnvelope> _pending = new();
    private FakeWorldState _state;
    private long _position;

    public FakeExternalSystem(FakeWorldState? initial = null, long initialPosition = 0)
    {
        _state = initial ?? new FakeWorldState(AccountBalance: 1000, ItemCount: 3, PlayerLevel: 1);
        if (_state.AccountBalance < 0 || _state.ItemCount < 0 || _state.PlayerLevel < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(initial), "Fake world fields must be non-negative.");
        }

        if (initialPosition < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(initialPosition), "Position must be non-negative.");
        }

        _position = initialPosition;
    }

    public FakeWorldState State
    {
        get
        {
            lock (_gate)
            {
                return _state;
            }
        }
    }

    public RemotePosition CurrentPosition
    {
        get
        {
            lock (_gate)
            {
                return PositionToken(_position);
            }
        }
    }

    public RawObservationEnvelope SetField(FakeWorldField field, long value)
    {
        if (value < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(value), "Fake world fields must be non-negative.");
        }

        lock (_gate)
        {
            var nextPosition = checked(_position + 1);
            _state = WithField(_state, field, value);
            _position = nextPosition;
            var payload = FakeWirePayloads.Updates(FakeWirePayloads.SetUpdate(field, value));
            return EnqueueLocked(payload, PositionToken(_position).Token, requestId: null);
        }
    }

    public RawObservationEnvelope AddToField(FakeWorldField field, long delta)
    {
        if (delta == long.MinValue)
        {
            throw new ArgumentOutOfRangeException(nameof(delta), "Delta is too large to negate.");
        }

        lock (_gate)
        {
            var currentValue = ReadField(_state, field);
            long nextValue;
            try
            {
                nextValue = checked(currentValue + delta);
            }
            catch (OverflowException)
            {
                throw new ArgumentOutOfRangeException(nameof(delta), "Delta overflows the fake world field.");
            }

            if (nextValue < 0)
            {
                throw new InvalidOperationException($"The fictional field '{field}' cannot become negative.");
            }

            var previousToken = PositionToken(_position).Token;
            var nextPosition = checked(_position + 1);
            var operation = delta < 0 ? FakeDeltaOperation.Subtract : FakeDeltaOperation.Add;
            var operand = delta < 0 ? -delta : delta;
            var payload = FakeWirePayloads.Updates(FakeWirePayloads.DeltaUpdate(field, operation, operand, previousToken));
            _state = WithField(_state, field, nextValue);
            _position = nextPosition;
            return EnqueueLocked(payload, PositionToken(_position).Token, requestId: null);
        }
    }

    /// <summary>Injects an arbitrary raw payload without mutating the fictional world (for fault scenarios).</summary>
    public RawObservationEnvelope InjectRawObservation(
        string payloadJson,
        string? remotePositionToken = null,
        string? requestId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(payloadJson);
        lock (_gate)
        {
            var token = remotePositionToken ?? PositionToken(_position).Token;
            return EnqueueLocked(payloadJson, token, requestId);
        }
    }

    public RawObservationEnvelope CreateSnapshotEnvelope()
    {
        lock (_gate)
        {
            var payload = FakeWirePayloads.Updates(FakeWirePayloads.SnapshotUpdate(_state));
            return BuildEnvelope(payload, PositionToken(_position).Token, requestId: null);
        }
    }

    public ValueTask<RawObservationEnvelope> FetchSnapshotAsync(CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromCanceled<RawObservationEnvelope>(cancellationToken);
        }

        return ValueTask.FromResult(CreateSnapshotEnvelope());
    }

    public ValueTask<IReadOnlyList<RawObservationEnvelope>> PullChangesAsync(
        RemotePosition? knownPosition,
        CancellationToken cancellationToken = default)
    {
        _ = knownPosition; // The fake source is a draining queue; State Core decides applicability from bases.
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromCanceled<IReadOnlyList<RawObservationEnvelope>>(cancellationToken);
        }

        lock (_gate)
        {
            var result = _pending.ToArray();
            _pending.Clear();
            return ValueTask.FromResult<IReadOnlyList<RawObservationEnvelope>>(result);
        }
    }

    private RawObservationEnvelope EnqueueLocked(string payloadJson, string positionToken, string? requestId)
    {
        var envelope = BuildEnvelope(payloadJson, positionToken, requestId);
        _pending.Enqueue(envelope);
        return envelope;
    }

    private static RawObservationEnvelope BuildEnvelope(string payloadJson, string positionToken, string? requestId)
    {
        return new RawObservationEnvelope(
            new SourceId(SourceName),
            ProtocolVersionValue,
            requestId,
            null,
            PositionTokenFrom(positionToken),
            new RawPayload("application/json", Encoding.UTF8.GetBytes(payloadJson)));
    }

    private static RemotePosition PositionToken(long position)
    {
        return new RemotePosition(RemoteNamespaceValue, string.Create(CultureInfo.InvariantCulture, $"P:{position}"));
    }

    private static RemotePosition PositionTokenFrom(string token) => new(RemoteNamespaceValue, token);

    private static long ReadField(FakeWorldState state, FakeWorldField field)
    {
        return field switch
        {
            FakeWorldField.AccountBalance => state.AccountBalance,
            FakeWorldField.ItemCount => state.ItemCount,
            FakeWorldField.PlayerLevel => state.PlayerLevel,
            _ => throw new ArgumentOutOfRangeException(nameof(field), field, "Unknown fake world field."),
        };
    }

    private static FakeWorldState WithField(FakeWorldState state, FakeWorldField field, long value)
    {
        return field switch
        {
            FakeWorldField.AccountBalance => state with { AccountBalance = value },
            FakeWorldField.ItemCount => state with { ItemCount = value },
            FakeWorldField.PlayerLevel => state with { PlayerLevel = value },
            _ => throw new ArgumentOutOfRangeException(nameof(field), field, "Unknown fake world field."),
        };
    }
}
