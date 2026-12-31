using System.Collections.Immutable;

namespace MyGardenWorld.Rules.WeeklyRewards;

public enum WeeklyRewardClaimFamily
{
    WeeklyActivity = 0,
    ScoreBox = 1,
    SysLevel = 2,
    RoadNode = 3,
}

public enum WeeklyRewardClaimAttemptPhase
{
    Reserved = 0,
    Pending = 1,
    Confirmed = 2,
    LockedUnknown = 3,
    Rejected = 4,
}

public enum WeeklyRewardClaimRejectionCategory
{
    ServerRejected = 0,
    AlreadyClaimed = 1,
    NotReached = 2,
    GuardBlocked = 3,
}

public sealed record WeeklyRewardClaimAttemptEntry(long AttemptId, string WeekKey, WeeklyRewardClaimFamily Family, string ClaimKey, long SentUnixMs, WeeklyRewardClaimAttemptPhase Phase, int Rejection);

/// <summary>Content equality for the immutable ordered weekly-reward claim attempt ledger.</summary>
public sealed record WeeklyRewardClaimAttemptLedger(ImmutableArray<WeeklyRewardClaimAttemptEntry> Entries)
{
    public static readonly WeeklyRewardClaimAttemptLedger Empty = new(ImmutableArray<WeeklyRewardClaimAttemptEntry>.Empty);

    public bool Equals(WeeklyRewardClaimAttemptLedger? other)
    {
        if (other is null) return false;
        if (Entries.IsDefault || other.Entries.IsDefault) return Entries.IsDefault && other.Entries.IsDefault;
        if (Entries.Length != other.Entries.Length) return false;
        for (var i = 0; i < Entries.Length; i++)
        {
            var a = Entries[i]; var b = other.Entries[i];
            if (a is null || b is null || a.AttemptId != b.AttemptId || a.WeekKey != b.WeekKey || a.Family != b.Family
                || a.ClaimKey != b.ClaimKey || a.SentUnixMs != b.SentUnixMs || a.Phase != b.Phase || a.Rejection != b.Rejection) return false;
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
                hash.Add(entry.AttemptId); hash.Add(entry.WeekKey); hash.Add(entry.Family); hash.Add(entry.ClaimKey);
                hash.Add(entry.SentUnixMs); hash.Add(entry.Phase); hash.Add(entry.Rejection);
            }
        }
        return hash.ToHashCode();
    }
}

public sealed record WeeklyRewardClaimAttemptTransition(bool Accepted, string Reason, WeeklyRewardClaimAttemptLedger State);

/// <summary>
/// Pure default-off weekly-reward claim attempt lifecycle (W-12/W-13). A claim is reserved before any future
/// dispatch decision, then pending until authoritative ledger evidence is declared. At most one attempt per
/// (weekKey, claimKey) across all four families: a rejected or unknown-locked claim is never re-claimed the
/// same week; confirmation requires authoritative evidence declared by the caller. Pure only: no request.
/// </summary>
public static class WeeklyRewardClaimAttemptRules
{
    private static readonly System.Text.UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    public const int MaxKeptAttempts = 500;
    public const int MaxArchivedAttemptsPerPeriod = 500;
    public const int NoRejection = -1;

    public static bool IsValid(WeeklyRewardClaimAttemptLedger? state)
        => IsValid(state, MaxKeptAttempts);

    /// <summary>Validates a ledger against an explicit entry cap: the live ledger uses
    /// <see cref="MaxKeptAttempts"/>, per-period archive shards use <see cref="MaxArchivedAttemptsPerPeriod"/>.</summary>
    public static bool IsValid(WeeklyRewardClaimAttemptLedger? state, int maxEntries)
    {
        if (state is null || state.Entries.IsDefault) return false;
        if (maxEntries < 0 || state.Entries.Length > maxEntries) return false;
        long previousId = 0;
        var seenKeys = new HashSet<(string, string)>();
        foreach (var entry in state.Entries)
        {
            if (entry is null || entry.AttemptId <= previousId || entry.AttemptId <= 0 || entry.SentUnixMs < 0
                || string.IsNullOrWhiteSpace(entry.WeekKey) || string.IsNullOrWhiteSpace(entry.ClaimKey)
                || entry.Family is < WeeklyRewardClaimFamily.WeeklyActivity or > WeeklyRewardClaimFamily.RoadNode
                || entry.Phase is < WeeklyRewardClaimAttemptPhase.Reserved or > WeeklyRewardClaimAttemptPhase.Rejected
                || (entry.Phase == WeeklyRewardClaimAttemptPhase.Rejected
                    ? entry.Rejection is < (int)WeeklyRewardClaimRejectionCategory.ServerRejected or > (int)WeeklyRewardClaimRejectionCategory.GuardBlocked
                    : entry.Rejection != NoRejection)) return false;
            if (!seenKeys.Add((entry.WeekKey, entry.ClaimKey))) return false;
            previousId = entry.AttemptId;
        }
        return true;
    }

