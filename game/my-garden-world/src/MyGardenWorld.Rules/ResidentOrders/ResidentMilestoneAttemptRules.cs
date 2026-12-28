using System.Collections.Immutable;

namespace MyGardenWorld.Rules.ResidentOrders;

public enum ResidentMilestoneAttemptPhase
{
    Reserved = 0,
    Pending = 1,
    Confirmed = 2,
}

public sealed record ResidentMilestoneAttemptEntry(long AttemptId, int Target, ResidentMilestoneAttemptPhase Phase);

/// <summary>Content equality for the immutable ordered resident milestone attempt ledger.</summary>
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
            if (a is null || b is null || a.AttemptId != b.AttemptId || a.Target != b.Target || a.Phase != b.Phase) return false;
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
                hash.Add(entry.AttemptId); hash.Add(entry.Target); hash.Add(entry.Phase);
            }
        }
        return hash.ToHashCode();
    }
}

public sealed record ResidentMilestoneAttemptTransition(bool Accepted, string Reason, ResidentMilestoneAttemptLedger State);

/// <summary>
/// Pure durable intent lifecycle for one milestone claim (R-13). Each target is recorded at most
/// once: a reservation is persisted before any dispatch, a successful response only moves the
/// entry to Pending, and Confirmed requires an explicit caller declaration of server or
/// authoritative-state confirmation. No request is sent, observed or executed here.
/// </summary>
public static class ResidentMilestoneAttemptRules
{
    public const int MaxEntries = 500;

    public static bool IsValid(ResidentMilestoneAttemptLedger? state)
    {
        if (state is null || state.Entries.IsDefault || state.Entries.Length > MaxEntries) return false;
        long previousId = 0; var targets = new HashSet<int>();
        for (var i = 0; i < state.Entries.Length; i++)
        {
            var entry = state.Entries[i];
            if (entry is null || entry.AttemptId <= previousId || entry.AttemptId <= 0 || entry.Target < 1 || entry.Target > 4
                || entry.Phase is < ResidentMilestoneAttemptPhase.Reserved or > ResidentMilestoneAttemptPhase.Confirmed
                || !targets.Add(entry.Target)) return false;
            previousId = entry.AttemptId;
        }
        return true;
    }

    public static ResidentMilestoneAttemptTransition Reserve(ResidentMilestoneAttemptLedger? state, long attemptId, int target)
    {
        if (!IsValid(state)) return Rejected(state, "resident-milestone-attempt-state-invalid");
        if (attemptId <= 0) return Rejected(state, "resident-milestone-attempt-id-invalid");
        if (target < 1 || target > 4) return Rejected(state, "resident-milestone-attempt-target-invalid");
        if (state!.Entries.Any(e => e.AttemptId == attemptId)) return Rejected(state, "resident-milestone-attempt-id-already-recorded");
        if (state.Entries.Any(e => e.Target == target)) return Rejected(state, "resident-milestone-attempt-target-already-recorded");
        if (state.Entries.Length >= MaxEntries) return Rejected(state, "resident-milestone-attempt-capacity-full");
        var next = state with { Entries = state.Entries.Add(new(attemptId, target, ResidentMilestoneAttemptPhase.Reserved)).Sort((a, b) => a.AttemptId.CompareTo(b.AttemptId)) };
        return new(true, "resident-milestone-attempt-reserved", next);
    }

    public static ResidentMilestoneAttemptTransition MarkPending(ResidentMilestoneAttemptLedger? state, long attemptId)
    {
        if (!IsValid(state)) return Rejected(state, "resident-milestone-attempt-state-invalid");
        if (attemptId <= 0) return Rejected(state, "resident-milestone-attempt-id-invalid");
        var i = Find(state!, attemptId); if (i < 0) return Rejected(state, "resident-milestone-attempt-not-found");
        if (state!.Entries[i].Phase != ResidentMilestoneAttemptPhase.Reserved) return Rejected(state, "resident-milestone-attempt-not-reserved");
        return new(true, "resident-milestone-attempt-marked-pending", state with { Entries = state.Entries.SetItem(i, state.Entries[i] with { Phase = ResidentMilestoneAttemptPhase.Pending }) });
    }

    public static ResidentMilestoneAttemptTransition MarkConfirmed(ResidentMilestoneAttemptLedger? state, long attemptId)
    {
        if (!IsValid(state)) return Rejected(state, "resident-milestone-attempt-state-invalid");
        if (attemptId <= 0) return Rejected(state, "resident-milestone-attempt-id-invalid");
        var i = Find(state!, attemptId); if (i < 0) return Rejected(state, "resident-milestone-attempt-not-found");
        if (state!.Entries[i].Phase != ResidentMilestoneAttemptPhase.Pending) return Rejected(state, "resident-milestone-attempt-not-pending");
        return new(true, "resident-milestone-attempt-marked-confirmed", state with { Entries = state.Entries.SetItem(i, state.Entries[i] with { Phase = ResidentMilestoneAttemptPhase.Confirmed }) });
    }

    private static int Find(ResidentMilestoneAttemptLedger state, long attemptId)
    {
        for (var i = 0; i < state.Entries.Length; i++) if (state.Entries[i].AttemptId == attemptId) return i;
        return -1;
    }

    private static ResidentMilestoneAttemptTransition Rejected(ResidentMilestoneAttemptLedger? state, string reason) =>
        new(false, reason, IsValid(state) ? state! : ResidentMilestoneAttemptLedger.Empty);
}