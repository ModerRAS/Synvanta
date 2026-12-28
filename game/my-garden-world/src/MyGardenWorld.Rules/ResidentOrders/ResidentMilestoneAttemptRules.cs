using System.Collections.Immutable;

namespace MyGardenWorld.Rules.ResidentOrders;

public enum ResidentMilestoneAttemptPhase
{
    Reserved = 0,
    Pending = 1,
    Confirmed = 2,
    Rejected = 3,
}

public enum ResidentMilestoneRejectionCategory
{
    AlreadyReceived = 0,
    PanelNotEntered = 1,
    Unknown = 2,
}

public sealed record ResidentMilestoneAttemptEntry(long AttemptId, string DayKey, int Target, long SentUnixMs, ResidentMilestoneAttemptPhase Phase, int Rejection);

/// <summary>Content equality for the immutable ordered resident-milestone attempt ledger.</summary>
public sealed record ResidentMilestoneAttemptLedger(ImmutableArray<ResidentMilestoneAttemptEntry> Entries)
{
    public static readonly ResidentMilestoneAttemptLedger Empty = new(ImmutableArray<ResidentMilestoneAttemptEntry>.Empty);

    public bool Equals(ResidentMilestoneAttemptLedger? other)
    {
        if (other is null) return false;
        if (Entries.IsDefault || other.Entries.IsDefault) return Entries.IsDefault && other.Entries.IsDefault;
        if (Entries.Length != other.Entries.Length) return false;
        for (var i = 0; i < Entries.Length; i++)
        {
            var a = Entries[i]; var b = other.Entries[i];
            if (a is null || b is null || a.AttemptId != b.AttemptId || a.DayKey != b.DayKey
                || a.Target != b.Target || a.SentUnixMs != b.SentUnixMs || a.Phase != b.Phase || a.Rejection != b.Rejection) return false;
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
                hash.Add(entry.AttemptId); hash.Add(entry.DayKey); hash.Add(entry.Target);
                hash.Add(entry.SentUnixMs); hash.Add(entry.Phase); hash.Add(entry.Rejection);
            }
        }
        return hash.ToHashCode();
    }
}

public sealed record ResidentMilestoneAttemptTransition(bool Accepted, string Reason, ResidentMilestoneAttemptLedger State);

/// <summary>
/// Pure default-off resident-order milestone attempt lifecycle (R-13). A milestone claim is reserved
/// before any future dispatch decision, then pending until an authoritative outcome is declared;
/// only a confirmed receipt records the tier as received. At most one non-rejected attempt per
/// (day, target); rejected attempts do not consume the per-cycle attempt cap. Pure only: no request.
/// </summary>
public static class ResidentMilestoneAttemptRules
{
    public const int MaxKeptAttempts = 500;
    public const int NoRejection = -1;

    public static bool IsValid(ResidentMilestoneAttemptLedger? state)
    {
        if (state is null || state.Entries.IsDefault) return false;
        if (state.Entries.Length > MaxKeptAttempts) return false;
        long previousId = 0;
        var seenKeys = new HashSet<(string, int)>();
        foreach (var entry in state.Entries)
        {
            if (entry is null || entry.AttemptId <= previousId || entry.AttemptId <= 0 || entry.SentUnixMs < 0
                || string.IsNullOrWhiteSpace(entry.DayKey)
                || entry.Target is < 1 or > 4
                || entry.Phase is < ResidentMilestoneAttemptPhase.Reserved or > ResidentMilestoneAttemptPhase.Rejected
                || (entry.Phase == ResidentMilestoneAttemptPhase.Rejected
                    ? entry.Rejection is < (int)ResidentMilestoneRejectionCategory.AlreadyReceived or > (int)ResidentMilestoneRejectionCategory.Unknown
                    : entry.Rejection != NoRejection)) return false;
            if (entry.Phase != ResidentMilestoneAttemptPhase.Rejected && !seenKeys.Add((entry.DayKey, entry.Target))) return false;
            previousId = entry.AttemptId;
        }
        return true;
    }

    public static ResidentMilestoneAttemptTransition Reserve(ResidentMilestoneAttemptLedger? state, long attemptId, string dayKey, int target, long sentUnixMs)
    {
        if (!IsValid(state)) return Rejected(state, "resident-milestone-attempt-state-invalid");
        if (attemptId <= 0 || string.IsNullOrWhiteSpace(dayKey) || sentUnixMs < 0 || target is < 1 or > 4)
            return Rejected(state, "resident-milestone-attempt-input-invalid");
        if (state!.Entries.Any(e => e.AttemptId == attemptId)) return Rejected(state, "resident-milestone-attempt-id-already-recorded");
        if (state.Entries.Length > 0 && attemptId <= state.Entries[^1].AttemptId) return Rejected(state, "resident-milestone-attempt-id-not-increasing");
        if (state.Entries.Any(e => e.DayKey == dayKey && e.Target == target && e.Phase != ResidentMilestoneAttemptPhase.Rejected))
            return Rejected(state, "resident-milestone-attempt-tier-already-attempted");
        if (CycleAttemptCount(state, dayKey) >= ResidentOrderMilestoneRules.MaxAttemptsPerCycle)
            return Rejected(state, "resident-milestone-attempt-cycle-limit");
        if (state.Entries.Length >= MaxKeptAttempts)
            return Rejected(state, "resident-milestone-attempt-ledger-full");
        var entries = state.Entries.Add(new(attemptId, dayKey, target, sentUnixMs, ResidentMilestoneAttemptPhase.Reserved, NoRejection))
            .Sort((a, b) => a.AttemptId.CompareTo(b.AttemptId));
        var next = state with { Entries = entries };
        if (!IsValid(next)) return Rejected(state, "resident-milestone-attempt-state-invalid");
        return new(true, "resident-milestone-attempt-reserved", next);
    }