    public static WeeklyRewardClaimAttemptTransition Reserve(WeeklyRewardClaimAttemptLedger? state, long attemptId, string weekKey, WeeklyRewardClaimFamily family, string claimKey, long sentUnixMs)
    {
        if (!IsValid(state)) return Rejected(state, "weekly-reward-claim-attempt-state-invalid");
        if (attemptId <= 0 || string.IsNullOrWhiteSpace(weekKey) || string.IsNullOrWhiteSpace(claimKey) || sentUnixMs < 0
            || family is < WeeklyRewardClaimFamily.WeeklyActivity or > WeeklyRewardClaimFamily.RoadNode)
            return Rejected(state, "weekly-reward-claim-attempt-input-invalid");
        if (state!.Entries.Any(e => e.AttemptId == attemptId)) return Rejected(state, "weekly-reward-claim-attempt-id-already-recorded");
        if (state.Entries.Length > 0 && attemptId <= state.Entries[^1].AttemptId) return Rejected(state, "weekly-reward-claim-attempt-id-not-increasing");
        if (state.Entries.Any(e => e.WeekKey == weekKey && e.ClaimKey == claimKey))
            return Rejected(state, "weekly-reward-claim-attempt-claim-week-already-attempted");
        if (state.Entries.Length >= MaxKeptAttempts)
            return Rejected(state, "weekly-reward-claim-attempt-ledger-full");
        var entries = state.Entries.Add(new(attemptId, weekKey, family, claimKey, sentUnixMs, WeeklyRewardClaimAttemptPhase.Reserved, NoRejection));
        var next = new WeeklyRewardClaimAttemptLedger(entries);
        if (!IsValid(next)) return Rejected(state, "weekly-reward-claim-attempt-state-invalid");
        return new(true, "weekly-reward-claim-attempt-reserved", next);
    }

    public static WeeklyRewardClaimAttemptTransition MarkPending(WeeklyRewardClaimAttemptLedger? state, long attemptId)
    {
        if (!IsValid(state)) return Rejected(state, "weekly-reward-claim-attempt-state-invalid");
        if (attemptId <= 0) return Rejected(state, "weekly-reward-claim-attempt-input-invalid");
        var i = Find(state!, attemptId); if (i < 0) return Rejected(state, "weekly-reward-claim-attempt-not-found");
        if (state!.Entries[i].Phase != WeeklyRewardClaimAttemptPhase.Reserved) return Rejected(state, "weekly-reward-claim-attempt-not-reserved");
        return new(true, "weekly-reward-claim-attempt-marked-pending", state with { Entries = state.Entries.SetItem(i, state.Entries[i] with { Phase = WeeklyRewardClaimAttemptPhase.Pending }) });
    }

    public static WeeklyRewardClaimAttemptTransition MarkConfirmed(WeeklyRewardClaimAttemptLedger? state, long attemptId)
    {
        if (!IsValid(state)) return Rejected(state, "weekly-reward-claim-attempt-state-invalid");
        if (attemptId <= 0) return Rejected(state, "weekly-reward-claim-attempt-input-invalid");
        var i = Find(state!, attemptId); if (i < 0) return Rejected(state, "weekly-reward-claim-attempt-not-found");
        if (state!.Entries[i].Phase != WeeklyRewardClaimAttemptPhase.Pending) return Rejected(state, "weekly-reward-claim-attempt-not-pending");
        return new(true, "weekly-reward-claim-attempt-marked-confirmed", state with { Entries = state.Entries.SetItem(i, state.Entries[i] with { Phase = WeeklyRewardClaimAttemptPhase.Confirmed }) });
    }

    public static WeeklyRewardClaimAttemptTransition MarkLockedUnknown(WeeklyRewardClaimAttemptLedger? state, long attemptId)
    {
        if (!IsValid(state)) return Rejected(state, "weekly-reward-claim-attempt-state-invalid");
        if (attemptId <= 0) return Rejected(state, "weekly-reward-claim-attempt-input-invalid");
        var i = Find(state!, attemptId); if (i < 0) return Rejected(state, "weekly-reward-claim-attempt-not-found");
        if (state!.Entries[i].Phase != WeeklyRewardClaimAttemptPhase.Pending) return Rejected(state, "weekly-reward-claim-attempt-not-pending");
        return new(true, "weekly-reward-claim-attempt-marked-locked-unknown", state with { Entries = state.Entries.SetItem(i, state.Entries[i] with { Phase = WeeklyRewardClaimAttemptPhase.LockedUnknown }) });
    }

