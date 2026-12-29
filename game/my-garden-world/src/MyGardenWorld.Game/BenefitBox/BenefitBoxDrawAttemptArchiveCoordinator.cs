using System.Globalization;
using MyGardenWorld.Rules.BenefitBox;

namespace MyGardenWorld.Game.BenefitBox;

/// <summary>
/// Moves terminal Confirmed benefit-box draw attempt entries from a previous day out of the live
/// ledger into separate archive ledgers. It never sends a request or advances a phase; it only
/// relocates already-confirmed entries that no longer affect today's decisions. LockedUnknown and
/// Rejected entries are locks and are never archived, and same-day Confirmed entries stay live.
///
/// Archive entries are sharded by month (the yyyy-MM prefix of the DayKey): each month gets its
/// own archive store via the month-key factory and its own capacity
/// (<see cref="BenefitBoxDrawAttemptRules.MaxArchivedAttemptsPerMonth"/>), independent of the live
/// ledger cap. The live lease is held for the whole run and shard leases are taken in month
/// order before any shard is read or written; each shard write is
/// verified by re-reading before the live ledger is trimmed, and any read/write failure reports
/// Unavailable without claiming success. A live write failure after a shard write leaves the
/// entries in both ledgers; the next run re-merges them idempotently instead of losing them.
/// Lease acquisition, reads, writes and re-reads are all guarded against the expected store
/// exceptions (IOException, UnauthorizedAccessException, ArgumentException,
/// InvalidOperationException) and report Unavailable; fatal exceptions are not swallowed.
/// Archiving is explicit and default-off: nothing here is invoked automatically.
/// </summary>
public static class BenefitBoxDrawAttemptArchiveCoordinator
{
    public enum ArchiveOutcome
    {
        Archived = 0,
        NoArchivableEntries = 1,
        Unavailable = 2,
    }

    /// <summary>Legacy single-archive-store archive. Kept for the one-store host registration;
    /// new callers should use the month-sharded overload.</summary>
    public static ArchiveOutcome Archive(IBenefitBoxDrawAttemptStore live, IBenefitBoxDrawAttemptStore archive, string? currentDayKey)
    {
        if (live is null || archive is null) return ArchiveOutcome.Unavailable;
        try
        {
            using var archiveLease = Acquire(archive);
            if (archiveLease is null) return ArchiveOutcome.Unavailable;
            using var liveLease = Acquire(live);
            if (liveLease is null) return ArchiveOutcome.Unavailable;
            var archiveRead = Read(archive);
            if (archiveRead is null || archiveRead.Status == BenefitBoxDrawAttemptFileStatus.Invalid) return ArchiveOutcome.Unavailable;
            var liveRead = Read(live);
            if (liveRead is null || liveRead.Status == BenefitBoxDrawAttemptFileStatus.Invalid) return ArchiveOutcome.Unavailable;
            if (!BenefitBoxDrawAttemptRules.TryPartition(liveRead.Ledger ?? BenefitBoxDrawAttemptLedger.Empty, currentDayKey, out var kept, out var archivable))
                return ArchiveOutcome.Unavailable;
            if (archivable is null || archivable.Entries.Length == 0) return ArchiveOutcome.NoArchivableEntries;
            if (!BenefitBoxDrawAttemptRules.TryMergeArchive(archiveRead.Ledger ?? BenefitBoxDrawAttemptLedger.Empty, archivable.Entries, out var merged) || merged is null)
                return ArchiveOutcome.Unavailable;
            if (!TryWriteVerified(archive, merged)) return ArchiveOutcome.Unavailable;
            return TryWriteVerified(live, kept!) ? ArchiveOutcome.Archived : ArchiveOutcome.Unavailable;
        }
        catch (Exception ex) when (IsExpectedStoreException(ex))
        {
            return ArchiveOutcome.Unavailable;
        }
    }

