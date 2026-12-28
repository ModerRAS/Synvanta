using System.Collections.Immutable;

namespace MyGardenWorld.Rules.Mail;

public sealed record MailAttemptKey(long MsId, long AllId);

public enum MailAttemptPhase
{
    Reserved = 0,
    Attempted = 1,
}

public sealed record MailAttemptEntry(long AttemptId, MailAttemptKey Key, MailAttemptPhase Phase);

public enum MailAttemptState
{
    Unknown = 0,
    NotAttempted = 1,
    Attempted = 2,
}

/// <summary>Content equality for the immutable ordered mail attempt ledger; arrays are never compared by reference.</summary>
public sealed record MailAttemptLedger(ImmutableArray<MailAttemptEntry> Entries)
{
    public static readonly MailAttemptLedger Empty = new(ImmutableArray<MailAttemptEntry>.Empty);

    public bool Equals(MailAttemptLedger? other)
    {
        if (other is null) return false;
        if (Entries.IsDefault || other.Entries.IsDefault) return Entries.IsDefault && other.Entries.IsDefault;
        if (Entries.Length != other.Entries.Length) return false;
        for (var i = 0; i < Entries.Length; i++)
        {
            var a = Entries[i]; var b = other.Entries[i];
            if (a is null || b is null || a.AttemptId != b.AttemptId || a.Phase != b.Phase || !Equals(a.Key, b.Key)) return false;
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
                hash.Add(entry.AttemptId); hash.Add(entry.Phase); hash.Add(entry.Key);
            }
        }
        return hash.ToHashCode();
    }
}

public sealed record MailAttemptTransition(bool Accepted, string Reason, MailAttemptLedger State);

/// <summary>
/// Pure default-off durable intent lifecycle for a single mail claim. A (msId, allId) identity is recorded
/// at most once forever, so a restart cannot re-plan a claim. Reservation only records local intent before any
/// dispatch; no request is sent, observed or executed here, and no receipt or reward is confirmed.
/// </summary>
public static class MailAttemptRules
{
    public const int MaxKeptAttempts = 500;

    public static bool IsValid(MailAttemptLedger? state)
    {
        if (state is null || state.Entries.IsDefault) return false;
        if (state.Entries.Length > MaxKeptAttempts) return false;
        long previousId = 0; var keys = new HashSet<MailAttemptKey>();
        for (var i = 0; i < state.Entries.Length; i++)
        {
            var entry = state.Entries[i];
            if (entry is null || entry.AttemptId <= previousId || entry.AttemptId <= 0 || entry.Key is null || !IsValidKey(entry.Key)
                || entry.Phase is < MailAttemptPhase.Reserved or > MailAttemptPhase.Attempted) return false;
            if (!keys.Add(entry.Key)) return false;
            previousId = entry.AttemptId;
        }
        return true;
    }

    private static bool IsValidKey(MailAttemptKey? key) => key is not null && key.MsId >= 0 && key.AllId >= 0 && (key.MsId > 0 || key.AllId > 0);

    public static MailAttemptTransition Reserve(MailAttemptLedger? state, long attemptId, MailAttemptKey? key)
    {
        if (!IsValid(state)) return Rejected(state, "mail-attempt-state-invalid");
        if (state!.Entries.Length >= MaxKeptAttempts) return Rejected(state, "mail-attempt-ledger-full");
        if (attemptId <= 0) return Rejected(state, "mail-attempt-id-invalid");
        if (!IsValidKey(key)) return Rejected(state, "mail-attempt-key-invalid");
        if (state!.Entries.Any(e => e.AttemptId == attemptId)) return Rejected(state, "mail-attempt-id-already-recorded");
        if (state.Entries.Length > 0 && attemptId <= state.Entries[^1].AttemptId) return Rejected(state, "mail-attempt-id-not-increasing");
        if (state.Entries.Any(e => Equals(e.Key, key))) return Rejected(state, "mail-attempt-target-already-recorded");
        var next = state with { Entries = state.Entries.Add(new(attemptId, key!, MailAttemptPhase.Reserved)).Sort((a, b) => a.AttemptId.CompareTo(b.AttemptId)) };
        if (!IsValid(next)) return Rejected(state, "mail-attempt-state-invalid");
        return new(true, "mail-attempt-reserved", next);
    }

    public static MailAttemptTransition MarkAttempted(MailAttemptLedger? state, long attemptId)
    {
        if (!IsValid(state)) return Rejected(state, "mail-attempt-state-invalid");
        if (attemptId <= 0) return Rejected(state, "mail-attempt-id-invalid");
        var i = Find(state!, attemptId); if (i < 0) return Rejected(state, "mail-attempt-not-found");
        if (state!.Entries[i].Phase != MailAttemptPhase.Reserved) return Rejected(state, "mail-attempt-not-reserved");
        return new(true, "mail-attempt-marked-attempted", state with { Entries = state.Entries.SetItem(i, state.Entries[i] with { Phase = MailAttemptPhase.Attempted }) });
    }

    /// <summary>Maps a ledger to an attempt lookup; invalid state or a zero identity is never fresh.</summary>
    public static MailAttemptState Lookup(MailAttemptLedger? state, long msId, long allId)
    {
        if (!IsValid(state) || (msId <= 0 && allId <= 0)) return MailAttemptState.Unknown;
        foreach (var entry in state!.Entries)
        {
            if (entry.Key.MsId == msId && entry.Key.AllId == allId)
                return MailAttemptState.Attempted;
        }
        return MailAttemptState.NotAttempted;
    }

    private static int Find(MailAttemptLedger state, long attemptId)
    {
        for (var i = 0; i < state.Entries.Length; i++) if (state.Entries[i].AttemptId == attemptId) return i;
        return -1;
    }

    private static MailAttemptTransition Rejected(MailAttemptLedger? state, string reason) =>
        new(false, reason, IsValid(state) ? state! : MailAttemptLedger.Empty);
}
