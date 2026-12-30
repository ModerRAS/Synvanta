using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.VideoRewards;

namespace MyGardenWorld.Game.VideoRewards;

/// <summary>
/// Explicit local entry point for video-reward attempts. Never called
/// automatically: callers invoke <see cref="Archive"/> or
/// <see cref="ReserveNext"/> directly. ReserveNext holds the live lease and
/// every known monthly shard lease (ascending month order) for the whole
/// operation and releases shard leases in reverse order before the live lease.
/// </summary>
public sealed class VideoRewardAttemptLocalEntry
{
    private readonly IVideoRewardAttemptStore _liveStore;
    private readonly IVideoRewardAttemptArchiveResolver _archiveResolver;

    public VideoRewardAttemptLocalEntry(IVideoRewardAttemptStore liveStore, IVideoRewardAttemptArchiveResolver archiveResolver)
    {
        _liveStore = liveStore ?? throw new ArgumentNullException(nameof(liveStore));
        _archiveResolver = archiveResolver ?? throw new ArgumentNullException(nameof(archiveResolver));
    }

    public VideoRewardAttemptArchiveCoordinator.ArchiveOutcome Archive(string currentDayKey) =>
        VideoRewardAttemptArchiveCoordinator.Archive(_liveStore, _archiveResolver, currentDayKey);

    public enum ReserveOutcome
    {
        Reserved,
        Unavailable,
        AlreadyRecorded,
        IdNotIncreasing,
    }

    public ReserveOutcome ReserveNext(string dayKey, int shareId, long sentUnixMs, out long attemptId)
    {
        attemptId = 0;
        var shardLeases = new List<ILedgerLease>();
        ILedgerLease? liveLease = null;
        try
        {
            if (_liveStore.TryAcquireExclusiveLease(out _) is not { } lease) return ReserveOutcome.Unavailable;
            liveLease = lease;
            var liveRead = _liveStore.Read();
            if (liveRead.Status == VideoRewardAttemptFileStatus.Invalid) return ReserveOutcome.Unavailable;
            var liveLedger = liveRead.Status == VideoRewardAttemptFileStatus.Missing ? VideoRewardAttemptLedger.Empty : liveRead.Ledger;
            if (liveLedger is null || !VideoRewardAttemptRules.IsValid(liveLedger)) return ReserveOutcome.Unavailable;
            long? maxAttemptId = null;
            foreach (var entry in liveLedger.Entries) maxAttemptId = entry.AttemptId;

            var monthKeys = _archiveResolver.KnownMonthKeys();
            if (monthKeys is null) return ReserveOutcome.Unavailable;
            var shardConfirmed = 0;
            foreach (var monthKey in monthKeys.OrderBy(k => k, StringComparer.Ordinal))
            {
                var shard = _archiveResolver.ForMonth(monthKey);
                if (shard is null) return ReserveOutcome.Unavailable;
                if (shard.TryAcquireExclusiveLease(out _) is not { } shardLease) return ReserveOutcome.Unavailable;
                shardLeases.Add(shardLease);
                var shardRead = shard.Read();
                if (shardRead.Status == VideoRewardAttemptFileStatus.Invalid
                    || (shardRead.Status == VideoRewardAttemptFileStatus.Valid && shardRead.Ledger is null)) return ReserveOutcome.Unavailable;
                if (shardRead.Ledger is null) continue;
                if (!VideoRewardAttemptRules.IsValid(shardRead.Ledger, VideoRewardAttemptRules.MaxArchivedAttemptsPerMonth)) return ReserveOutcome.Unavailable;
                if (shardRead.Ledger.Entries.Any(e => e.Phase is not (VideoRewardAttemptPhase.Confirmed or VideoRewardAttemptPhase.Rejected))) return ReserveOutcome.Unavailable;
                foreach (var entry in shardRead.Ledger.Entries)
                {
                    if (entry.AttemptId > (maxAttemptId ?? 0)) maxAttemptId = entry.AttemptId;
                    if (entry.DayKey == dayKey && entry.ShareId == shareId && entry.Phase == VideoRewardAttemptPhase.Confirmed) shardConfirmed++;
                }
            }

            var catalogEntry = VideoRewardCatalogRules.Entries.FirstOrDefault(e => e.ShareId == shareId);
            if (catalogEntry is null) return ReserveOutcome.Unavailable;
            var liveNonRejected = liveLedger.Entries.Count(e => e.DayKey == dayKey && e.ShareId == shareId && e.Phase != VideoRewardAttemptPhase.Rejected);
            if (liveNonRejected + shardConfirmed >= catalogEntry.DailyLimit) return ReserveOutcome.Unavailable;
            if (maxAttemptId == long.MaxValue) return ReserveOutcome.Unavailable;
            var nextAttemptId = (maxAttemptId ?? 0) + 1;
            var transition = VideoRewardAttemptRules.Reserve(liveLedger, nextAttemptId, dayKey, shareId, sentUnixMs);
            if (!transition.Accepted)
            {
                return transition.Reason switch
                {
                    "video-reward-attempt-id-already-recorded" => ReserveOutcome.AlreadyRecorded,
                    "video-reward-attempt-id-not-increasing" => ReserveOutcome.IdNotIncreasing,
                    _ => ReserveOutcome.Unavailable,
                };
            }
            if (!TryWriteVerified(transition.State!)) return ReserveOutcome.Unavailable;
            attemptId = nextAttemptId;
            return ReserveOutcome.Reserved;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or NotSupportedException)
        {
            return ReserveOutcome.Unavailable;
        }
        finally
        {
            for (var i = shardLeases.Count - 1; i >= 0; i--) shardLeases[i].Dispose();
            liveLease?.Dispose();
        }
    }

    private bool TryWriteVerified(VideoRewardAttemptLedger state)
    {
        try
        {
            _liveStore.Write(state);
            var read = _liveStore.Read();
            return read.Status == VideoRewardAttemptFileStatus.Valid && read.Ledger is not null
                && read.Ledger.Entries.SequenceEqual(state.Entries);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or NotSupportedException)
        {
            return false;
        }
    }
}
