using Synvanta.Automation.Contracts.Actions;
using Synvanta.Automation.Contracts.Decisions;
using Synvanta.Automation.Contracts.Observation;
using Synvanta.Automation.Contracts.Verification;

namespace Synvanta.Automation.Contracts.Persistence;

public sealed record ActionSaveRequest(
    ActionRecord? Expected,
    ActionRecord Next,
    IReadOnlyList<ActionTransition> Transitions,
    VerificationRecord? Verification,
    DispatchReceiptRecord? DispatchReceipt,
    IReadOnlyList<InboundObservation> InboundObservations,
    bool AcquireSlot,
    bool ReleaseSlot);

public interface IActionRepository
{
    ValueTask<ActionRecord?> GetAsync(ActionId actionId, CancellationToken cancellationToken = default);

    ValueTask<ActionId?> GetSlotHolderAsync(CancellationToken cancellationToken = default);

    ValueTask<IReadOnlyList<ActionRecord>> ListAsync(CancellationToken cancellationToken = default);

    ValueTask<IReadOnlyList<ActionRecord>> ListNonTerminalAsync(CancellationToken cancellationToken = default);

    ValueTask<IReadOnlyList<ActionTransition>> ListTransitionsAsync(ActionId actionId, CancellationToken cancellationToken = default);

    ValueTask<IReadOnlyList<VerificationRecord>> ListVerificationsAsync(ActionId actionId, CancellationToken cancellationToken = default);

    ValueTask<DispatchReceiptRecord?> GetDispatchReceiptAsync(ActionId actionId, CancellationToken cancellationToken = default);

    ValueTask SaveAsync(ActionSaveRequest request, CancellationToken cancellationToken = default);

    /// <summary>Reconciliation-only slot repair used by Recovery R2; never called by normal action admission.</summary>
    ValueTask RepairSlotAsync(ActionId? holderActionId, CancellationToken cancellationToken = default);
}

public interface IDecisionRepository
{
    ValueTask AddAsync(DecisionRecord decision, CancellationToken cancellationToken = default);

    ValueTask<DecisionRecord?> GetAsync(DecisionId decisionId, CancellationToken cancellationToken = default);
}

public interface IInboundObservationStore
{
    ValueTask<InboundObservation?> GetAsync(InboundObservationId inboundId, CancellationToken cancellationToken = default);

    ValueTask<IReadOnlyList<InboundObservation>> ListPendingAsync(int limit = 100, CancellationToken cancellationToken = default);

    ValueTask<ObservationId?> GetConsumedObservationIdAsync(InboundObservationId inboundId, CancellationToken cancellationToken = default);

    ValueTask MarkConsumedAsync(
        InboundObservationId inboundId,
        ObservationId observationId,
        UtcInstant consumedAt,
        CancellationToken cancellationToken = default);
}