using System.Collections.Immutable;

namespace MyGardenWorld.Rules.CustomerOrders;

public enum CustomerOrderSubmitAttemptPhase
{
    Reserved = 0,
    Pending = 1,
    Confirmed = 2,
    LockedUnknown = 3,
    Rejected = 4
}

public enum CustomerOrderSubmitRejectionCategory
{
    StockInsufficient = 0,
    OrderNotReady = 1,
    DoubleGoldGate = 2,
    ExperienceGuard = 3
}

public sealed record CustomerOrderSubmitAttemptEntry(
    long AttemptId,
    string DayKey,
    long NpcId,
    string OrderFingerprint,
    long SentUnixMs,
    CustomerOrderSubmitAttemptPhase Phase,
    int Rejection);

public sealed record CustomerOrderSubmitAttemptLedger(ImmutableArray<CustomerOrderSubmitAttemptEntry> Entries)
{
    public static CustomerOrderSubmitAttemptLedger Empty => new(ImmutableArray<CustomerOrderSubmitAttemptEntry>.Empty);
}

public readonly record struct CustomerOrderSubmitAttemptTransition(
    bool Accepted,
    CustomerOrderSubmitAttemptLedger? State,
    string Reason)
{
    public static CustomerOrderSubmitAttemptTransition AcceptedState(CustomerOrderSubmitAttemptLedger state) => new(true, state, "");
    public static CustomerOrderSubmitAttemptTransition Rejected(string reason) => new(false, null, reason);
}

public static class CustomerOrderSubmitAttemptRules
{
    private const int MaxRetainedEntries = 500;

