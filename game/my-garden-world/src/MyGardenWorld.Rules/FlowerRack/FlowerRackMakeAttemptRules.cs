using System.Collections.Immutable;

namespace MyGardenWorld.Rules.FlowerRack;

public enum FlowerRackMakeAttemptPhase
{
    Reserved = 0,
    Pending = 1,
    Confirmed = 2,
    LockedUnknown = 3,
    Rejected = 4,
}

public enum FlowerRackMakeRejectionCategory
{
    ServerRejected = 0,
    MaterialShortage = 1,
    OrderPressure = 2,
    TargetNotAllowed = 3,
}

public sealed record FlowerRackMakeAttemptEntry(long AttemptId, string DayKey, long ArtId, long SentUnixMs, FlowerRackMakeAttemptPhase Phase, int Rejection);

/// <summary>Content equality for the immutable ordered flower-rack make attempt ledger.</summary>
public sealed record FlowerRackMakeAttemptLedger(ImmutableArray<FlowerRackMakeAttemptEntry> Entries)
{
    public static readonly FlowerRackMakeAttemptLedger Empty = new(ImmutableArray<FlowerRackMakeAttemptEntry>.Empty);

    public bool Equals(FlowerRackMakeAttemptLedger? other)
    {
        if (other is null) return false;
        if (Entries.IsDefault || other.Entries.IsDefault) return Entries.IsDefault && other.Entries.IsDefault;
        if (Entries.Length != other.Entries.Length) return false;
        for (var i = 0; i < Entries.Length; i++)
        {
            var a = Entries[i]; var b = other.Entries[i];
            if (a is null || b is null || a.AttemptId != b.AttemptId || a.DayKey != b.DayKey || a.ArtId != b.ArtId
                || a.SentUnixMs != b.SentUnixMs || a.Phase != b.Phase || a.Rejection != b.Rejection) return false;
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
                hash.Add(entry.AttemptId); hash.Add(entry.DayKey); hash.Add(entry.ArtId);
                hash.Add(entry.SentUnixMs); hash.Add(entry.Phase); hash.Add(entry.Rejection);
            }
        }
        return hash.ToHashCode();
    }
}

public sealed record FlowerRackMakeAttemptTransition(bool Accepted, string Reason, FlowerRackMakeAttemptLedger State);

/// <summary>
/// Pure default-off flower-rack make attempt lifecycle (R-02/R-03). A make is reserved before any future
/// dispatch decision, then pending until authoritative rack-state evidence is declared. At most one
/// attempt per (dayKey, artId): a rejected or unknown-locked make is never retried that day, so a recipe
/// is never spent twice for the same art. Confirmation requires authoritative evidence declared by the
/// caller. Pure only: no request.
/// </summary>
public static class FlowerRackMakeAttemptRules
{
    public const int MaxKeptAttempts = 500;
    public const int NoRejection = -1;

    public static bool IsValid(FlowerRackMakeAttemptLedger? state)
    {
        if (state is null || state.Entries.IsDefault) return false;
        if (state.Entries.Length > MaxKeptAttempts) return false;
        long previousId = 0;
        var seenKeys = new HashSet<(string, long)>();
        foreach (var entry in state.Entries)
        {
            if (entry is null || entry.AttemptId <= previousId || entry.AttemptId <= 0 || entry.SentUnixMs < 0
                || string.IsNullOrWhiteSpace(entry.DayKey) || entry.ArtId <= 0
                || entry.Phase is < FlowerRackMakeAttemptPhase.Reserved or > FlowerRackMakeAttemptPhase.Rejected
                || (entry.Phase == FlowerRackMakeAttemptPhase.Rejected
                    ? entry.Rejection is < (int)FlowerRackMakeRejectionCategory.ServerRejected or > (int)FlowerRackMakeRejectionCategory.TargetNotAllowed
                    : entry.Rejection != NoRejection)) return false;
            if (!seenKeys.Add((entry.DayKey, entry.ArtId))) return false;
            previousId = entry.AttemptId;
        }
        return true;
    }

    public static FlowerRackMakeAttemptTransition Reserve(FlowerRackMakeAttemptLedger? state, long attemptId, string dayKey, long artId, long sentUnixMs)
    {
        if (!IsValid(state)) return Rejected(state, "flower-rack-make-attempt-state-invalid");
        if (attemptId <= 0 || string.IsNullOrWhiteSpace(dayKey) || artId <= 0 || sentUnixMs < 0)
            return Rejected(state, "flower-rack-make-attempt-input-invalid");
        if (state!.Entries.Any(e => e.AttemptId == attemptId)) return Rejected(state, "flower-rack-make-attempt-id-already-recorded");
        if (state.Entries.Length > 0 && attemptId <= state.Entries[^1].AttemptId) return Rejected(state, "flower-rack-make-attempt-id-not-increasing");
        if (state.Entries.Any(e => e.DayKey == dayKey && e.ArtId == artId))
            return Rejected(state, "flower-rack-make-attempt-art-day-already-attempted");
        if (state.Entries.Length >= MaxKeptAttempts)
            return Rejected(state, "flower-rack-make-attempt-ledger-full");
        var entries = state.Entries.Add(new(attemptId, dayKey, artId, sentUnixMs, FlowerRackMakeAttemptPhase.Reserved, NoRejection));
        var next = new FlowerRackMakeAttemptLedger(entries);
        if (!IsValid(next)) return Rejected(state, "flower-rack-make-attempt-state-invalid");
        return new(true, "flower-rack-make-attempt-reserved", next);
    }

