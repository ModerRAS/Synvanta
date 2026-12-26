using System.Globalization;
using System.Text;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Adapters;
using Synvanta.Automation.Contracts.Observation;

namespace Synvanta.Automation.FakeAdapter;

/// <summary>A completely fictional external world used only to test framework contracts.</summary>
public sealed class FakeExternalSystem : IExternalSystemAdapter
{
    public const string SourceName = "fake-game";
    public const string ProtocolVersionValue = "fake.v1";
    public const string RemoteNamespaceValue = "fake-world";
    public const string BuyItemActionName = "BuyItem";
    public const string GainExperienceActionName = "GainExperience";
    public const long BuyItemUnitPrice = 10;

    private readonly object _gate = new();
    private readonly Queue<RawObservationEnvelope> _pending = new();
    private FakeWorldState _state;
    private long _position;
    private FakeActionBehavior _nextActionBehavior = FakeActionBehavior.Succeed;
    private long _dispatchCount;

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

    public FakeActionBehavior NextActionBehavior
    {
        get
        {
            lock (_gate)
            {
                return _nextActionBehavior;
            }
        }
        set
        {
            if (!Enum.IsDefined(value))
            {
                throw new ArgumentOutOfRangeException(nameof(value));
            }

            lock (_gate)
            {
                _nextActionBehavior = value;
            }
        }
    }