    public static bool IsValid(CustomerOrderSubmitAttemptLedger? state)
    {
        if (state is null || state.Entries.IsDefault) return false;
        if (state.Entries.Length > MaxRetainedEntries) return false;
        var seen = new HashSet<long>();
        var seenKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in state.Entries)
        {
            if (entry.AttemptId <= 0 || !seen.Add(entry.AttemptId)) return false;
            if (string.IsNullOrWhiteSpace(entry.DayKey) || entry.NpcId <= 0 || string.IsNullOrWhiteSpace(entry.OrderFingerprint) || entry.SentUnixMs < 0) return false;
            if (!seenKeys.Add(entry.DayKey + "\u0001" + entry.NpcId + "\u0001" + entry.OrderFingerprint)) return false;
            if (entry.Phase is not (CustomerOrderSubmitAttemptPhase.Reserved or CustomerOrderSubmitAttemptPhase.Pending or CustomerOrderSubmitAttemptPhase.Confirmed or CustomerOrderSubmitAttemptPhase.LockedUnknown or CustomerOrderSubmitAttemptPhase.Rejected)) return false;
            if (entry.Phase == CustomerOrderSubmitAttemptPhase.Rejected)
            {
                if (entry.Rejection is not (0 or 1 or 2 or 3)) return false;
            }
            else if (entry.Rejection != -1) return false;
        }
        return true;
    }

    public static CustomerOrderSubmitAttemptTransition Reserve(CustomerOrderSubmitAttemptLedger? state, long attemptId, string dayKey, long npcId, string orderFingerprint, long sentUnixMs)
    {
        if (state is null || !IsValid(state)) return CustomerOrderSubmitAttemptTransition.Rejected("customer-order-submit-attempt-state-invalid");
        if (attemptId <= 0) return CustomerOrderSubmitAttemptTransition.Rejected("customer-order-submit-attempt-attempt-id-invalid");
        if (string.IsNullOrWhiteSpace(dayKey)) return CustomerOrderSubmitAttemptTransition.Rejected("customer-order-submit-attempt-day-key-invalid");
        if (npcId <= 0) return CustomerOrderSubmitAttemptTransition.Rejected("customer-order-submit-attempt-npc-id-invalid");
        if (string.IsNullOrWhiteSpace(orderFingerprint)) return CustomerOrderSubmitAttemptTransition.Rejected("customer-order-submit-attempt-fingerprint-invalid");
        if (sentUnixMs < 0) return CustomerOrderSubmitAttemptTransition.Rejected("customer-order-submit-attempt-sent-time-invalid");
        if (state.Entries.Any(e => e.AttemptId == attemptId)) return CustomerOrderSubmitAttemptTransition.Rejected("customer-order-submit-attempt-attempt-id-already-exists");
        if (state.Entries.Length > 0 && attemptId <= state.Entries[^1].AttemptId) return CustomerOrderSubmitAttemptTransition.Rejected("customer-order-submit-attempt-id-not-increasing");
        if (state.Entries.Any(e => e.DayKey == dayKey && e.NpcId == npcId && e.OrderFingerprint == orderFingerprint))
            return CustomerOrderSubmitAttemptTransition.Rejected("customer-order-submit-attempt-npc-day-already-attempted");
        if (state.Entries.Length >= MaxRetainedEntries)
            return CustomerOrderSubmitAttemptTransition.Rejected("customer-order-submit-attempt-ledger-full");
        var entries = state.Entries.Add(new CustomerOrderSubmitAttemptEntry(attemptId, dayKey, npcId, orderFingerprint, sentUnixMs, CustomerOrderSubmitAttemptPhase.Reserved, -1));
        var next = new CustomerOrderSubmitAttemptLedger(entries);
        if (!IsValid(next)) return CustomerOrderSubmitAttemptTransition.Rejected("customer-order-submit-attempt-state-invalid");
        return CustomerOrderSubmitAttemptTransition.AcceptedState(next);
    }

    private static CustomerOrderSubmitAttemptTransition Transition(CustomerOrderSubmitAttemptLedger? state, long attemptId, CustomerOrderSubmitAttemptPhase from, CustomerOrderSubmitAttemptPhase to, int rejection, string notPhaseReason)
    {
        if (state is null || !IsValid(state)) return CustomerOrderSubmitAttemptTransition.Rejected("customer-order-submit-attempt-state-invalid");
        var index = Find(state, attemptId);
        if (index < 0) return CustomerOrderSubmitAttemptTransition.Rejected("customer-order-submit-attempt-attempt-not-found");
        if (state.Entries[index].Phase != from) return CustomerOrderSubmitAttemptTransition.Rejected(notPhaseReason);
        var entries = state.Entries.SetItem(index, state.Entries[index] with { Phase = to, Rejection = rejection });
        return CustomerOrderSubmitAttemptTransition.AcceptedState(new CustomerOrderSubmitAttemptLedger(entries));
    }

    public static CustomerOrderSubmitAttemptTransition MarkPending(CustomerOrderSubmitAttemptLedger? state, long attemptId) =>
        Transition(state, attemptId, CustomerOrderSubmitAttemptPhase.Reserved, CustomerOrderSubmitAttemptPhase.Pending, -1, "customer-order-submit-attempt-not-reserved");

    public static CustomerOrderSubmitAttemptTransition MarkConfirmed(CustomerOrderSubmitAttemptLedger? state, long attemptId) =>
        Transition(state, attemptId, CustomerOrderSubmitAttemptPhase.Pending, CustomerOrderSubmitAttemptPhase.Confirmed, -1, "customer-order-submit-attempt-not-pending");

    public static CustomerOrderSubmitAttemptTransition MarkLockedUnknown(CustomerOrderSubmitAttemptLedger? state, long attemptId) =>
        Transition(state, attemptId, CustomerOrderSubmitAttemptPhase.Pending, CustomerOrderSubmitAttemptPhase.LockedUnknown, -1, "customer-order-submit-attempt-not-pending");

    public static CustomerOrderSubmitAttemptTransition MarkRejected(CustomerOrderSubmitAttemptLedger? state, long attemptId, CustomerOrderSubmitRejectionCategory category)
    {
        if (category is not (CustomerOrderSubmitRejectionCategory.StockInsufficient or CustomerOrderSubmitRejectionCategory.OrderNotReady or CustomerOrderSubmitRejectionCategory.DoubleGoldGate or CustomerOrderSubmitRejectionCategory.ExperienceGuard))
            return CustomerOrderSubmitAttemptTransition.Rejected("customer-order-submit-attempt-rejection-invalid");
        return Transition(state, attemptId, CustomerOrderSubmitAttemptPhase.Pending, CustomerOrderSubmitAttemptPhase.Rejected, (int)category, "customer-order-submit-attempt-not-pending");
    }

    public static ImmutableArray<long> AttemptedNpcIdsForDay(CustomerOrderSubmitAttemptLedger state, string dayKey)
    {
        var ids = new SortedSet<long>();
        foreach (var entry in state.Entries)
            if (entry.DayKey == dayKey) ids.Add(entry.NpcId);
        return ids.ToImmutableArray();
    }

    private static int Find(CustomerOrderSubmitAttemptLedger state, long attemptId)
    {
        for (var i = 0; i < state.Entries.Length; i++)
            if (state.Entries[i].AttemptId == attemptId) return i;
        return -1;
    }
}