    public static ResidentMilestoneAttemptTransition MarkPending(ResidentMilestoneAttemptLedger? state, long attemptId)
    {
        if (!IsValid(state)) return Rejected(state, "resident-milestone-attempt-state-invalid");
        if (attemptId <= 0) return Rejected(state, "resident-milestone-attempt-input-invalid");
        var i = Find(state!, attemptId); if (i < 0) return Rejected(state, "resident-milestone-attempt-not-found");
        if (state!.Entries[i].Phase != ResidentMilestoneAttemptPhase.Reserved) return Rejected(state, "resident-milestone-attempt-not-reserved");
        return new(true, "resident-milestone-attempt-marked-pending", state with { Entries = state.Entries.SetItem(i, state.Entries[i] with { Phase = ResidentMilestoneAttemptPhase.Pending }) });
    }

    public static ResidentMilestoneAttemptTransition MarkConfirmed(ResidentMilestoneAttemptLedger? state, long attemptId)
    {
        if (!IsValid(state)) return Rejected(state, "resident-milestone-attempt-state-invalid");
        if (attemptId <= 0) return Rejected(state, "resident-milestone-attempt-input-invalid");
        var i = Find(state!, attemptId); if (i < 0) return Rejected(state, "resident-milestone-attempt-not-found");
        if (state!.Entries[i].Phase != ResidentMilestoneAttemptPhase.Pending) return Rejected(state, "resident-milestone-attempt-not-pending");
        return new(true, "resident-milestone-attempt-marked-confirmed", state with { Entries = state.Entries.SetItem(i, state.Entries[i] with { Phase = ResidentMilestoneAttemptPhase.Confirmed }) });
    }

    public static ResidentMilestoneAttemptTransition MarkRejected(ResidentMilestoneAttemptLedger? state, long attemptId, ResidentMilestoneRejectionCategory category)
    {
        if (!IsValid(state)) return Rejected(state, "resident-milestone-attempt-state-invalid");
        if (attemptId <= 0 || category is < ResidentMilestoneRejectionCategory.AlreadyReceived or > ResidentMilestoneRejectionCategory.Unknown)
            return Rejected(state, "resident-milestone-attempt-input-invalid");
        var i = Find(state!, attemptId); if (i < 0) return Rejected(state, "resident-milestone-attempt-not-found");
        if (state!.Entries[i].Phase != ResidentMilestoneAttemptPhase.Pending) return Rejected(state, "resident-milestone-attempt-not-pending");
        return new(true, "resident-milestone-attempt-marked-rejected", state with { Entries = state.Entries.SetItem(i, state.Entries[i] with { Phase = ResidentMilestoneAttemptPhase.Rejected, Rejection = (int)category }) });
    }

    /// <summary>Non-rejected attempts for a day, feeding the per-cycle cap (R-12).</summary>
    public static int CycleAttemptCount(ResidentMilestoneAttemptLedger? state, string dayKey)
    {
        if (!IsValid(state) || string.IsNullOrWhiteSpace(dayKey)) return 0;
        return state!.Entries.Count(e => e.DayKey == dayKey && e.Phase != ResidentMilestoneAttemptPhase.Rejected);
    }

    public static IReadOnlyList<int> ConfirmedTargets(ResidentMilestoneAttemptLedger? state, string dayKey)
    {
        if (!IsValid(state) || string.IsNullOrWhiteSpace(dayKey)) return Array.Empty<int>();
        return state!.Entries.Where(e => e.DayKey == dayKey && e.Phase == ResidentMilestoneAttemptPhase.Confirmed)
            .Select(e => e.Target).Distinct().OrderBy(t => t).ToArray();
    }

    private static int Find(ResidentMilestoneAttemptLedger state, long attemptId)
    {
        for (var i = 0; i < state.Entries.Length; i++) if (state.Entries[i].AttemptId == attemptId) return i;
        return -1;
    }

    private static ResidentMilestoneAttemptTransition Rejected(ResidentMilestoneAttemptLedger? state, string reason) =>
        new(false, reason, IsValid(state) ? state! : ResidentMilestoneAttemptLedger.Empty);
}
