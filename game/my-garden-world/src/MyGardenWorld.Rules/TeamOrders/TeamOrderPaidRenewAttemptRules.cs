using System.Collections.Immutable;

namespace MyGardenWorld.Rules.TeamOrders;

public enum TeamOrderPaidRenewAttemptPhase
{
    Reserved = 0,
    Pending = 1,
    Confirmed = 2,
    LockedUnknown = 3,
    Rejected = 4,
}

public enum TeamOrderPaidRenewRejectionCategory
{
    ServerRejected = 0,
}

public sealed record TeamOrderPaidRenewAttemptEntry(long AttemptId, string ChallengeKey, long CostYuanbao, long SentUnixMs, TeamOrderPaidRenewAttemptPhase Phase, int Rejection);

/// <summary>Content equality for the immutable ordered team-order paid-renew attempt ledger.</summary>
public sealed record TeamOrderPaidRenewAttemptLedger(ImmutableArray<TeamOrderPaidRenewAttemptEntry> Entries)
{
    public static readonly TeamOrderPaidRenewAttemptLedger Empty = new(ImmutableArray<TeamOrderPaidRenewAttemptEntry>.Empty);

    public bool Equals(TeamOrderPaidRenewAttemptLedger? other)
    {
        if (other is null) return false;
        if (Entries.IsDefault || other.Entries.IsDefault) return Entries.IsDefault && other.Entries.IsDefault;
        if (Entries.Length != other.Entries.Length) return false;
        for (var i = 0; i < Entries.Length; i++)
        {
            var a = Entries[i]; var b = other.Entries[i];
            if (a is null || b is null || a.AttemptId != b.AttemptId || a.ChallengeKey != b.ChallengeKey
                || a.CostYuanbao != b.CostYuanbao || a.SentUnixMs != b.SentUnixMs || a.Phase != b.Phase || a.Rejection != b.Rejection) return false;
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
                hash.Add(entry.AttemptId); hash.Add(entry.ChallengeKey); hash.Add(entry.CostYuanbao);
                hash.Add(entry.SentUnixMs); hash.Add(entry.Phase); hash.Add(entry.Rejection);
            }
        }
        return hash.ToHashCode();
    }
}

public sealed record TeamOrderPaidRenewAttemptTransition(bool Accepted, string Reason, TeamOrderPaidRenewAttemptLedger State);

/// <summary>
/// Pure default-off team-order paid-renew attempt lifecycle (TO-11..TO-13). A paid renewal is reserved
/// before any future dispatch decision, then pending until an authoritative outcome is declared.
/// At most one attempt per challenge lifecycle: a confirmed renewal resets for a new challenge key,
/// an unknown result locks the challenge, and a server rejection stops without retry. Pure only: no request.
/// </summary>
public static class TeamOrderPaidRenewAttemptRules
{
    public const int MaxKeptAttempts = 500;
    public const int NoRejection = -1;

    public static bool IsValid(TeamOrderPaidRenewAttemptLedger? state)
    {
        if (state is null || state.Entries.IsDefault) return false;
        if (state.Entries.Length > MaxKeptAttempts) return false;
        long previousId = 0;
        var seenKeys = new HashSet<string>();
        foreach (var entry in state.Entries)
        {
            if (entry is null || entry.AttemptId <= previousId || entry.AttemptId <= 0 || entry.SentUnixMs < 0
                || string.IsNullOrWhiteSpace(entry.ChallengeKey) || entry.CostYuanbao <= 0
                || entry.Phase is < TeamOrderPaidRenewAttemptPhase.Reserved or > TeamOrderPaidRenewAttemptPhase.Rejected
                || (entry.Phase == TeamOrderPaidRenewAttemptPhase.Rejected
                    ? entry.Rejection is < (int)TeamOrderPaidRenewRejectionCategory.ServerRejected or > (int)TeamOrderPaidRenewRejectionCategory.ServerRejected
                    : entry.Rejection != NoRejection)) return false;
            if (!seenKeys.Add(entry.ChallengeKey)) return false;
            previousId = entry.AttemptId;
        }
        return true;
    }

    public static TeamOrderPaidRenewAttemptTransition Reserve(TeamOrderPaidRenewAttemptLedger? state, long attemptId, string challengeKey, long costYuanbao, long sentUnixMs)
    {
        if (!IsValid(state)) return Rejected(state, "team-order-paid-renew-attempt-state-invalid");
        if (attemptId <= 0 || string.IsNullOrWhiteSpace(challengeKey) || costYuanbao <= 0 || sentUnixMs < 0)
            return Rejected(state, "team-order-paid-renew-attempt-input-invalid");
        if (state!.Entries.Any(e => e.AttemptId == attemptId)) return Rejected(state, "team-order-paid-renew-attempt-id-already-recorded");
        if (state.Entries.Length > 0 && attemptId <= state.Entries[^1].AttemptId) return Rejected(state, "team-order-paid-renew-attempt-id-not-increasing");
        if (state.Entries.Any(e => e.ChallengeKey == challengeKey))
            return Rejected(state, "team-order-paid-renew-attempt-challenge-already-attempted");
        if (state.Entries.Length >= MaxKeptAttempts)
            return Rejected(state, "team-order-paid-renew-attempt-ledger-full");
        var entries = state.Entries.Add(new(attemptId, challengeKey, costYuanbao, sentUnixMs, TeamOrderPaidRenewAttemptPhase.Reserved, NoRejection))
            .Sort((a, b) => a.AttemptId.CompareTo(b.AttemptId));
        var next = state with { Entries = entries };
        if (!IsValid(next)) return Rejected(state, "team-order-paid-renew-attempt-state-invalid");
        return new(true, "team-order-paid-renew-attempt-reserved", next);
    }