    public static WeeklyRewardClaimAttemptTransition MarkRejected(WeeklyRewardClaimAttemptLedger? state, long attemptId, WeeklyRewardClaimRejectionCategory category)
    {
        if (!IsValid(state)) return Rejected(state, "weekly-reward-claim-attempt-state-invalid");
        if (attemptId <= 0 || category is < WeeklyRewardClaimRejectionCategory.ServerRejected or > WeeklyRewardClaimRejectionCategory.GuardBlocked)
            return Rejected(state, "weekly-reward-claim-attempt-input-invalid");
        var i = Find(state!, attemptId); if (i < 0) return Rejected(state, "weekly-reward-claim-attempt-not-found");
        if (state!.Entries[i].Phase != WeeklyRewardClaimAttemptPhase.Pending) return Rejected(state, "weekly-reward-claim-attempt-not-pending");
        return new(true, "weekly-reward-claim-attempt-marked-rejected", state with { Entries = state.Entries.SetItem(i, state.Entries[i] with { Phase = WeeklyRewardClaimAttemptPhase.Rejected, Rejection = (int)category }) });
    }

    /// <summary>A period (week) key is usable as an archive shard key only when it is a
    /// non-empty opaque string of 1..64 UTF-8 bytes. No date or week-number inference is made.</summary>
    public static bool IsValidPeriodKey(string? periodKey)
    {
        if (string.IsNullOrEmpty(periodKey)) return false;
        for (var i = 0; i < periodKey.Length; i++)
        {
            if (char.IsHighSurrogate(periodKey[i]))
            {
                if (i + 1 >= periodKey.Length || !char.IsLowSurrogate(periodKey[i + 1])) return false;
                i++;
            }
            else if (char.IsLowSurrogate(periodKey[i])) return false;
        }
        return StrictUtf8.GetByteCount(periodKey) is >= 1 and <= 64;
    }

    /// <summary>Validates a caller-declared set of closed period keys. The set must be
    /// non-null and every entry must be a valid period key; duplicates are tolerated.</summary>
    public static bool TryValidateClosedPeriodKeys(IReadOnlyCollection<string>? closedPeriodKeys, out HashSet<string> closed)
    {
        closed = new HashSet<string>(StringComparer.Ordinal);
        if (closedPeriodKeys is null) return false;
        foreach (var key in closedPeriodKeys)
        {
            if (!IsValidPeriodKey(key)) return false;
            closed.Add(key);
        }
        return true;
    }

    /// <summary>Splits a live ledger into entries kept live and entries archivable under an
    /// explicit caller-declared set of closed week keys. Only Confirmed or Rejected entries
    /// whose WeekKey is declared closed are archivable; Reserved, Pending and LockedUnknown
    /// entries, and entries in undeclared weeks, always stay live.</summary>
    public static bool TryPartition(WeeklyRewardClaimAttemptLedger? state, IReadOnlyCollection<string>? closedWeekKeys,
        out WeeklyRewardClaimAttemptLedger? kept, out WeeklyRewardClaimAttemptLedger? archivable)
    {
        kept = null; archivable = null;
        if (!IsValid(state) || !TryValidateClosedPeriodKeys(closedWeekKeys, out var closed)) return false;
        var keptEntries = ImmutableArray.CreateBuilder<WeeklyRewardClaimAttemptEntry>();
        var archivableEntries = ImmutableArray.CreateBuilder<WeeklyRewardClaimAttemptEntry>();
        foreach (var entry in state!.Entries)
        {
            if ((entry.Phase == WeeklyRewardClaimAttemptPhase.Confirmed
                    || entry.Phase == WeeklyRewardClaimAttemptPhase.Rejected) && closed.Contains(entry.WeekKey))
                archivableEntries.Add(entry);
            else
                keptEntries.Add(entry);
        }
        kept = new WeeklyRewardClaimAttemptLedger(keptEntries.ToImmutable());
        archivable = new WeeklyRewardClaimAttemptLedger(archivableEntries.ToImmutable());
        return true;
    }

    public static bool TryMergeArchive(WeeklyRewardClaimAttemptLedger? archive, IReadOnlyList<WeeklyRewardClaimAttemptEntry>? incoming, out WeeklyRewardClaimAttemptLedger? merged)
        => TryMergeArchive(archive, incoming, MaxArchivedAttemptsPerPeriod, out merged);

