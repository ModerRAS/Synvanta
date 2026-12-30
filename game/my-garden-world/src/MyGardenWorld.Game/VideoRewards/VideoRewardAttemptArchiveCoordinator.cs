using System.Collections.Immutable;
using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.VideoRewards;

namespace MyGardenWorld.Game.VideoRewards;

/// <summary>
/// Archives terminal video-reward attempts older than the current day into
/// monthly shards. Live lease is taken first, then target shard leases in
/// ascending month order. All shards are pre-checked before any write;
/// shard writes are verified before the live ledger is trimmed.
/// </summary>
public static class VideoRewardAttemptArchiveCoordinator
{
    public enum ArchiveOutcome
    {
        Archived,
        NoArchivableEntries,
        Unavailable,
    }

    public static ArchiveOutcome Archive(IVideoRewardAttemptStore liveStore, IVideoRewardAttemptArchiveResolver resolver, string currentDayKey)
    {
        if (liveStore is null || resolver is null || !VideoRewardAttemptRules.IsValidDayKey(currentDayKey)) return ArchiveOutcome.Unavailable;
        var shardLeases = new List<ILedgerLease>();
        ILedgerLease? liveLease = null;
        try
        {
            if (liveStore.TryAcquireExclusiveLease(out _) is not { } lease) return ArchiveOutcome.Unavailable;
            liveLease = lease;
            var liveRead = liveStore.Read();
            if (liveRead.Status == VideoRewardAttemptFileStatus.Invalid
                || (liveRead.Status == VideoRewardAttemptFileStatus.Valid && liveRead.Ledger is null)) return ArchiveOutcome.Unavailable;
            if (!VideoRewardAttemptRules.TryPartition(liveRead.Ledger ?? VideoRewardAttemptLedger.Empty, currentDayKey, out var archivable, out var kept)) return ArchiveOutcome.Unavailable;
            if (archivable.Entries.IsDefaultOrEmpty) return ArchiveOutcome.NoArchivableEntries;

            var byMonth = new SortedDictionary<string, List<VideoRewardAttemptEntry>>(StringComparer.Ordinal);
            foreach (var entry in archivable.Entries)
            {
                var month = entry.DayKey[..7];
                if (!byMonth.TryGetValue(month, out var list)) byMonth[month] = list = new List<VideoRewardAttemptEntry>();
                list.Add(entry);
            }

            var mergedByMonth = new Dictionary<string, VideoRewardAttemptLedger>(StringComparer.Ordinal);
            var shardStores = new Dictionary<string, IVideoRewardAttemptStore>(StringComparer.Ordinal);
            foreach (var month in byMonth.Keys)
            {
                var shard = resolver.ForMonth(month);
                if (shard is null) return ArchiveOutcome.Unavailable;
                if (shard.TryAcquireExclusiveLease(out _) is not { } shardLease) return ArchiveOutcome.Unavailable;
                shardLeases.Add(shardLease);
                var shardRead = shard.Read();
                if (shardRead.Status == VideoRewardAttemptFileStatus.Invalid) return ArchiveOutcome.Unavailable;
                var existing = shardRead.Status == VideoRewardAttemptFileStatus.Missing ? VideoRewardAttemptLedger.Empty : shardRead.Ledger;
                if (existing is null || !VideoRewardAttemptRules.IsValid(existing, VideoRewardAttemptRules.MaxArchivedAttemptsPerMonth)) return ArchiveOutcome.Unavailable;
                if (!VideoRewardAttemptRules.TryMergeArchive(existing, byMonth[month], VideoRewardAttemptRules.MaxArchivedAttemptsPerMonth, out var merged)) return ArchiveOutcome.Unavailable;
                mergedByMonth[month] = merged;
                shardStores[month] = shard;
            }

            foreach (var month in byMonth.Keys)
            {
                if (!WriteAndVerify(shardStores[month], mergedByMonth[month])) return ArchiveOutcome.Unavailable;
            }
            if (!WriteAndVerify(liveStore, kept)) return ArchiveOutcome.Unavailable;
            return ArchiveOutcome.Archived;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or NotSupportedException)
        {
            return ArchiveOutcome.Unavailable;
        }
        finally
        {
            for (var i = shardLeases.Count - 1; i >= 0; i--) shardLeases[i].Dispose();
            liveLease?.Dispose();
        }
    }

    private static bool WriteAndVerify(IVideoRewardAttemptStore store, VideoRewardAttemptLedger state)
    {
        try
        {
            store.Write(state);
            var read = store.Read();
            return read.Status == VideoRewardAttemptFileStatus.Valid && read.Ledger is not null
                && read.Ledger.Entries.SequenceEqual(state.Entries);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or NotSupportedException)
        {
            return false;
        }
    }
}