    public static TeamOrderPaidRenewAttemptTransition MarkPending(TeamOrderPaidRenewAttemptLedger? state, long attemptId)
    {
        if (!IsValid(state)) return Rejected(state, "team-order-paid-renew-attempt-state-invalid");
        if (attemptId <= 0) return Rejected(state, "team-order-paid-renew-attempt-input-invalid");
        var i = Find(state!, attemptId); if (i < 0) return Rejected(state, "team-order-paid-renew-attempt-not-found");
        if (state!.Entries[i].Phase != TeamOrderPaidRenewAttemptPhase.Reserved) return Rejected(state, "team-order-paid-renew-attempt-not-reserved");
        return new(true, "team-order-paid-renew-attempt-marked-pending", state with { Entries = state.Entries.SetItem(i, state.Entries[i] with { Phase = TeamOrderPaidRenewAttemptPhase.Pending }) });
    }

    public static TeamOrderPaidRenewAttemptTransition MarkConfirmed(TeamOrderPaidRenewAttemptLedger? state, long attemptId)
    {
        if (!IsValid(state)) return Rejected(state, "team-order-paid-renew-attempt-state-invalid");
        if (attemptId <= 0) return Rejected(state, "team-order-paid-renew-attempt-input-invalid");
        var i = Find(state!, attemptId); if (i < 0) return Rejected(state, "team-order-paid-renew-attempt-not-found");
        if (state!.Entries[i].Phase != TeamOrderPaidRenewAttemptPhase.Pending) return Rejected(state, "team-order-paid-renew-attempt-not-pending");
        return new(true, "team-order-paid-renew-attempt-marked-confirmed", state with { Entries = state.Entries.SetItem(i, state.Entries[i] with { Phase = TeamOrderPaidRenewAttemptPhase.Confirmed }) });
    }

    public static TeamOrderPaidRenewAttemptTransition MarkLockedUnknown(TeamOrderPaidRenewAttemptLedger? state, long attemptId)
    {
        if (!IsValid(state)) return Rejected(state, "team-order-paid-renew-attempt-state-invalid");
        if (attemptId <= 0) return Rejected(state, "team-order-paid-renew-attempt-input-invalid");
        var i = Find(state!, attemptId); if (i < 0) return Rejected(state, "team-order-paid-renew-attempt-not-found");
        if (state!.Entries[i].Phase != TeamOrderPaidRenewAttemptPhase.Pending) return Rejected(state, "team-order-paid-renew-attempt-not-pending");
        return new(true, "team-order-paid-renew-attempt-marked-locked-unknown", state with { Entries = state.Entries.SetItem(i, state.Entries[i] with { Phase = TeamOrderPaidRenewAttemptPhase.LockedUnknown }) });
    }

    public static TeamOrderPaidRenewAttemptTransition MarkRejected(TeamOrderPaidRenewAttemptLedger? state, long attemptId, TeamOrderPaidRenewRejectionCategory category)
    {
        if (!IsValid(state)) return Rejected(state, "team-order-paid-renew-attempt-state-invalid");
        if (attemptId <= 0 || category is < TeamOrderPaidRenewRejectionCategory.ServerRejected or > TeamOrderPaidRenewRejectionCategory.ServerRejected)
            return Rejected(state, "team-order-paid-renew-attempt-input-invalid");
        var i = Find(state!, attemptId); if (i < 0) return Rejected(state, "team-order-paid-renew-attempt-not-found");
        if (state!.Entries[i].Phase != TeamOrderPaidRenewAttemptPhase.Pending) return Rejected(state, "team-order-paid-renew-attempt-not-pending");
        return new(true, "team-order-paid-renew-attempt-marked-rejected", state with { Entries = state.Entries.SetItem(i, state.Entries[i] with { Phase = TeamOrderPaidRenewAttemptPhase.Rejected, Rejection = (int)category }) });
    }

    /// <summary>Challenge keys with any recorded attempt, feeding the one-attempt-per-challenge gate (TO-11).</summary>
    public static IReadOnlyList<string> AttemptedChallengeKeys(TeamOrderPaidRenewAttemptLedger? state)
    {
        if (!IsValid(state)) return Array.Empty<string>();
        return state!.Entries.Select(e => e.ChallengeKey).Distinct().OrderBy(k => k, StringComparer.Ordinal).ToArray();
    }

    /// <summary>Challenge keys locked by an unknown result; never rebuy (TO-11).</summary>
    public static IReadOnlyList<string> LockedChallengeKeys(TeamOrderPaidRenewAttemptLedger? state)
    {
        if (!IsValid(state)) return Array.Empty<string>();
        return state!.Entries.Where(e => e.Phase == TeamOrderPaidRenewAttemptPhase.LockedUnknown).Select(e => e.ChallengeKey).Distinct().OrderBy(k => k, StringComparer.Ordinal).ToArray();
    }

    private static int Find(TeamOrderPaidRenewAttemptLedger state, long attemptId)
    {
        for (var i = 0; i < state.Entries.Length; i++) if (state.Entries[i].AttemptId == attemptId) return i;
        return -1;
    }

    private static TeamOrderPaidRenewAttemptTransition Rejected(TeamOrderPaidRenewAttemptLedger? state, string reason) =>
        new(false, reason, IsValid(state) ? state! : TeamOrderPaidRenewAttemptLedger.Empty);
}
