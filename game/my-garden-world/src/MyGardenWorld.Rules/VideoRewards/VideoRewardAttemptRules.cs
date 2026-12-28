using System.Collections.Immutable;

namespace MyGardenWorld.Rules.VideoRewards;

public enum VideoRewardAttemptPhase
{
    Reserved = 0,
    Pending = 1,
    Confirmed = 2,
    Rejected = 3,
}

public sealed record VideoRewardAttemptEntry(long AttemptId, string DayKey, int ShareId, long SentUnixMs, VideoRewardAttemptPhase Phase, int Rejection);

/// <summary>Content equality for the immutable ordered video-reward attempt ledger.</summary>
public sealed record VideoRewardAttemptLedger(ImmutableArray<VideoRewardAttemptEntry> Entries)
{
    public static readonly VideoRewardAttemptLedger Empty = new(ImmutableArray<VideoRewardAttemptEntry>.Empty);

    public bool Equals(VideoRewardAttemptLedger? other)
    {
        if (other is null) return false;
        if (Entries.IsDefault || other.Entries.IsDefault) return Entries.IsDefault && other.Entries.IsDefault;
        if (Entries.Length != other.Entries.Length) return false;
        for (var i = 0; i < Entries.Length; i++)
        {
            var a = Entries[i]; var b = other.Entries[i];
            if (a is null || b is null || a.AttemptId != b.AttemptId || a.DayKey != b.DayKey
                || a.ShareId != b.ShareId || a.SentUnixMs != b.SentUnixMs || a.Phase != b.Phase || a.Rejection != b.Rejection) return false;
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
                hash.Add(entry.AttemptId); hash.Add(entry.DayKey); hash.Add(entry.ShareId);
                hash.Add(entry.SentUnixMs); hash.Add(entry.Phase); hash.Add(entry.Rejection);
            }
        }
        return hash.ToHashCode();
    }
}

public sealed record VideoRewardAttemptTransition(bool Accepted, string Reason, VideoRewardAttemptLedger State);

/// <summary>
/// Pure default-off video-reward attempt lifecycle (V04/V05/V07). An attempt is reserved before any
/// future dispatch decision, then pending until an authoritative outcome is declared; a response alone
/// never confirms. Per (day, shareId) non-rejected attempts are capped at the catalog daily limit.
/// MAX_KEPT_ATTEMPTS=500 bounds storage only. Pure only: no request, no ad bypass, no dispatch.
/// </summary>
public static class VideoRewardAttemptRules
{
    public const int MaxKeptAttempts = 500;
    public const int NoRejection = -1;

    public static bool IsValid(VideoRewardAttemptLedger? state)
    {
        if (state is null || state.Entries.IsDefault) return false;
        if (state.Entries.Length > MaxKeptAttempts) return false;
        long previousId = 0;
        var dailyCounts = new Dictionary<(string, int), int>();
        foreach (var entry in state.Entries)
        {
            if (entry is null || entry.AttemptId <= previousId || entry.AttemptId <= 0 || entry.SentUnixMs < 0
                || string.IsNullOrWhiteSpace(entry.DayKey)
                || !VideoRewardCatalogRules.Entries.Any(e => e.ShareId == entry.ShareId)
                || entry.Phase is < VideoRewardAttemptPhase.Reserved or > VideoRewardAttemptPhase.Rejected
                || (entry.Phase == VideoRewardAttemptPhase.Rejected
                    ? entry.Rejection is < (int)VideoRejectionCategory.AlreadyClaimed or > (int)VideoRejectionCategory.Unknown
                    : entry.Rejection != NoRejection)) return false;
            if (entry.Phase != VideoRewardAttemptPhase.Rejected)
            {
                var dayShareKey = (entry.DayKey, entry.ShareId);
                var count = dailyCounts.TryGetValue(dayShareKey, out var existing) ? existing + 1 : 1;
                if (count > (VideoRewardCatalogRules.Entries.FirstOrDefault(e => e.ShareId == entry.ShareId)?.DailyLimit ?? 0)) return false;
                dailyCounts[dayShareKey] = count;
            }
            previousId = entry.AttemptId;
        }
        return true;
    }

