using System.Collections.Immutable;

namespace MyGardenWorld.Rules.ResidentOrders;

public enum ResidentOrderSubmitAttemptPhase
{
    Reserved = 0,
    Pending = 1,
    Confirmed = 2,
    LockedUnknown = 3,
    Rejected = 4,
}

public enum ResidentOrderSubmitRejectionCategory
{
    ServerRejected = 0,
    InsufficientStock = 1,
    BoxUnavailable = 2,
    UnknownOrder = 3,
}

public sealed record ResidentOrderSubmitAttemptEntry(long AttemptId, string DayKey, long BoxId, string OrderId, long SentUnixMs, ResidentOrderSubmitAttemptPhase Phase, int Rejection);

/// <summary>Content equality for the immutable ordered resident-order submit attempt ledger.</summary>
public sealed record ResidentOrderSubmitAttemptLedger(ImmutableArray<ResidentOrderSubmitAttemptEntry> Entries)
{
    public static readonly ResidentOrderSubmitAttemptLedger Empty = new(ImmutableArray<ResidentOrderSubmitAttemptEntry>.Empty);

    public bool Equals(ResidentOrderSubmitAttemptLedger? other)
    {
        if (other is null) return false;
        if (Entries.IsDefault || other.Entries.IsDefault) return Entries.IsDefault && other.Entries.IsDefault;
        if (Entries.Length != other.Entries.Length) return false;
        for (var i = 0; i < Entries.Length; i++)
        {
            var a = Entries[i]; var b = other.Entries[i];
            if (a is null || b is null || a.AttemptId != b.AttemptId || a.DayKey != b.DayKey || a.BoxId != b.BoxId
                || a.OrderId != b.OrderId || a.SentUnixMs != b.SentUnixMs || a.Phase != b.Phase || a.Rejection != b.Rejection) return false;
        }
        return true;
    }

    public override int GetHashCode()
    {
        var hash = new HashCode();
        if (!Entries.IsDefault)
        {
            foreach (var entry in Entries)
            {
                if (entry is null) continue;
                hash.Add(entry.AttemptId); hash.Add(entry.DayKey); hash.Add(entry.BoxId); hash.Add(entry.OrderId);
                hash.Add(entry.SentUnixMs); hash.Add(entry.Phase); hash.Add(entry.Rejection);
            }
        }
        return hash.ToHashCode();
    }
}

public sealed record ResidentOrderSubmitAttemptTransition(bool Accepted, string Reason, ResidentOrderSubmitAttemptLedger State);

/// <summary>
/// Pure default-off resident-order submit attempt lifecycle (R-13/R-02). A submit is reserved before any
/// future dispatch decision, then pending until authoritative order-board evidence is declared. At most one
/// attempt per (dayKey, boxId, orderId): a rejected or unknown-locked order instance is never resubmitted
/// that day; a refilled order carries a new order id and may be attempted again. Confirmation requires
/// authoritative evidence declared by the caller. Pure only: no request.
/// </summary>
public static class ResidentOrderSubmitAttemptRules
{
    public const int MaxKeptAttempts = 500;
    public const int NoRejection = -1;

    public static bool IsValid(ResidentOrderSubmitAttemptLedger? state)
    {
        if (state is null || state.Entries.IsDefault) return false;
        if (state.Entries.Length > MaxKeptAttempts) return false;
        long previousId = 0;
        var seenKeys = new HashSet<(string, long, string)>();
        foreach (var entry in state.Entries)
        {
            if (entry is null || entry.AttemptId <= previousId || entry.AttemptId <= 0 || entry.SentUnixMs < 0
                || string.IsNullOrWhiteSpace(entry.DayKey) || string.IsNullOrWhiteSpace(entry.OrderId) || entry.BoxId <= 0
                || entry.Phase is < ResidentOrderSubmitAttemptPhase.Reserved or > ResidentOrderSubmitAttemptPhase.Rejected
                || (entry.Phase == ResidentOrderSubmitAttemptPhase.Rejected
                    ? entry.Rejection is < (int)ResidentOrderSubmitRejectionCategory.ServerRejected or > (int)ResidentOrderSubmitRejectionCategory.UnknownOrder
                    : entry.Rejection != NoRejection)) return false;
            if (!seenKeys.Add((entry.DayKey, entry.BoxId, entry.OrderId))) return false;
            previousId = entry.AttemptId;
        }
        return true;
    }

    public static ResidentOrderSubmitAttemptTransition Reserve(ResidentOrderSubmitAttemptLedger? state, long attemptId, string dayKey, long boxId, string orderId, long sentUnixMs)
    {
        if (!IsValid(state)) return Rejected(state, "resident-order-submit-attempt-state-invalid");
        if (attemptId <= 0 || string.IsNullOrWhiteSpace(dayKey) || string.IsNullOrWhiteSpace(orderId) || boxId <= 0 || sentUnixMs < 0)
            return Rejected(state, "resident-order-submit-attempt-input-invalid");
        if (state!.Entries.Any(e => e.AttemptId == attemptId)) return Rejected(state, "resident-order-submit-attempt-id-already-recorded");
        if (state.Entries.Length > 0 && attemptId <= state.Entries[^1].AttemptId) return Rejected(state, "resident-order-submit-attempt-id-not-increasing");
        if (state.Entries.Any(e => e.DayKey == dayKey && e.BoxId == boxId && e.OrderId == orderId))
            return Rejected(state, "resident-order-submit-attempt-order-day-already-attempted");
        if (state.Entries.Length >= MaxKeptAttempts)
            return Rejected(state, "resident-order-submit-attempt-ledger-full");
        var entries = state.Entries.Add(new(attemptId, dayKey, boxId, orderId, sentUnixMs, ResidentOrderSubmitAttemptPhase.Reserved, NoRejection));
        var next = new ResidentOrderSubmitAttemptLedger(entries);
        if (!IsValid(next)) return Rejected(state, "resident-order-submit-attempt-state-invalid");
        return new(true, "resident-order-submit-attempt-reserved", next);
    }

