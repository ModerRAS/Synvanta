using System.Collections.Immutable;

namespace MyGardenWorld.Rules.FlowerRack;

public enum FlowerArtFirstSharePhase
{
    Reserved = 0,
    Pending = 1,
    Confirmed = 2,
    LockedUnknown = 3,
    Rejected = 4,
}

public enum FlowerArtFirstShareRejectionCategory
{
    ServerRejected = 0,
    EvidenceInsufficient = 1,
    AlreadyReceived = 2,
}

public sealed record FlowerArtFirstShareEntry(long AttemptId, string DayKey, long FlowerArtId, FlowerArtFirstSharePhase Phase, int Rejection = -1);

/// <summary>Content equality for the immutable ordered first-share attempt ledger.</summary>
public sealed record FlowerArtFirstShareLedger(ImmutableArray<FlowerArtFirstShareEntry> Entries)
{
    public static readonly FlowerArtFirstShareLedger Empty = new(ImmutableArray<FlowerArtFirstShareEntry>.Empty);

    public bool Equals(FlowerArtFirstShareLedger? other)
    {
        if (other is null) return false;
        if (Entries.IsDefault || other.Entries.IsDefault) return Entries.IsDefault && other.Entries.IsDefault;
        if (Entries.Length != other.Entries.Length) return false;
        for (var i = 0; i < Entries.Length; i++)
        {
            var a = Entries[i]; var b = other.Entries[i];
            if (a is null || b is null || a.AttemptId != b.AttemptId || a.DayKey != b.DayKey
                || a.FlowerArtId != b.FlowerArtId || a.Phase != b.Phase || a.Rejection != b.Rejection) return false;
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
                hash.Add(entry.AttemptId); hash.Add(entry.DayKey); hash.Add(entry.FlowerArtId); hash.Add(entry.Phase);
                hash.Add(entry.Rejection);
            }
        }
        return hash.ToHashCode();
    }
}

public sealed record FlowerArtFirstShareTransition(bool Accepted, string Reason, FlowerArtFirstShareLedger State);

/// <summary>
/// Pure default-off first-share attempt lifecycle (R-15/R-16/R-17). One entry per (day, art):
/// a share is reserved before dispatch, then pending until the authoritative reward state
/// confirms it; a response alone never confirms. Daily cap is 5 attempts (any phase), and
/// only one entry per cycle is allowed. MAX_KEPT_ATTEMPTS=500 bounds storage only.
/// </summary>
public static class FlowerArtFirstShareRules
{
    public const long DailyMaxAttempts = 5;
    public const int MaxKeptAttempts = 500;
    public const long ShareId = 6;

    public static bool IsValid(FlowerArtFirstShareLedger? state)
    {
        if (state is null || state.Entries.IsDefault) return false;
        if (state.Entries.Length > MaxKeptAttempts) return false;
        long previousId = 0; var keys = new HashSet<(string, long)>();
        for (var i = 0; i < state.Entries.Length; i++)
        {
            var entry = state.Entries[i];
            if (entry is null || entry.AttemptId <= previousId || entry.AttemptId <= 0 || entry.FlowerArtId <= 0
                || string.IsNullOrWhiteSpace(entry.DayKey)
                || entry.Phase is < FlowerArtFirstSharePhase.Reserved or > FlowerArtFirstSharePhase.Rejected
                || (entry.Phase == FlowerArtFirstSharePhase.Rejected
                    ? entry.Rejection is < 0 or > (int)FlowerArtFirstShareRejectionCategory.AlreadyReceived
                    : entry.Rejection != -1)
                || !keys.Add((entry.DayKey, entry.FlowerArtId))) return false;
            previousId = entry.AttemptId;
        }
        return true;
    }

    public static FlowerArtFirstShareTransition Reserve(FlowerArtFirstShareLedger? state, long attemptId, string dayKey, long flowerArtId, int cycleAttempts)
    {
        if (!IsValid(state)) return Rejected(state, "flower-art-first-share-state-invalid");
        if (attemptId <= 0 || string.IsNullOrWhiteSpace(dayKey) || flowerArtId <= 0 || cycleAttempts < 0)
            return Rejected(state, "flower-art-first-share-input-invalid");
        if (cycleAttempts >= 1) return Rejected(state, "flower-art-first-share-cycle-limit");
        if (state!.Entries.Any(e => e.AttemptId == attemptId)) return Rejected(state, "flower-art-first-share-attempt-id-already-recorded");
        if (state.Entries.Any(e => e.DayKey == dayKey && e.FlowerArtId == flowerArtId))
            return Rejected(state, "flower-art-first-share-already-recorded");
        if (state.Entries.Count(e => e.DayKey == dayKey) >= DailyMaxAttempts)
            return Rejected(state, "flower-art-first-share-daily-limit");
        if (state.Entries.Length >= MaxKeptAttempts)
            return Rejected(state, "flower-art-first-share-ledger-full");
        var entries = state.Entries.Add(new(attemptId, dayKey, flowerArtId, FlowerArtFirstSharePhase.Reserved))
            .Sort((a, b) => a.AttemptId.CompareTo(b.AttemptId));
        var next = state with { Entries = entries };
        if (!IsValid(next)) return Rejected(state, "flower-art-first-share-state-invalid");
        return new(true, "flower-art-first-share-reserved", next);
    }

