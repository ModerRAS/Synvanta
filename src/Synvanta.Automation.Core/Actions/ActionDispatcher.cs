using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Audit;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.Persistence;
using Synvanta.Automation.Core.Actions;

using Synvanta.Automation.Contracts.Runtime;

namespace Synvanta.Automation.Core.Actions;

public interface IActionDispatcher
{
    ValueTask<int> DispatchPendingAsync(CancellationToken cancellationToken = default);

    ValueTask<int> DrainPendingInboundAsync(int limit = 100, CancellationToken cancellationToken = default);
}

/// <summary>Calls IActionExecutor outside any transaction, exactly once per admitted Dispatched action, then records the receipt atomically with inbound observations.</summary>
public sealed class ActionDispatcher : IActionDispatcher
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly IActionExecutor _executor;
    private readonly IObservationPipeline _pipeline;
    private readonly IClock _clock;
    private readonly Lock _attemptGate = new();
    private readonly HashSet<ActionId> _attempted = [];

    public ActionDispatcher(
        IUnitOfWork unitOfWork,
        IActionExecutor executor,
        IObservationPipeline pipeline,
        IClock clock)
    {
        _unitOfWork = unitOfWork ?? throw new ArgumentNullException(nameof(unitOfWork));
        _executor = executor ?? throw new ArgumentNullException(nameof(executor));
        _pipeline = pipeline ?? throw new ArgumentNullException(nameof(pipeline));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    public async ValueTask<int> DispatchPendingAsync(CancellationToken cancellationToken = default)
    {
        var pending = await _unitOfWork.ReadAsync<(ActionId Id, ActionType ActionType, DomainObject Parameters, string RequestSha256)?>(async (context, token) =>
        {
            var holderId = await context.Actions.GetSlotHolderAsync(token);
            if (holderId is null)
            {
                return null;
            }

            var action = await context.Actions.GetAsync(holderId.Value, token);
            if (action is null || action.Status != ActionStatus.Dispatched || action.DispatchAttemptCount != 1 || action.DispatchIntent is null)
            {
                return null;
            }

            return (action.Id, action.ActionType, action.Parameters, action.DispatchIntent.RequestSha256);
        }, cancellationToken);

        if (pending is null)
        {
            return 0;
        }

        var dispatch = pending.Value;
        lock (_attemptGate)
        {
            // Never call the executor twice for the same action in this process, even if persisting its receipt failed.
            // A Dispatched action without a receipt is left for Phase 4 reconciliation and is never re-sent here.
            if (!_attempted.Add(dispatch.Id))
            {
                return 0;
            }
        }

        var request = new ActionDispatchRequest(dispatch.Id, dispatch.ActionType, dispatch.Parameters, dispatch.RequestSha256);
        DispatchReceipt rawReceipt;
        try
        {
            rawReceipt = await _executor.DispatchAsync(request, cancellationToken)
                ?? new DispatchReceipt(DispatchReceiptKind.Ambiguous, "DispatchReturnedNull", []);
        }
        catch (OperationCanceledException)
        {
            rawReceipt = new DispatchReceipt(DispatchReceiptKind.Ambiguous, ActionReasonCodes.DispatchCanceled, []);
        }
        catch (TimeoutException)
        {
            rawReceipt = new DispatchReceipt(DispatchReceiptKind.Ambiguous, "DispatchTimeout", []);
        }
        catch (Exception exception)
        {
            rawReceipt = new DispatchReceipt(DispatchReceiptKind.Ambiguous, "DispatchException:" + exception.GetType().Name, []);
        }

        var kind = Enum.IsDefined(rawReceipt.Kind) ? rawReceipt.Kind : DispatchReceiptKind.Ambiguous;
        var receipt = new DispatchReceipt(
            kind,
            string.IsNullOrWhiteSpace(rawReceipt.ReasonCode) ? kind.ToString() : rawReceipt.ReasonCode,
            rawReceipt.ResponseObservations ?? []);
        var now = _clock.UtcNow;
        var inboundIds = await _unitOfWork.ExecuteAsync(async (context, token) =>
        {
            var current = await context.Actions.GetAsync(dispatch.Id, token)
                ?? throw new InvalidOperationException($"Dispatched action '{dispatch.Id}' disappeared before receipt handling.");
            if (current.Status != ActionStatus.Dispatched)
            {
                return Array.Empty<InboundObservationId>();
            }

            var holder = await context.Actions.GetSlotHolderAsync(token);
            if (holder != current.Id)
            {
                throw new InvalidOperationException($"Action '{current.Id}' is Dispatched without holding the action slot.");
            }

            var (target, transitionReason) = kind switch
            {
                DispatchReceiptKind.Accepted => (ActionStatus.AwaitingObservation, receipt.ReasonCode),
                DispatchReceiptKind.NotExecuted => (ActionStatus.Failed, receipt.ReasonCode),
                _ => (ActionStatus.Indeterminate, receipt.ReasonCode),
            };
            var receiptId = DispatchReceiptId.New();
            var receiptRecord = new DispatchReceiptRecord(receiptId, current.Id, kind, receipt.ReasonCode, now);
            var inbound = receipt.ResponseObservations
                .Select(observation => new InboundObservation(InboundObservationId.New(), observation, now))
                .ToArray();
            var evidence = ActionAudit.Payload(
                "action.dispatch-receipt",
                ("receiptId", ActionAudit.S(receiptId.ToString())),
                ("kind", ActionAudit.S(kind.ToString())),
                ("reasonCode", ActionAudit.S(receipt.ReasonCode)),
                ("responseObservationCount", ActionAudit.I(inbound.Length)));
            var transition = ActionStateMachine.Apply(
                current,
                target,
                now,
                transitionReason,
                evidence: evidence);
            var saveRequest = new ActionSaveRequest(
                current,
                transition.Next,
                [transition.Transition],
                null,
                receiptRecord,
                inbound,
                false,
                ReleaseSlot: kind == DispatchReceiptKind.NotExecuted);
            await context.Actions.SaveAsync(saveRequest, token);
            await ActionAudit.AppendTransitionAsync(context, transition.Transition, current.DecisionId, token);
            var receiptPayload = ActionAudit.Payload(
                "audit.dispatch-receipt.recorded",
                ("receiptId", ActionAudit.S(receiptId.ToString())),
                ("kind", ActionAudit.S(kind.ToString())),
                ("reasonCode", ActionAudit.S(receipt.ReasonCode)),
                ("responseObservationCount", ActionAudit.I(inbound.Length)));
            await ActionAudit.AppendAsync(
                context,
                AuditEventTypes.DispatchReceiptRecorded,
                "action-dispatcher",
                now,
                current.Id,
                current.DecisionId,
                null,
                receiptPayload,
                token);
            return inbound.Select(static item => item.Id).ToArray();
        }, CancellationToken.None);

        foreach (var inboundId in inboundIds)
        {
            await _pipeline.IngestInboundAsync(inboundId, cancellationToken);
        }

        return 1;
    }

    public async ValueTask<int> DrainPendingInboundAsync(int limit = 100, CancellationToken cancellationToken = default)
    {
        if (limit <= 0)
        {
            return 0;
        }

        var pendingIds = await _unitOfWork.ReadAsync(async (context, token) =>
            (await context.Inbound.ListPendingAsync(limit, token)).Select(static inbound => inbound.Id).ToArray(), cancellationToken);
        var drained = 0;
        foreach (var inboundId in pendingIds)
        {
            await _pipeline.IngestInboundAsync(inboundId, cancellationToken);
            drained++;
        }

        return drained;
    }
}