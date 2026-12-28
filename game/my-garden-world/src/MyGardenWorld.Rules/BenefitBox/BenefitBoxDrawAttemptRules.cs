using System.Collections.Immutable;

namespace MyGardenWorld.Rules.BenefitBox;

public enum BenefitBoxDrawAttemptPhase
{
    Reserved = 0,
    Pending = 1,
    Confirmed = 2,
    LockedUnknown = 3,
    Rejected = 4
}

public enum BenefitBoxDrawRejectionCategory
{
    ServerRejected = 0,
    EvidenceInsufficient = 1,
    ExperienceGuard = 2
}

public sealed record BenefitBoxDrawAttemptEntry(
    long AttemptId,
    string DayKey,
    long DrawNo,
    long SentUnixMs,
    BenefitBoxDrawAttemptPhase Phase,
    int Rejection);

public sealed record BenefitBoxDrawAttemptLedger(ImmutableArray<BenefitBoxDrawAttemptEntry> Entries)
{
    public static BenefitBoxDrawAttemptLedger Empty => new(ImmutableArray<BenefitBoxDrawAttemptEntry>.Empty);
}

public readonly record struct BenefitBoxDrawAttemptTransition(
    bool Accepted,
    BenefitBoxDrawAttemptLedger? State,
    string Reason)
{
    public static BenefitBoxDrawAttemptTransition AcceptedState(BenefitBoxDrawAttemptLedger state) => new(true, state, "");
    public static BenefitBoxDrawAttemptTransition Rejected(string reason) => new(false, null, reason);
}

/// <summary>
/// Pure default-off benefit-box draw attempt lifecycle (BB-01/BB-04/BB-06). A draw attempt is keyed by
/// (dayKey, drawNo): at most one attempt per draw number per local day. Reserving records write intent
/// before any future dispatch decision; phases advance only on caller-declared dispatch or authoritative
/// outcome. The ledger fails closed at <see cref="MaxKeptAttempts"/> instead of truncating, so Pending
/// results stay settleable and LockedUnknown/Rejected locks are never forgotten.
/// </summary>
public static class BenefitBoxDrawAttemptRules
{
    public const int MaxKeptAttempts = 500;

    public static bool IsValid(BenefitBoxDrawAttemptLedger? ledger)
    {
        if (ledger is null || ledger.Entries.IsDefault) return false;
        if (ledger.Entries.Length > MaxKeptAttempts) return false;
        long previousId = 0;
        var seenKeys = new HashSet<(string, long)>();
        foreach (var entry in ledger.Entries)
        {
            if (entry is null || entry.AttemptId <= previousId || string.IsNullOrWhiteSpace(entry.DayKey)
                || entry.DrawNo <= 0 || entry.SentUnixMs < 0 || !Enum.IsDefined(entry.Phase)) return false;
            if (entry.Phase == BenefitBoxDrawAttemptPhase.Rejected)
            {
                if (entry.Rejection < 0 || entry.Rejection > (int)BenefitBoxDrawRejectionCategory.ExperienceGuard) return false;
            }
            else if (entry.Rejection != -1) return false;
            if (!seenKeys.Add((entry.DayKey, entry.DrawNo))) return false;
            previousId = entry.AttemptId;
        }
        return true;
    }

    public static BenefitBoxDrawAttemptTransition Reserve(BenefitBoxDrawAttemptLedger? state, long attemptId, string? dayKey, long drawNo, long sentUnixMs)
    {
        if (!IsValid(state)) return BenefitBoxDrawAttemptTransition.Rejected("benefit-box-draw-attempt-invalid-ledger");
        if (attemptId <= 0 || string.IsNullOrWhiteSpace(dayKey) || drawNo <= 0 || sentUnixMs < 0)
            return BenefitBoxDrawAttemptTransition.Rejected("benefit-box-draw-attempt-invalid-input");
        foreach (var entry in state!.Entries)
        {
            if (entry.AttemptId == attemptId) return BenefitBoxDrawAttemptTransition.Rejected("benefit-box-draw-attempt-duplicate-attempt-id");
            if (entry.DayKey == dayKey && entry.DrawNo == drawNo)
                return BenefitBoxDrawAttemptTransition.Rejected("benefit-box-draw-attempt-draw-day-already-attempted");
        }
        if (state.Entries.Length >= MaxKeptAttempts)
            return BenefitBoxDrawAttemptTransition.Rejected("benefit-box-draw-attempt-ledger-full");
        if (state.Entries.Length > 0 && attemptId <= state.Entries[^1].AttemptId)
            return BenefitBoxDrawAttemptTransition.Rejected("benefit-box-draw-attempt-id-not-increasing");
        var next = new BenefitBoxDrawAttemptLedger(
            state.Entries.Add(new BenefitBoxDrawAttemptEntry(attemptId, dayKey, drawNo, sentUnixMs, BenefitBoxDrawAttemptPhase.Reserved, -1)));
        if (!IsValid(next)) return BenefitBoxDrawAttemptTransition.Rejected("benefit-box-draw-attempt-invalid-ledger");
        return BenefitBoxDrawAttemptTransition.AcceptedState(next);
    }