    public static ResidentOrderSubmitAttemptTransition MarkPending(ResidentOrderSubmitAttemptLedger? state, long attemptId)
    {
        if (!IsValid(state)) return Rejected(state, "resident-order-submit-attempt-state-invalid");
        if (attemptId <= 0) return Rejected(state, "resident-order-submit-attempt-input-invalid");
        var i = Find(state!, attemptId); if (i < 0) return Rejected(state, "resident-order-submit-attempt-not-found");
        if (state!.Entries[i].Phase != ResidentOrderSubmitAttemptPhase.Reserved) return Rejected(state, "resident-order-submit-attempt-not-reserved");
        return new(true, "resident-order-submit-attempt-marked-pending", state with { Entries = state.Entries.SetItem(i, state.Entries[i] with { Phase = ResidentOrderSubmitAttemptPhase.Pending }) });
    }

    public static ResidentOrderSubmitAttemptTransition MarkConfirmed(ResidentOrderSubmitAttemptLedger? state, long attemptId)
    {
        if (!IsValid(state)) return Rejected(state, "resident-order-submit-attempt-state-invalid");
        if (attemptId <= 0) return Rejected(state, "resident-order-submit-attempt-input-invalid");
        var i = Find(state!, attemptId); if (i < 0) return Rejected(state, "resident-order-submit-attempt-not-found");
        if (state!.Entries[i].Phase != ResidentOrderSubmitAttemptPhase.Pending) return Rejected(state, "resident-order-submit-attempt-not-pending");
        return new(true, "resident-order-submit-attempt-marked-confirmed", state with { Entries = state.Entries.SetItem(i, state.Entries[i] with { Phase = ResidentOrderSubmitAttemptPhase.Confirmed }) });
    }

    public static ResidentOrderSubmitAttemptTransition MarkLockedUnknown(ResidentOrderSubmitAttemptLedger? state, long attemptId)
    {
        if (!IsValid(state)) return Rejected(state, "resident-order-submit-attempt-state-invalid");
        if (attemptId <= 0) return Rejected(state, "resident-order-submit-attempt-input-invalid");
        var i = Find(state!, attemptId); if (i < 0) return Rejected(state, "resident-order-submit-attempt-not-found");
        if (state!.Entries[i].Phase != ResidentOrderSubmitAttemptPhase.Pending) return Rejected(state, "resident-order-submit-attempt-not-pending");
        return new(true, "resident-order-submit-attempt-marked-locked-unknown", state with { Entries = state.Entries.SetItem(i, state.Entries[i] with { Phase = ResidentOrderSubmitAttemptPhase.LockedUnknown }) });
    }

    public static ResidentOrderSubmitAttemptTransition MarkRejected(ResidentOrderSubmitAttemptLedger? state, long attemptId, ResidentOrderSubmitRejectionCategory category)
    {
        if (!IsValid(state)) return Rejected(state, "resident-order-submit-attempt-state-invalid");
        if (attemptId <= 0 || category is < ResidentOrderSubmitRejectionCategory.ServerRejected or > ResidentOrderSubmitRejectionCategory.UnknownOrder)
            return Rejected(state, "resident-order-submit-attempt-input-invalid");
        var i = Find(state!, attemptId); if (i < 0) return Rejected(state, "resident-order-submit-attempt-not-found");
        if (state!.Entries[i].Phase != ResidentOrderSubmitAttemptPhase.Pending) return Rejected(state, "resident-order-submit-attempt-not-pending");
        return new(true, "resident-order-submit-attempt-marked-rejected", state with { Entries = state.Entries.SetItem(i, state.Entries[i] with { Phase = ResidentOrderSubmitAttemptPhase.Rejected, Rejection = (int)category }) });
    }

    /// <summary>Order ids attempted for a box on a day, feeding the one-attempt-per-order-instance gate.</summary>
    public static IReadOnlyList<string> AttemptedOrderIdsForBoxDay(ResidentOrderSubmitAttemptLedger? state, string dayKey, long boxId)
    {
        if (!IsValid(state) || string.IsNullOrWhiteSpace(dayKey) || boxId <= 0) return Array.Empty<string>();
        return state!.Entries.Where(e => e.DayKey == dayKey && e.BoxId == boxId).Select(e => e.OrderId).Distinct().OrderBy(id => id, StringComparer.Ordinal).ToArray();
    }

    private static int Find(ResidentOrderSubmitAttemptLedger state, long attemptId)
    {
        for (var i = 0; i < state.Entries.Length; i++) if (state.Entries[i].AttemptId == attemptId) return i;
        return -1;
    }

    private static ResidentOrderSubmitAttemptTransition Rejected(ResidentOrderSubmitAttemptLedger? state, string reason) =>
        new(false, reason, IsValid(state) ? state! : ResidentOrderSubmitAttemptLedger.Empty);
}
