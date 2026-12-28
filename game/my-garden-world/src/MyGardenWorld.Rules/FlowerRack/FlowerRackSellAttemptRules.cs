using System.Collections.Immutable;

namespace MyGardenWorld.Rules.FlowerRack;

public enum FlowerRackSellAttemptPhase
{
    Reserved = 0,
    Pending = 1,
    Confirmed = 2,
    LockedUnknown = 3,
    Rejected = 4,
}

public enum FlowerRackSellRejectionCategory
{
    ServerRejected = 0,
    NoMatureItem = 1,
    SnapshotUnknown = 2,
}

public sealed record FlowerRackSellAttemptEntry(long AttemptId, string DayKey, string SellKey, int PlannedItemCount, long SentUnixMs, FlowerRackSellAttemptPhase Phase, int Rejection);

/// <summary>Content equality for the immutable ordered flower-rack sell attempt ledger.</summary>
public sealed record FlowerRackSellAttemptLedger(ImmutableArray<FlowerRackSellAttemptEntry> Entries)
{
    public static readonly FlowerRackSellAttemptLedger Empty = new(ImmutableArray<FlowerRackSellAttemptEntry>.Empty);

    public bool Equals(FlowerRackSellAttemptLedger? other)
    {
        if (other is null) return false;
        if (Entries.IsDefault || other.Entries.IsDefault) return Entries.IsDefault && other.Entries.IsDefault;
        if (Entries.Length != other.Entries.Length) return false;
        for (var i = 0; i < Entries.Length; i++)
        {
            var a = Entries[i]; var b = other.Entries[i];
            if (a is null || b is null || a.AttemptId != b.AttemptId || a.DayKey != b.DayKey || a.SellKey != b.SellKey
                || a.PlannedItemCount != b.PlannedItemCount || a.SentUnixMs != b.SentUnixMs || a.Phase != b.Phase || a.Rejection != b.Rejection) return false;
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
                hash.Add(entry.AttemptId); hash.Add(entry.DayKey); hash.Add(entry.SellKey); hash.Add(entry.PlannedItemCount);
                hash.Add(entry.SentUnixMs); hash.Add(entry.Phase); hash.Add(entry.Rejection);
            }
        }
        return hash.ToHashCode();
    }
}

public sealed record FlowerRackSellAttemptTransition(bool Accepted, string Reason, FlowerRackSellAttemptLedger State);

/// <summary>
/// Pure default-off flower-rack sell attempt lifecycle (R-11). A sell is reserved before any
/// future dispatch decision, then pending until an authoritative outcome is declared. At most
/// one attempt per (dayKey, sellKey): a rejected or unknown-locked sell is never retried the
/// same day; confirmation is declared only after the dual authoritative evidence of an
/// authoritative gold increase and a rack state update. Pure only: no request.
/// </summary>
public static class FlowerRackSellAttemptRules
{
    public const int MaxKeptAttempts = 500;
    public const int NoRejection = -1;

    public static bool IsValid(FlowerRackSellAttemptLedger? state)
    {
        if (state is null || state.Entries.IsDefault) return false;
        if (state.Entries.Length > MaxKeptAttempts) return false;
        long previousId = 0;
        var seenKeys = new HashSet<(string, string)>();
        foreach (var entry in state.Entries)
        {
            if (entry is null || entry.AttemptId <= previousId || entry.AttemptId <= 0 || entry.SentUnixMs < 0
                || string.IsNullOrWhiteSpace(entry.DayKey) || string.IsNullOrWhiteSpace(entry.SellKey) || entry.PlannedItemCount <= 0
                || entry.Phase is < FlowerRackSellAttemptPhase.Reserved or > FlowerRackSellAttemptPhase.Rejected
                || (entry.Phase == FlowerRackSellAttemptPhase.Rejected
                    ? entry.Rejection is < (int)FlowerRackSellRejectionCategory.ServerRejected or > (int)FlowerRackSellRejectionCategory.SnapshotUnknown
                    : entry.Rejection != NoRejection)) return false;
            if (!seenKeys.Add((entry.DayKey, entry.SellKey))) return false;
            previousId = entry.AttemptId;
        }
        return true;
    }

    public static FlowerRackSellAttemptTransition Reserve(FlowerRackSellAttemptLedger? state, long attemptId, string dayKey, string sellKey, int plannedItemCount, long sentUnixMs)
    {
        if (!IsValid(state)) return Rejected(state, "flower-rack-sell-attempt-state-invalid");
        if (attemptId <= 0 || string.IsNullOrWhiteSpace(dayKey) || string.IsNullOrWhiteSpace(sellKey) || plannedItemCount <= 0 || sentUnixMs < 0)
            return Rejected(state, "flower-rack-sell-attempt-input-invalid");
        if (state!.Entries.Any(e => e.AttemptId == attemptId)) return Rejected(state, "flower-rack-sell-attempt-id-already-recorded");
        if (state.Entries.Length > 0 && attemptId <= state.Entries[^1].AttemptId) return Rejected(state, "flower-rack-sell-attempt-id-not-increasing");
        if (state.Entries.Any(e => e.DayKey == dayKey && e.SellKey == sellKey))
            return Rejected(state, "flower-rack-sell-attempt-sell-day-already-attempted");
        if (state.Entries.Length >= MaxKeptAttempts)
            return Rejected(state, "flower-rack-sell-attempt-ledger-full");
        var entries = state.Entries.Add(new(attemptId, dayKey, sellKey, plannedItemCount, sentUnixMs, FlowerRackSellAttemptPhase.Reserved, NoRejection));
        var next = new FlowerRackSellAttemptLedger(entries);
        if (!IsValid(next)) return Rejected(state, "flower-rack-sell-attempt-state-invalid");
        return new(true, "flower-rack-sell-attempt-reserved", next);
    }