    public static BenefitBoxDrawAttemptTransition MarkPending(BenefitBoxDrawAttemptLedger? state, long attemptId)
    {
        if (!IsValid(state)) return BenefitBoxDrawAttemptTransition.Rejected("benefit-box-draw-attempt-invalid-ledger");
        var index = IndexOf(state!, attemptId);
        if (index < 0) return BenefitBoxDrawAttemptTransition.Rejected("benefit-box-draw-attempt-unknown-attempt-id");
        if (state!.Entries[index].Phase != BenefitBoxDrawAttemptPhase.Reserved)
            return BenefitBoxDrawAttemptTransition.Rejected("benefit-box-draw-attempt-not-reserved");
        return BenefitBoxDrawAttemptTransition.AcceptedState(WithPhase(state, index, BenefitBoxDrawAttemptPhase.Pending));
    }

    public static BenefitBoxDrawAttemptTransition MarkConfirmed(BenefitBoxDrawAttemptLedger? state, long attemptId)
    {
        if (!IsValid(state)) return BenefitBoxDrawAttemptTransition.Rejected("benefit-box-draw-attempt-invalid-ledger");
        var index = IndexOf(state!, attemptId);
        if (index < 0) return BenefitBoxDrawAttemptTransition.Rejected("benefit-box-draw-attempt-unknown-attempt-id");
        if (state!.Entries[index].Phase != BenefitBoxDrawAttemptPhase.Pending)
            return BenefitBoxDrawAttemptTransition.Rejected("benefit-box-draw-attempt-not-pending");
        return BenefitBoxDrawAttemptTransition.AcceptedState(WithPhase(state, index, BenefitBoxDrawAttemptPhase.Confirmed));
    }

    public static BenefitBoxDrawAttemptTransition MarkLockedUnknown(BenefitBoxDrawAttemptLedger? state, long attemptId)
    {
        if (!IsValid(state)) return BenefitBoxDrawAttemptTransition.Rejected("benefit-box-draw-attempt-invalid-ledger");
        var index = IndexOf(state!, attemptId);
        if (index < 0) return BenefitBoxDrawAttemptTransition.Rejected("benefit-box-draw-attempt-unknown-attempt-id");
        if (state!.Entries[index].Phase != BenefitBoxDrawAttemptPhase.Pending)
            return BenefitBoxDrawAttemptTransition.Rejected("benefit-box-draw-attempt-not-pending");
        return BenefitBoxDrawAttemptTransition.AcceptedState(WithPhase(state, index, BenefitBoxDrawAttemptPhase.LockedUnknown));
    }

    public static BenefitBoxDrawAttemptTransition MarkRejected(BenefitBoxDrawAttemptLedger? state, long attemptId, BenefitBoxDrawRejectionCategory category)
    {
        if (!IsValid(state)) return BenefitBoxDrawAttemptTransition.Rejected("benefit-box-draw-attempt-invalid-ledger");
        if (!Enum.IsDefined(category)) return BenefitBoxDrawAttemptTransition.Rejected("benefit-box-draw-attempt-invalid-rejection");
        var index = IndexOf(state!, attemptId);
        if (index < 0) return BenefitBoxDrawAttemptTransition.Rejected("benefit-box-draw-attempt-unknown-attempt-id");
        if (state!.Entries[index].Phase != BenefitBoxDrawAttemptPhase.Pending)
            return BenefitBoxDrawAttemptTransition.Rejected("benefit-box-draw-attempt-not-pending");
        var entries = state.Entries.SetItem(index, state!.Entries[index] with { Phase = BenefitBoxDrawAttemptPhase.Rejected, Rejection = (int)category });
        return BenefitBoxDrawAttemptTransition.AcceptedState(new BenefitBoxDrawAttemptLedger(entries));
    }

    public static SortedSet<long> AttemptedDrawNosForDay(BenefitBoxDrawAttemptLedger? state, string? dayKey)
    {
        var result = new SortedSet<long>();
        if (!IsValid(state) || string.IsNullOrWhiteSpace(dayKey)) return result;
        foreach (var entry in state!.Entries) if (entry.DayKey == dayKey) result.Add(entry.DrawNo);
        return result;
    }

    private static BenefitBoxDrawAttemptLedger WithPhase(BenefitBoxDrawAttemptLedger state, int index, BenefitBoxDrawAttemptPhase phase) =>
        new(state.Entries.SetItem(index, state!.Entries[index] with { Phase = phase }));

    private static int IndexOf(BenefitBoxDrawAttemptLedger state, long attemptId)
    {
        for (var i = 0; i < state.Entries.Length; i++)
            if (state.Entries[i].AttemptId == attemptId) return i;
        return -1;
    }
}