    public static FlowerArtFirstShareTransition MarkPending(FlowerArtFirstShareLedger? state, long attemptId)
    {
        if (!IsValid(state)) return Rejected(state, "flower-art-first-share-state-invalid");
        if (attemptId <= 0) return Rejected(state, "flower-art-first-share-input-invalid");
        var i = Find(state!, attemptId); if (i < 0) return Rejected(state, "flower-art-first-share-not-found");
        if (state!.Entries[i].Phase != FlowerArtFirstSharePhase.Reserved) return Rejected(state, "flower-art-first-share-not-reserved");
        return new(true, "flower-art-first-share-marked-pending", state with { Entries = state.Entries.SetItem(i, state.Entries[i] with { Phase = FlowerArtFirstSharePhase.Pending }) });
    }

    public static FlowerArtFirstShareTransition MarkConfirmed(FlowerArtFirstShareLedger? state, long attemptId)
    {
        if (!IsValid(state)) return Rejected(state, "flower-art-first-share-state-invalid");
        if (attemptId <= 0) return Rejected(state, "flower-art-first-share-input-invalid");
        var i = Find(state!, attemptId); if (i < 0) return Rejected(state, "flower-art-first-share-not-found");
        if (state!.Entries[i].Phase != FlowerArtFirstSharePhase.Pending) return Rejected(state, "flower-art-first-share-not-pending");
        return new(true, "flower-art-first-share-marked-confirmed", state with { Entries = state.Entries.SetItem(i, state.Entries[i] with { Phase = FlowerArtFirstSharePhase.Confirmed }) });
    }

    public static FlowerArtFirstShareTransition MarkLockedUnknown(FlowerArtFirstShareLedger? state, long attemptId)
    {
        if (!IsValid(state)) return Rejected(state, "flower-art-first-share-state-invalid");
        if (attemptId <= 0) return Rejected(state, "flower-art-first-share-input-invalid");
        var i = Find(state!, attemptId); if (i < 0) return Rejected(state, "flower-art-first-share-not-found");
        if (state!.Entries[i].Phase != FlowerArtFirstSharePhase.Pending) return Rejected(state, "flower-art-first-share-not-pending");
        return new(true, "flower-art-first-share-marked-locked-unknown", state with { Entries = state.Entries.SetItem(i, state.Entries[i] with { Phase = FlowerArtFirstSharePhase.LockedUnknown }) });
    }

    public static FlowerArtFirstShareTransition MarkRejected(FlowerArtFirstShareLedger? state, long attemptId, FlowerArtFirstShareRejectionCategory category)
    {
        if (!Enum.IsDefined(category)) return Rejected(state, "flower-art-first-share-rejection-category-invalid");
        if (!IsValid(state)) return Rejected(state, "flower-art-first-share-state-invalid");
        if (attemptId <= 0) return Rejected(state, "flower-art-first-share-input-invalid");
        var i = Find(state!, attemptId); if (i < 0) return Rejected(state, "flower-art-first-share-not-found");
        if (state!.Entries[i].Phase != FlowerArtFirstSharePhase.Pending) return Rejected(state, "flower-art-first-share-not-pending");
        return new(true, "flower-art-first-share-marked-rejected", state with { Entries = state.Entries.SetItem(i, state.Entries[i] with { Phase = FlowerArtFirstSharePhase.Rejected, Rejection = (int)category }) });
    }

    private static int Find(FlowerArtFirstShareLedger state, long attemptId)
    {
        for (var i = 0; i < state.Entries.Length; i++) if (state.Entries[i].AttemptId == attemptId) return i;
        return -1;
    }

    private static FlowerArtFirstShareTransition Rejected(FlowerArtFirstShareLedger? state, string reason) =>
        new(false, reason, IsValid(state) ? state! : FlowerArtFirstShareLedger.Empty);
}