    public static VideoRewardAttemptTransition Reserve(VideoRewardAttemptLedger? state, long attemptId, string dayKey, int shareId, long sentUnixMs)
    {
        if (!IsValid(state)) return Rejected(state, "video-reward-attempt-state-invalid");
        if (attemptId <= 0 || string.IsNullOrWhiteSpace(dayKey) || sentUnixMs < 0) return Rejected(state, "video-reward-attempt-input-invalid");
        var entry = VideoRewardCatalogRules.Entries.FirstOrDefault(e => e.ShareId == shareId);
        if (entry is null) return Rejected(state, "video-reward-attempt-unknown-entry");
        if (state!.Entries.Any(e => e.AttemptId == attemptId)) return Rejected(state, "video-reward-attempt-id-already-recorded");
        if (state.Entries.Length > 0 && attemptId <= state.Entries[^1].AttemptId) return Rejected(state, "video-reward-attempt-id-not-increasing");
        if (state.Entries.Count(e => e.DayKey == dayKey && e.ShareId == shareId && e.Phase != VideoRewardAttemptPhase.Rejected) >= entry.DailyLimit)
            return Rejected(state, "video-reward-attempt-daily-limit");
        if (state.Entries.Length >= MaxKeptAttempts)
            return Rejected(state, "video-reward-attempt-ledger-full");
        var entries = state.Entries.Add(new(attemptId, dayKey, shareId, sentUnixMs, VideoRewardAttemptPhase.Reserved, NoRejection))
            .Sort((a, b) => a.AttemptId.CompareTo(b.AttemptId));
        var next = state with { Entries = entries };
        if (!IsValid(next)) return Rejected(state, "video-reward-attempt-state-invalid");
        return new(true, "video-reward-attempt-reserved", next);
    }

    public static VideoRewardAttemptTransition MarkPending(VideoRewardAttemptLedger? state, long attemptId)
    {
        if (!IsValid(state)) return Rejected(state, "video-reward-attempt-state-invalid");
        if (attemptId <= 0) return Rejected(state, "video-reward-attempt-input-invalid");
        var i = Find(state!, attemptId); if (i < 0) return Rejected(state, "video-reward-attempt-not-found");
        if (state!.Entries[i].Phase != VideoRewardAttemptPhase.Reserved) return Rejected(state, "video-reward-attempt-not-reserved");
        return new(true, "video-reward-attempt-marked-pending", state with { Entries = state.Entries.SetItem(i, state.Entries[i] with { Phase = VideoRewardAttemptPhase.Pending }) });
    }

    public static VideoRewardAttemptTransition MarkConfirmed(VideoRewardAttemptLedger? state, long attemptId)
    {
        if (!IsValid(state)) return Rejected(state, "video-reward-attempt-state-invalid");
        if (attemptId <= 0) return Rejected(state, "video-reward-attempt-input-invalid");
        var i = Find(state!, attemptId); if (i < 0) return Rejected(state, "video-reward-attempt-not-found");
        if (state!.Entries[i].Phase != VideoRewardAttemptPhase.Pending) return Rejected(state, "video-reward-attempt-not-pending");
        return new(true, "video-reward-attempt-marked-confirmed", state with { Entries = state.Entries.SetItem(i, state.Entries[i] with { Phase = VideoRewardAttemptPhase.Confirmed }) });
    }

    public static VideoRewardAttemptTransition MarkRejected(VideoRewardAttemptLedger? state, long attemptId, VideoRejectionCategory category)
    {
        if (!IsValid(state)) return Rejected(state, "video-reward-attempt-state-invalid");
        if (attemptId <= 0 || category is < VideoRejectionCategory.AlreadyClaimed or > VideoRejectionCategory.Unknown)
            return Rejected(state, "video-reward-attempt-input-invalid");
        var i = Find(state!, attemptId); if (i < 0) return Rejected(state, "video-reward-attempt-not-found");
        if (state!.Entries[i].Phase != VideoRewardAttemptPhase.Pending) return Rejected(state, "video-reward-attempt-not-pending");
        return new(true, "video-reward-attempt-marked-rejected", state with { Entries = state.Entries.SetItem(i, state.Entries[i] with { Phase = VideoRewardAttemptPhase.Rejected, Rejection = (int)category }) });
    }

    public static int ConfirmedCount(VideoRewardAttemptLedger? state, string dayKey, int shareId)
    {
        if (!IsValid(state) || string.IsNullOrWhiteSpace(dayKey)) return 0;
        return state!.Entries.Count(e => e.DayKey == dayKey && e.ShareId == shareId && e.Phase == VideoRewardAttemptPhase.Confirmed);
    }

    public static long? LastSentUnixMs(VideoRewardAttemptLedger? state, int shareId)
    {
        if (!IsValid(state)) return null;
        long? latest = null;
        foreach (var entry in state!.Entries)
            if (entry.ShareId == shareId && (latest is null || entry.SentUnixMs > latest.Value)) latest = entry.SentUnixMs;
        return latest;
    }

    private static int Find(VideoRewardAttemptLedger state, long attemptId)
    {
        for (var i = 0; i < state.Entries.Length; i++) if (state.Entries[i].AttemptId == attemptId) return i;
        return -1;
    }

    private static VideoRewardAttemptTransition Rejected(VideoRewardAttemptLedger? state, string reason) =>
        new(false, reason, IsValid(state) ? state! : VideoRewardAttemptLedger.Empty);
}