    public static FlowerRackMakeAttemptTransition MarkPending(FlowerRackMakeAttemptLedger? state, long attemptId)
    {
        if (!IsValid(state)) return Rejected(state, "flower-rack-make-attempt-state-invalid");
        if (attemptId <= 0) return Rejected(state, "flower-rack-make-attempt-input-invalid");
        var i = Find(state!, attemptId); if (i < 0) return Rejected(state, "flower-rack-make-attempt-not-found");
        if (state!.Entries[i].Phase != FlowerRackMakeAttemptPhase.Reserved) return Rejected(state, "flower-rack-make-attempt-not-reserved");
        return new(true, "flower-rack-make-attempt-marked-pending", state with { Entries = state.Entries.SetItem(i, state.Entries[i] with { Phase = FlowerRackMakeAttemptPhase.Pending }) });
    }

    public static FlowerRackMakeAttemptTransition MarkConfirmed(FlowerRackMakeAttemptLedger? state, long attemptId)
    {
        if (!IsValid(state)) return Rejected(state, "flower-rack-make-attempt-state-invalid");
        if (attemptId <= 0) return Rejected(state, "flower-rack-make-attempt-input-invalid");
        var i = Find(state!, attemptId); if (i < 0) return Rejected(state, "flower-rack-make-attempt-not-found");
        if (state!.Entries[i].Phase != FlowerRackMakeAttemptPhase.Pending) return Rejected(state, "flower-rack-make-attempt-not-pending");
        return new(true, "flower-rack-make-attempt-marked-confirmed", state with { Entries = state.Entries.SetItem(i, state.Entries[i] with { Phase = FlowerRackMakeAttemptPhase.Confirmed }) });
    }

    public static FlowerRackMakeAttemptTransition MarkLockedUnknown(FlowerRackMakeAttemptLedger? state, long attemptId)
    {
        if (!IsValid(state)) return Rejected(state, "flower-rack-make-attempt-state-invalid");
        if (attemptId <= 0) return Rejected(state, "flower-rack-make-attempt-input-invalid");
        var i = Find(state!, attemptId); if (i < 0) return Rejected(state, "flower-rack-make-attempt-not-found");
        if (state!.Entries[i].Phase != FlowerRackMakeAttemptPhase.Pending) return Rejected(state, "flower-rack-make-attempt-not-pending");
        return new(true, "flower-rack-make-attempt-marked-locked-unknown", state with { Entries = state.Entries.SetItem(i, state.Entries[i] with { Phase = FlowerRackMakeAttemptPhase.LockedUnknown }) });
    }

    public static FlowerRackMakeAttemptTransition MarkRejected(FlowerRackMakeAttemptLedger? state, long attemptId, FlowerRackMakeRejectionCategory category)
    {
        if (!IsValid(state)) return Rejected(state, "flower-rack-make-attempt-state-invalid");
        if (attemptId <= 0 || category is < FlowerRackMakeRejectionCategory.ServerRejected or > FlowerRackMakeRejectionCategory.TargetNotAllowed)
            return Rejected(state, "flower-rack-make-attempt-input-invalid");
        var i = Find(state!, attemptId); if (i < 0) return Rejected(state, "flower-rack-make-attempt-not-found");
        if (state!.Entries[i].Phase != FlowerRackMakeAttemptPhase.Pending) return Rejected(state, "flower-rack-make-attempt-not-pending");
        return new(true, "flower-rack-make-attempt-marked-rejected", state with { Entries = state.Entries.SetItem(i, state.Entries[i] with { Phase = FlowerRackMakeAttemptPhase.Rejected, Rejection = (int)category }) });
    }

    /// <summary>Art ids attempted on a day, feeding the one-attempt-per-(day, art) gate.</summary>
    public static IReadOnlyList<long> AttemptedArtIdsForDay(FlowerRackMakeAttemptLedger? state, string dayKey)
    {
        if (!IsValid(state) || string.IsNullOrWhiteSpace(dayKey)) return Array.Empty<long>();
        return state!.Entries.Where(e => e.DayKey == dayKey).Select(e => e.ArtId).Distinct().OrderBy(id => id).ToArray();
    }

    private static int Find(FlowerRackMakeAttemptLedger state, long attemptId)
    {
        for (var i = 0; i < state.Entries.Length; i++) if (state.Entries[i].AttemptId == attemptId) return i;
        return -1;
    }

    private static FlowerRackMakeAttemptTransition Rejected(FlowerRackMakeAttemptLedger? state, string reason) =>
        new(false, reason, IsValid(state) ? state! : FlowerRackMakeAttemptLedger.Empty);
}