    public static FlowerRackSellAttemptTransition MarkPending(FlowerRackSellAttemptLedger? state, long attemptId)
    {
        if (!IsValid(state)) return Rejected(state, "flower-rack-sell-attempt-state-invalid");
        if (attemptId <= 0) return Rejected(state, "flower-rack-sell-attempt-input-invalid");
        var i = Find(state!, attemptId); if (i < 0) return Rejected(state, "flower-rack-sell-attempt-not-found");
        if (state!.Entries[i].Phase != FlowerRackSellAttemptPhase.Reserved) return Rejected(state, "flower-rack-sell-attempt-not-reserved");
        return new(true, "flower-rack-sell-attempt-marked-pending", state with { Entries = state.Entries.SetItem(i, state.Entries[i] with { Phase = FlowerRackSellAttemptPhase.Pending }) });
    }

    public static FlowerRackSellAttemptTransition MarkConfirmed(FlowerRackSellAttemptLedger? state, long attemptId)
    {
        if (!IsValid(state)) return Rejected(state, "flower-rack-sell-attempt-state-invalid");
        if (attemptId <= 0) return Rejected(state, "flower-rack-sell-attempt-input-invalid");
        var i = Find(state!, attemptId); if (i < 0) return Rejected(state, "flower-rack-sell-attempt-not-found");
        if (state!.Entries[i].Phase != FlowerRackSellAttemptPhase.Pending) return Rejected(state, "flower-rack-sell-attempt-not-pending");
        return new(true, "flower-rack-sell-attempt-marked-confirmed", state with { Entries = state.Entries.SetItem(i, state.Entries[i] with { Phase = FlowerRackSellAttemptPhase.Confirmed }) });
    }

    public static FlowerRackSellAttemptTransition MarkLockedUnknown(FlowerRackSellAttemptLedger? state, long attemptId)
    {
        if (!IsValid(state)) return Rejected(state, "flower-rack-sell-attempt-state-invalid");
        if (attemptId <= 0) return Rejected(state, "flower-rack-sell-attempt-input-invalid");
        var i = Find(state!, attemptId); if (i < 0) return Rejected(state, "flower-rack-sell-attempt-not-found");
        if (state!.Entries[i].Phase != FlowerRackSellAttemptPhase.Pending) return Rejected(state, "flower-rack-sell-attempt-not-pending");
        return new(true, "flower-rack-sell-attempt-marked-locked-unknown", state with { Entries = state.Entries.SetItem(i, state.Entries[i] with { Phase = FlowerRackSellAttemptPhase.LockedUnknown }) });
    }

    public static FlowerRackSellAttemptTransition MarkRejected(FlowerRackSellAttemptLedger? state, long attemptId, FlowerRackSellRejectionCategory category)
    {
        if (!IsValid(state)) return Rejected(state, "flower-rack-sell-attempt-state-invalid");
        if (attemptId <= 0 || category is < FlowerRackSellRejectionCategory.ServerRejected or > FlowerRackSellRejectionCategory.SnapshotUnknown)
            return Rejected(state, "flower-rack-sell-attempt-input-invalid");
        var i = Find(state!, attemptId); if (i < 0) return Rejected(state, "flower-rack-sell-attempt-not-found");
        if (state!.Entries[i].Phase != FlowerRackSellAttemptPhase.Pending) return Rejected(state, "flower-rack-sell-attempt-not-pending");
        return new(true, "flower-rack-sell-attempt-marked-rejected", state with { Entries = state.Entries.SetItem(i, state.Entries[i] with { Phase = FlowerRackSellAttemptPhase.Rejected, Rejection = (int)category }) });
    }

    /// <summary>Sell keys attempted on a day, feeding the one-attempt-per-(day, sell) gate.</summary>
    public static IReadOnlyList<string> AttemptedSellKeysForDay(FlowerRackSellAttemptLedger? state, string dayKey)
    {
        if (!IsValid(state) || string.IsNullOrWhiteSpace(dayKey)) return Array.Empty<string>();
        return state!.Entries.Where(e => e.DayKey == dayKey).Select(e => e.SellKey).Distinct().OrderBy(k => k, StringComparer.Ordinal).ToArray();
    }

    /// <summary>Sell keys locked by an unknown result on a day; never retried that day.</summary>
    public static IReadOnlyList<string> LockedSellKeysForDay(FlowerRackSellAttemptLedger? state, string dayKey)
    {
        if (!IsValid(state) || string.IsNullOrWhiteSpace(dayKey)) return Array.Empty<string>();
        return state!.Entries.Where(e => e.DayKey == dayKey && e.Phase == FlowerRackSellAttemptPhase.LockedUnknown).Select(e => e.SellKey).Distinct().OrderBy(k => k, StringComparer.Ordinal).ToArray();
    }

    private static int Find(FlowerRackSellAttemptLedger state, long attemptId)
    {
        for (var i = 0; i < state.Entries.Length; i++) if (state.Entries[i].AttemptId == attemptId) return i;
        return -1;
    }

    private static FlowerRackSellAttemptTransition Rejected(FlowerRackSellAttemptLedger? state, string reason) =>
        new(false, reason, IsValid(state) ? state! : FlowerRackSellAttemptLedger.Empty);
}