    /// <summary>Archives prior-day Confirmed entries into per-month archive shards. The factory
    /// is called once per month present in the archivable entries, in ascending month order, and
    /// each shard is merged under its own monthly capacity. A month whose merge fails (for
    /// example because that shard is full) makes the whole run Unavailable and leaves the live
    /// ledger untouched.</summary>
    public static ArchiveOutcome Archive(IBenefitBoxDrawAttemptStore live, Func<string, IBenefitBoxDrawAttemptStore> archiveByMonth, string? currentDayKey)
    {
        if (live is null || archiveByMonth is null || !BenefitBoxDrawAttemptRules.IsValidDayKey(currentDayKey))
            return ArchiveOutcome.Unavailable;
        try
        {
            using var liveLease = Acquire(live);
            if (liveLease is null) return ArchiveOutcome.Unavailable;
            var liveRead = Read(live);
            if (liveRead is null || liveRead.Status == BenefitBoxDrawAttemptFileStatus.Invalid) return ArchiveOutcome.Unavailable;
            if (!BenefitBoxDrawAttemptRules.TryPartition(liveRead.Ledger ?? BenefitBoxDrawAttemptLedger.Empty, currentDayKey, out var kept, out var archivable))
                return ArchiveOutcome.Unavailable;
            if (archivable is null || archivable.Entries.Length == 0) return ArchiveOutcome.NoArchivableEntries;

            var byMonth = new SortedDictionary<string, List<BenefitBoxDrawAttemptEntry>>(StringComparer.Ordinal);
            foreach (var entry in archivable.Entries)
            {
                var monthKey = entry.DayKey[..7];
                if (!byMonth.TryGetValue(monthKey, out var list)) byMonth[monthKey] = list = new List<BenefitBoxDrawAttemptEntry>();
                list.Add(entry);
            }

            var shardLeases = new List<IDisposable>();
            try
            {
                var shards = new List<(string MonthKey, IBenefitBoxDrawAttemptStore Store)>();
                foreach (var monthKey in byMonth.Keys)
                {
                    var shard = archiveByMonth(monthKey);
                    if (shard is null) return ArchiveOutcome.Unavailable;
                    var lease = Acquire(shard);
                    if (lease is null) return ArchiveOutcome.Unavailable;
                    shardLeases.Add(lease);
                    shards.Add((monthKey, shard));
                }

                var mergedByMonth = new Dictionary<string, BenefitBoxDrawAttemptLedger>(StringComparer.Ordinal);
                foreach (var (monthKey, shard) in shards)
                {
                    var shardRead = Read(shard);
                    if (shardRead is null || shardRead.Status == BenefitBoxDrawAttemptFileStatus.Invalid) return ArchiveOutcome.Unavailable;
                    if (!BenefitBoxDrawAttemptRules.TryMergeArchive(shardRead.Ledger ?? BenefitBoxDrawAttemptLedger.Empty, byMonth[monthKey],
                            BenefitBoxDrawAttemptRules.MaxArchivedAttemptsPerMonth, out var merged) || merged is null)
                        return ArchiveOutcome.Unavailable;
                    mergedByMonth[monthKey] = merged;
                }

                foreach (var (monthKey, shard) in shards)
                    if (!TryWriteVerified(shard, mergedByMonth[monthKey])) return ArchiveOutcome.Unavailable;
                return TryWriteVerified(live, kept!) ? ArchiveOutcome.Archived : ArchiveOutcome.Unavailable;
            }
            finally
            {
                foreach (var lease in shardLeases) lease.Dispose();
            }
        }
        catch (Exception ex) when (IsExpectedStoreException(ex))
        {
            return ArchiveOutcome.Unavailable;
        }
    }

    private static bool IsExpectedStoreException(Exception ex)
        => ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException;

    private static IDisposable? Acquire(IBenefitBoxDrawAttemptStore store)
    {
        try
        {
            return store.TryAcquireExclusiveLease(out _);
        }
        catch (Exception ex) when (IsExpectedStoreException(ex))
        {
            return null;
        }
    }

    private static BenefitBoxDrawAttemptFileRead? Read(IBenefitBoxDrawAttemptStore store)
    {
        try
        {
            return store.Read();
        }
        catch (Exception ex) when (IsExpectedStoreException(ex))
        {
            return null;
        }
    }

    private static bool TryWriteVerified(IBenefitBoxDrawAttemptStore store, BenefitBoxDrawAttemptLedger state)
    {
        try
        {
            if (!store.Write(state)) return false;
            var read = store.Read();
            return read.Status == BenefitBoxDrawAttemptFileStatus.Valid && read.Ledger is not null
                && BenefitBoxDrawAttemptCodec.Serialize(read.Ledger) == BenefitBoxDrawAttemptCodec.Serialize(state);
        }
        catch (Exception ex) when (IsExpectedStoreException(ex))
        { return false; }
    }
}
