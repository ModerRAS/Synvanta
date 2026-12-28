using System.Collections.Immutable;

namespace MyGardenWorld.Rules.Pearl;

public enum PearlHireAttemptPhase
{
    Reserved = 0,
    Attempted = 1,
    Confirmed = 2,
}

public sealed record PearlHireAttemptEntry(long AttemptId, long CycleId, long CandidateUid, PearlHireAttemptPhase Phase);

/// <summary>Content equality for the immutable ordered pearl hire attempt ledger; arrays are never compared by reference.</summary>
public sealed record PearlHireAttemptLedger(ImmutableArray<PearlHireAttemptEntry> Entries)
{
    public static readonly PearlHireAttemptLedger Empty = new(ImmutableArray<PearlHireAttemptEntry>.Empty);

    public bool Equals(PearlHireAttemptLedger? other)
    {
        if (other is null) return false;
        if (Entries.IsDefault || other.Entries.IsDefault) return Entries.IsDefault && other.Entries.IsDefault;
        if (Entries.Length != other.Entries.Length) return false;
        for (var i = 0; i < Entries.Length; i++)
        {
            var a = Entries[i]; var b = other.Entries[i];
            if (a is null || b is null || a.AttemptId != b.AttemptId || a.CycleId != b.CycleId
                || a.CandidateUid != b.CandidateUid || a.Phase != b.Phase) return false;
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
                hash.Add(entry.AttemptId); hash.Add(entry.CycleId); hash.Add(entry.CandidateUid); hash.Add(entry.Phase);
            }
        }
        return hash.ToHashCode();
    }
}

public sealed record PearlHireAttemptTransition(bool Accepted, string Reason, PearlHireAttemptLedger State);

public enum PearlHireCycleAttemptState
{
    None = 0,
    Reserved = 1,
    Attempted = 2,
    Confirmed = 3,
    Unknown = 4,
}

/// <summary>
/// Pure default-off durable intent lifecycle for one planned pearl hire. A cycle is recorded at most once
/// forever, so a restart cannot re-plan a hire for the same cycle (PL-10). Reservation only records local
/// intent before any dispatch; no request is sent, observed or executed here, and no hire is confirmed
/// without an explicit caller declaration.
/// </summary>
public static class PearlHireAttemptRules
{
    public const int MaxKeptAttempts = 500;

    public static bool IsValid(PearlHireAttemptLedger? state)
    {
        if (state is null || state.Entries.IsDefault) return false;
        if (state.Entries.Length > MaxKeptAttempts) return false;
        long previousId = 0; var cycles = new HashSet<long>();
        for (var i = 0; i < state.Entries.Length; i++)
        {
            var entry = state.Entries[i];
            if (entry is null || entry.AttemptId <= previousId || entry.AttemptId <= 0 || entry.CycleId <= 0
                || entry.CandidateUid <= 0 || entry.Phase is < PearlHireAttemptPhase.Reserved or > PearlHireAttemptPhase.Confirmed
                || !cycles.Add(entry.CycleId)) return false;
            previousId = entry.AttemptId;
        }
        return true;
    }

    public static PearlHireAttemptTransition Reserve(PearlHireAttemptLedger? state, long attemptId, long cycleId, long candidateUid)
    {
        if (!IsValid(state)) return Rejected(state, "pearl-hire-attempt-state-invalid");
        if (state!.Entries.Length >= MaxKeptAttempts) return Rejected(state, "pearl-hire-attempt-ledger-full");
        if (attemptId <= 0) return Rejected(state, "pearl-hire-attempt-id-invalid");
        if (cycleId <= 0) return Rejected(state, "pearl-hire-attempt-cycle-invalid");
        if (candidateUid <= 0) return Rejected(state, "pearl-hire-attempt-candidate-invalid");
        if (state!.Entries.Any(e => e.AttemptId == attemptId)) return Rejected(state, "pearl-hire-attempt-id-already-recorded");
        if (state.Entries.Length > 0 && attemptId <= state.Entries[^1].AttemptId) return Rejected(state, "pearl-hire-attempt-id-not-increasing");
        if (state.Entries.Any(e => e.CycleId == cycleId)) return Rejected(state, "pearl-hire-attempt-cycle-already-recorded");
        var next = state with { Entries = state.Entries.Add(new(attemptId, cycleId, candidateUid, PearlHireAttemptPhase.Reserved)).Sort((a, b) => a.AttemptId.CompareTo(b.AttemptId)) };
        if (!IsValid(next)) return Rejected(state, "pearl-hire-attempt-state-invalid");
        return new(true, "pearl-hire-attempt-reserved", next);
    }

    public static PearlHireAttemptTransition MarkAttempted(PearlHireAttemptLedger? state, long attemptId)
    {
        if (!IsValid(state)) return Rejected(state, "pearl-hire-attempt-state-invalid");
        if (attemptId <= 0) return Rejected(state, "pearl-hire-attempt-id-invalid");
        var i = Find(state!, attemptId); if (i < 0) return Rejected(state, "pearl-hire-attempt-not-found");
        if (state!.Entries[i].Phase != PearlHireAttemptPhase.Reserved) return Rejected(state, "pearl-hire-attempt-not-reserved");
        return new(true, "pearl-hire-attempt-marked-attempted", state with { Entries = state.Entries.SetItem(i, state.Entries[i] with { Phase = PearlHireAttemptPhase.Attempted }) });
    }

    public static PearlHireAttemptTransition MarkConfirmed(PearlHireAttemptLedger? state, long attemptId)
    {
        if (!IsValid(state)) return Rejected(state, "pearl-hire-attempt-state-invalid");
        if (attemptId <= 0) return Rejected(state, "pearl-hire-attempt-id-invalid");
        var i = Find(state!, attemptId); if (i < 0) return Rejected(state, "pearl-hire-attempt-not-found");
        if (state!.Entries[i].Phase != PearlHireAttemptPhase.Attempted) return Rejected(state, "pearl-hire-attempt-not-attempted");
        return new(true, "pearl-hire-attempt-marked-confirmed", state with { Entries = state.Entries.SetItem(i, state.Entries[i] with { Phase = PearlHireAttemptPhase.Confirmed }) });
    }

    /// <summary>Maps a ledger to the cycle attempt lookup; invalid or non-positive state is never fresh.</summary>
    public static PearlHireCycleAttemptState Lookup(PearlHireAttemptLedger? state, long cycleId)
    {
        if (!IsValid(state) || cycleId <= 0) return PearlHireCycleAttemptState.Unknown;
        foreach (var entry in state!.Entries)
        {
            if (entry.CycleId == cycleId)
                return entry.Phase switch
                {
                    PearlHireAttemptPhase.Reserved => PearlHireCycleAttemptState.Reserved,
                    PearlHireAttemptPhase.Attempted => PearlHireCycleAttemptState.Attempted,
                    _ => PearlHireCycleAttemptState.Confirmed,
                };
        }
        return PearlHireCycleAttemptState.None;
    }

    private static int Find(PearlHireAttemptLedger state, long attemptId)
    {
        for (var i = 0; i < state.Entries.Length; i++) if (state.Entries[i].AttemptId == attemptId) return i;
        return -1;
    }

    private static PearlHireAttemptTransition Rejected(PearlHireAttemptLedger? state, string reason) =>
        new(false, reason, IsValid(state) ? state! : PearlHireAttemptLedger.Empty);
}