    /// <summary>Merges incoming entries into one per-week archive shard. The shard and the
    /// result hold Confirmed or Rejected entries of a single WeekKey only, with rejection
    /// categories valid, AttemptIds globally unique and strictly increasing after sorting,
    /// and (WeekKey, ClaimKey) keys unique. A completely identical entry is an idempotent
    /// retry and is skipped; any conflict, duplicate key, non-terminal entry, mixed
    /// WeekKey or overflow of <paramref name="maxEntries"/> is rejected.</summary>
    public static bool TryMergeArchive(WeeklyRewardClaimAttemptLedger? archive, IReadOnlyList<WeeklyRewardClaimAttemptEntry>? incoming, int maxEntries, out WeeklyRewardClaimAttemptLedger? merged)
    {
        merged = null;
        if (!IsValid(archive, maxEntries) || incoming is null || maxEntries < 0) return false;
        string? shardWeekKey = null;
        var byAttemptId = new Dictionary<long, WeeklyRewardClaimAttemptEntry>();
        var keys = new HashSet<(string, string)>();
        foreach (var entry in archive!.Entries)
        {
            if (!IsTerminal(entry)) return false;
            shardWeekKey ??= entry.WeekKey;
            if (shardWeekKey != entry.WeekKey) return false;
            if (!byAttemptId.TryAdd(entry.AttemptId, entry) || !keys.Add((entry.WeekKey, entry.ClaimKey))) return false;
        }
        foreach (var entry in incoming)
        {
            if (!IsTerminal(entry)) return false;
            shardWeekKey ??= entry.WeekKey;
            if (shardWeekKey != entry.WeekKey) return false;
            if (byAttemptId.TryGetValue(entry.AttemptId, out var existing))
            {
                if (!existing.Equals(entry)) return false;
                continue;
            }
            if (!keys.Add((entry.WeekKey, entry.ClaimKey))) return false;
            byAttemptId.Add(entry.AttemptId, entry);
        }
        if (byAttemptId.Count > maxEntries) return false;
        var entries = byAttemptId.Values.OrderBy(e => e.AttemptId).ToImmutableArray();
        var candidate = new WeeklyRewardClaimAttemptLedger(entries);
        if (!IsValid(candidate, maxEntries)) return false;
        merged = candidate;
        return true;
    }

    private static bool IsTerminal(WeeklyRewardClaimAttemptEntry? entry)
    {
        if (entry is null || entry.AttemptId <= 0 || entry.SentUnixMs < 0
            || string.IsNullOrWhiteSpace(entry.WeekKey) || string.IsNullOrWhiteSpace(entry.ClaimKey)
            || entry.Family is < WeeklyRewardClaimFamily.WeeklyActivity or > WeeklyRewardClaimFamily.RoadNode) return false;
        return entry.Phase switch
        {
            WeeklyRewardClaimAttemptPhase.Confirmed => entry.Rejection == NoRejection,
            WeeklyRewardClaimAttemptPhase.Rejected => entry.Rejection >= (int)WeeklyRewardClaimRejectionCategory.ServerRejected
                && entry.Rejection <= (int)WeeklyRewardClaimRejectionCategory.GuardBlocked,
            _ => false,
        };
    }

    /// <summary>Claim keys attempted in a week, feeding the one-attempt-per-(week, claim) gate.</summary>
    public static IReadOnlyList<string> AttemptedClaimKeysForWeek(WeeklyRewardClaimAttemptLedger? state, string weekKey)
    {
        if (!IsValid(state) || string.IsNullOrWhiteSpace(weekKey)) return Array.Empty<string>();
        return state!.Entries.Where(e => e.WeekKey == weekKey).Select(e => e.ClaimKey).Distinct().OrderBy(k => k, StringComparer.Ordinal).ToArray();
    }

    /// <summary>Claim keys locked by an unknown result in a week; never re-claimed that week.</summary>
    public static IReadOnlyList<string> LockedClaimKeysForWeek(WeeklyRewardClaimAttemptLedger? state, string weekKey)
    {
        if (!IsValid(state) || string.IsNullOrWhiteSpace(weekKey)) return Array.Empty<string>();
        return state!.Entries.Where(e => e.WeekKey == weekKey && e.Phase == WeeklyRewardClaimAttemptPhase.LockedUnknown).Select(e => e.ClaimKey).Distinct().OrderBy(k => k, StringComparer.Ordinal).ToArray();
    }

    private static int Find(WeeklyRewardClaimAttemptLedger state, long attemptId)
    {
        for (var i = 0; i < state.Entries.Length; i++) if (state.Entries[i].AttemptId == attemptId) return i;
        return -1;
    }

    private static WeeklyRewardClaimAttemptTransition Rejected(WeeklyRewardClaimAttemptLedger? state, string reason) =>
        new(false, reason, IsValid(state) ? state! : WeeklyRewardClaimAttemptLedger.Empty);
}