    public long DispatchCount
    {
        get
        {
            lock (_gate)
            {
                return _dispatchCount;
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

    /// <summary>Simulates one fictional external action. Never called inside a database transaction by runtime code.</summary>
    public ValueTask<DispatchReceipt> DispatchAsync(
        ActionDispatchRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromCanceled<DispatchReceipt>(cancellationToken);
        }

        lock (_gate)
        {
            _dispatchCount++;
            var behavior = _nextActionBehavior;
            if (behavior == FakeActionBehavior.RejectWithoutEffect)
            {
                return ValueTask.FromResult(new DispatchReceipt(
                    DispatchReceiptKind.NotExecuted,
                    "fake.rejected-before-effect",
                    []));
            }

            if (behavior == FakeActionBehavior.ExecuteButReject)
            {
                var rejected = BuildActionEnvelopeLocked(request, success: false, reason: "fake.action-rejected");
                return ValueTask.FromResult(new DispatchReceipt(
                    DispatchReceiptKind.Accepted,
                    "fake.action-rejected",
                    [rejected]));
            }

            if (behavior == FakeActionBehavior.TimeoutWithoutApplying)
            {
                throw new TimeoutException("fake.network-timeout-before-apply");
            }

            if (!TryComputeNextStateLocked(request, behavior, out var nextState, out var changedFields, out var bonusItems, out var failureCode))
            {
                if (behavior is FakeActionBehavior.TimeoutAfterApply or FakeActionBehavior.LoseResponseAfterApply)
                {
                    throw new TimeoutException("fake.network-timeout-before-apply:" + failureCode);
                }

                var rejected = BuildRejectionEnvelopeLocked(request, failureCode);
                return ValueTask.FromResult(new DispatchReceipt(
                    DispatchReceiptKind.Accepted,
                    "fake.action-rejected",
                    [rejected]));
            }

            _state = nextState;
            _position = checked(_position + 1);
            if (behavior == FakeActionBehavior.SucceedWithoutCausalProof)
            {
                var stateOnly = BuildStateOnlyEnvelopeLocked(changedFields, actionId: null);
                _pending.Enqueue(stateOnly);
                return ValueTask.FromResult(new DispatchReceipt(
                    DispatchReceiptKind.Accepted,
                    "fake.state-observed-without-causal-proof",
                    []));
            }

            var successEnvelope = BuildActionEnvelopeLocked(request, success: true, reason: null, changedFields, bonusItems);
            if (behavior == FakeActionBehavior.EventOnlyThenState)
            {
                // The operation log reference arrives now; the matching state change is only available through polling later.
                var eventOnly = BuildActionEnvelopeLocked(request, success: true, reason: null, changedFields: null);
                _pending.Enqueue(BuildStateOnlyEnvelopeLocked(changedFields, actionId: null));
                return ValueTask.FromResult(new DispatchReceipt(
                    DispatchReceiptKind.Accepted,
                    "fake.event-only-then-state",
                    [eventOnly]));
            }

            switch (behavior)
            {
                case FakeActionBehavior.Succeed or FakeActionBehavior.SucceedWithBonus:
                    return ValueTask.FromResult(new DispatchReceipt(
                        DispatchReceiptKind.Accepted,
                        "fake.action-accepted",
                        [successEnvelope]));
                case FakeActionBehavior.LoseResponseAfterApply:
                    _pending.Enqueue(successEnvelope);
                    return ValueTask.FromResult(new DispatchReceipt(
                        DispatchReceiptKind.Ambiguous,
                        "fake.response-lost",
                        []));
                case FakeActionBehavior.TimeoutAfterApply:
                    _pending.Enqueue(successEnvelope);
                    throw new TimeoutException("fake.network-timeout-after-apply");
                default:
                    throw new InvalidOperationException($"Unsupported fake action behavior '{behavior}'.");
            }
        }
    }

    private bool TryComputeNextStateLocked(
        ActionDispatchRequest request,
        FakeActionBehavior behavior,
        out FakeWorldState nextState,
        out FakeWorldField[] changedFields,
        out long bonusItems,
        out string failureCode)
    {
        nextState = _state;
        changedFields = [];
        bonusItems = 0;
        failureCode = string.Empty;
        var actionName = request.ActionType.Value;
        if (actionName == BuyItemActionName)
        {
            if (!TryReadInteger(request.Parameters, "quantity", out var quantity) || quantity <= 0)
            {
                failureCode = "InvalidQuantity";
                return false;
            }

            long cost;
            try
            {
                cost = checked(quantity * BuyItemUnitPrice);
            }
            catch (OverflowException)
            {
                failureCode = "InsufficientBalance";
                return false;
            }

            if (_state.AccountBalance < cost)
            {
                failureCode = "InsufficientBalance";
                return false;
            }

            try
            {
                bonusItems = behavior == FakeActionBehavior.SucceedWithBonus ? checked(quantity * 2) : 0;
                nextState = _state with
                {
                    AccountBalance = _state.AccountBalance - cost,
                    ItemCount = checked(_state.ItemCount + quantity + bonusItems),
                };
            }
            catch (OverflowException)
            {
                bonusItems = 0;
                failureCode = "ItemCountOverflow";
                return false;
            }

            changedFields = [FakeWorldField.AccountBalance, FakeWorldField.ItemCount];
            return true;
        }

        if (actionName == GainExperienceActionName)
        {
            if (!TryReadInteger(request.Parameters, "amount", out var amount) || amount <= 0)
            {
                failureCode = "InvalidAmount";
                return false;
            }

            try
            {
                nextState = _state with { PlayerLevel = checked(_state.PlayerLevel + amount) };
            }
            catch (OverflowException)
            {
                failureCode = "PlayerLevelOverflow";
                return false;
            }

            changedFields = [FakeWorldField.PlayerLevel];
            return true;
        }

        failureCode = "UnknownAction";
        return false;
    }

    private RawObservationEnvelope BuildActionEnvelopeLocked(
        ActionDispatchRequest request,
        bool success,
        string? reason,
        FakeWorldField[]? changedFields = null,
        long bonusItems = 0)
    {
        var updates = new List<string>();
        var eventData = new Dictionary<string, object?>
        {
            ["actionId"] = request.ActionId.ToString(),
            ["operation"] = request.ActionType.Value,
            ["success"] = success,
        };
        if (reason is not null)
        {
            eventData["reasonCode"] = reason;
        }

        if (success && bonusItems > 0)
        {
            eventData["bonusItems"] = bonusItems;
            eventData["promotionId"] = "fake.promotion.bundle-v1";
        }

        updates.Add(FakeWirePayloads.EventUpdate(success ? "actionSucceeded" : "actionRejected", eventData));
        if (changedFields is not null)
        {
            foreach (var field in changedFields)
            {
                updates.Add(FakeWirePayloads.SetUpdate(field, ReadField(_state, field)));
            }
        }

        var payload = string.Join(",", updates);
        payload = "{\"updates\":[" + payload + "]}";
        return BuildEnvelope(payload, PositionToken(_position).Token, request.ActionId.ToString(), request.ActionId);
    }

    private RawObservationEnvelope BuildRejectionEnvelopeLocked(ActionDispatchRequest request, string reasonCode)
    {
        return BuildActionEnvelopeLocked(request, success: false, reason: reasonCode);
    }

    private RawObservationEnvelope BuildStateOnlyEnvelopeLocked(FakeWorldField[] changedFields, ActionId? actionId)
    {
        var updates = changedFields
            .Select(field => FakeWirePayloads.SetUpdate(field, ReadField(_state, field)))
            .ToArray();
        var payload = FakeWirePayloads.Updates(updates);
        return BuildEnvelope(payload, PositionToken(_position).Token, requestId: actionId?.ToString(), actionId: actionId);
    }

    private static bool TryReadInteger(DomainObject parameters, string fieldName, out long value)
    {
        value = 0;
        if (parameters?.Values?.Fields is null)
        {
            return false;
        }

        foreach (var field in parameters.Values.Fields)
        {
            if (field.Name == fieldName && field.Value is IntegerValue integer)
            {
                value = integer.Value;
                return true;
            }
        }

        return false;
    }

    private RawObservationEnvelope EnqueueLocked(string payloadJson, string positionToken, string? requestId)
    {
        var envelope = BuildEnvelope(payloadJson, positionToken, requestId);
        _pending.Enqueue(envelope);
        return envelope;
    }

    private static RawObservationEnvelope BuildEnvelope(
        string payloadJson,
        string positionToken,
        string? requestId,
        ActionId? actionId = null)
    {
        return new RawObservationEnvelope(
            new SourceId(SourceName),
            ProtocolVersionValue,
            requestId,
            actionId,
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