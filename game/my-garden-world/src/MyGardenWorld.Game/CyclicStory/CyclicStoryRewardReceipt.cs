using System.Diagnostics.CodeAnalysis;
using Synvanta.Automation.Contracts;
using Synvanta.Automation.Contracts.Observation;

namespace MyGardenWorld.Game.CyclicStory;

/// <summary>Strict authoritative reward-receipt event evidence for CyclicStory ledger evaluations.
/// A receipt is an observation-local <see cref="EventUpdate"/> only: it is not a real server
/// response, a transport, or a ledger write. Verifiers confirm or fail only when every
/// receipt field matches the evaluated action exactly and the receipt ledger is canonical.
/// </summary>
public static class CyclicStoryRewardReceipt
{
    public const string GrantedOutcome = "granted";
    public const string RejectedOutcome = "rejected";

    public static EventUpdate CreateEventUpdate(long batchId, string periodKey, long orderIdx, string outcome, string receiptId, string ledgerJson)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(periodKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(receiptId);
        ArgumentException.ThrowIfNullOrWhiteSpace(ledgerJson);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(batchId);
        ArgumentOutOfRangeException.ThrowIfNegative(orderIdx);
        ArgumentException.ThrowIfNullOrEmpty(outcome);
        if (outcome is not (GrantedOutcome or RejectedOutcome))
        {
            throw new ArgumentException("Receipt outcome must be granted or rejected.", nameof(outcome));
        }

        if (!MyGardenWorld.Rules.CyclicStory.CyclicStoryAttemptCodec.TryDeserialize(ledgerJson, out var parsed, out _)
            || MyGardenWorld.Rules.CyclicStory.CyclicStoryAttemptCodec.Serialize(parsed) != ledgerJson)
        {
            throw new ArgumentException("Receipt ledgerJson must be the canonical CyclicStory attempt ledger.", nameof(ledgerJson));
        }

        return new EventUpdate(
            CyclicStoryEvaluationContracts.ReceiptEventType,
            CyclicStoryEvaluationContracts.ReceiptContract,
            new DomainObject(
                CyclicStoryEvaluationContracts.ReceiptContract,
                new ObjectValue(
                    [
                        new DomainField("batchId", new IntegerValue(batchId)),
                        new DomainField("periodKey", new TextValue(periodKey)),
                        new DomainField("orderIdx", new IntegerValue(orderIdx)),
                        new DomainField("outcome", new TextValue(outcome)),
                        new DomainField("receiptId", new TextValue(receiptId)),
                        new DomainField("ledgerJson", new TextValue(ledgerJson)),
                    ])));
    }

    public static bool IsReceiptEvent(NormalizedUpdate update)
        => update is EventUpdate eventUpdate
            && eventUpdate.EventType == CyclicStoryEvaluationContracts.ReceiptEventType
            && eventUpdate.Contract.Equals(CyclicStoryEvaluationContracts.ReceiptContract);

    public static bool TryRead(
        EventUpdate update,
        long batchId,
        string periodKey,
        long orderIdx,
        [NotNullWhen(true)] out string? outcome,
        [NotNullWhen(true)] out string? receiptId,
        [NotNullWhen(true)] out string? ledgerJson)
    {
        outcome = null;
        receiptId = null;
        ledgerJson = null;

        if (!IsReceiptEvent(update)
            || !update.Payload.Contract.Equals(CyclicStoryEvaluationContracts.ReceiptContract)
            || update.Payload.Values.Fields.Count != 6)
        {
            return false;
        }

        if (update.Payload.Values.Fields.Select(field => field.Name).Distinct(StringComparer.Ordinal).Count() != 6)
        {
            return false;
        }

        var batch = Field(update, "batchId");
        var period = Field(update, "periodKey");
        var order = Field(update, "orderIdx");
        var outcomeField = Field(update, "outcome");
        var receipt = Field(update, "receiptId");
        var ledger = Field(update, "ledgerJson");
        if (batch is not IntegerValue batchValue || batchValue.Value != batchId
            || period is not TextValue periodValue || !string.Equals(periodValue.Value, periodKey, StringComparison.Ordinal)
            || order is not IntegerValue orderValue || orderValue.Value != orderIdx
            || outcomeField is not TextValue outcomeValue || outcomeValue.Value is not (GrantedOutcome or RejectedOutcome)
            || receipt is not TextValue receiptValue || string.IsNullOrWhiteSpace(receiptValue.Value)
            || ledger is not TextValue ledgerValue || string.IsNullOrWhiteSpace(ledgerValue.Value))
        {
            return false;
        }

        if (!MyGardenWorld.Rules.CyclicStory.CyclicStoryAttemptCodec.TryDeserialize(ledgerValue.Value, out var parsed, out _)
            || MyGardenWorld.Rules.CyclicStory.CyclicStoryAttemptCodec.Serialize(parsed) != ledgerValue.Value)
        {
            return false;
        }

        outcome = outcomeValue.Value;
        receiptId = receiptValue.Value;
        ledgerJson = ledgerValue.Value;
        return true;
    }

    private static DomainValue? Field(EventUpdate update, string name)
        => update.Payload.Values.Fields.FirstOrDefault(field => field.Name == name)?.Value;
}
