using MyGardenWorld.Rules.FlowerRack;

namespace MyGardenWorld.Game.FlowerRack;

/// <summary>
/// Moves terminal Confirmed or Rejected flower-rack sell attempt entries from a previous day out
/// of the live ledger into per-month archive shards. It never sends a request or advances a phase;
/// Reserved, Pending and LockedUnknown entries, and same-day or future terminal entries, stay live.
///
/// Archive entries are sharded by month (the yyyy-MM prefix of the DayKey): each month gets its own
/// archive store via the month-key factory and its own capacity
/// (<see cref="FlowerRackSellAttemptRules.MaxArchivedAttemptsPerMonth"/>), independent of the live
/// ledger cap. The live lease is held for the whole run and shard leases are taken in ascending
/// month-key order before any shard is read or written; every shard is pre-checked (a missing shard
/// is an empty archive) before any write, each shard write is verified by re-reading before the
/// live ledger is trimmed, and any read/write failure reports Unavailable without claiming success.
/// A live write failure after shard writes leaves the entries in both ledgers; the next run
/// re-merges them idempotently instead of losing them. Lease acquisition, reads, writes and
/// re-reads are guarded against the expected store exceptions and report Unavailable; fatal
/// exceptions are not swallowed. Archiving is explicit and default-off: nothing here is invoked
/// automatically.
/// </summary>
public static class FlowerRackSellAttemptArchiveCoordinator
{
    public enum ArchiveOutcome
    {
        Archived = 0,
        NoArchivableEntries = 1,
        Unavailable = 2,
    }

    /// <summary>Archives prior-day Confirmed and Rejected entries into per-month archive shards.
    /// The factory is called once per month present in the archivable entries, in ascending month
    /// order. All shards are pre-checked before any write; a shard that is unreadable, invalid,
    /// over capacity or whose merge fails makes the whole run Unavailable and leaves the live
    /// ledger untouched.</summary>
    public static ArchiveOutcome Archive(IFlowerRackSellAttemptStore live, Func<string, IFlowerRackSellAttemptStore> archiveByMonth, string? currentDayKey)
    {
        if (live is null || archiveByMonth is null || !FlowerRackSellAttemptRules.IsValidDayKey(currentDayKey))
            return ArchiveOutcome.Unavailable;
        try
        {
            using var liveLease = Acquire(live);
            if (liveLease is null) return ArchiveOutcome.Unavailable;
            var liveRead = Read(live);
            if (liveRead is null || liveRead.Status == FlowerRackSellAttemptFileStatus.Invalid) return ArchiveOutcome.Unavailable;
            if (!FlowerRackSellAttemptRules.TryPartition(liveRead.Ledger ?? FlowerRackSellAttemptLedger.Empty, currentDayKey, out var kept, out var archivable))
                return ArchiveOutcome.Unavailable;
            if (archivable is null || archivable.Entries.Length == 0) return ArchiveOutcome.NoArchivableEntries;

            var byMonth = new SortedDictionary<string, List<FlowerRackSellAttemptEntry>>(StringComparer.Ordinal);
            foreach (var entry in archivable.Entries)
            {
                var monthKey = entry.DayKey[..7];
                if (!byMonth.TryGetValue(monthKey, out var list)) byMonth[monthKey] = list = new List<FlowerRackSellAttemptEntry>();
                list.Add(entry);
            }

            var shardLeases = new List<IDisposable>();
            try
            {
                var shards = new List<(string MonthKey, IFlowerRackSellAttemptStore Store)>();
                foreach (var monthKey in byMonth.Keys)
                {
                    var shard = archiveByMonth(monthKey);
                    if (shard is null) return ArchiveOutcome.Unavailable;
                    var lease = Acquire(shard);
                    if (lease is null) return ArchiveOutcome.Unavailable;
                    shardLeases.Add(lease);
                    shards.Add((monthKey, shard));
                }

                var mergedByMonth = new Dictionary<string, FlowerRackSellAttemptLedger>(StringComparer.Ordinal);
                foreach (var (monthKey, shard) in shards)
                {
                    var shardRead = Read(shard);
                    if (shardRead is null || shardRead.Status == FlowerRackSellAttemptFileStatus.Invalid) return ArchiveOutcome.Unavailable;
                    if (!FlowerRackSellAttemptRules.TryMergeArchive(shardRead.Ledger ?? FlowerRackSellAttemptLedger.Empty, byMonth[monthKey],
                            FlowerRackSellAttemptRules.MaxArchivedAttemptsPerMonth, out var merged) || merged is null)
                        return ArchiveOutcome.Unavailable;
                    mergedByMonth[monthKey] = merged;
                }

                foreach (var (monthKey, shard) in shards)
                    if (!TryWriteVerified(shard, mergedByMonth[monthKey])) return ArchiveOutcome.Unavailable;
                return TryWriteVerified(live, kept!) ? ArchiveOutcome.Archived : ArchiveOutcome.Unavailable;
            }
            finally
            {
                for (var i = shardLeases.Count - 1; i >= 0; i--) shardLeases[i].Dispose();
            }
        }
        catch (Exception ex) when (IsExpectedStoreException(ex))
        {
            return ArchiveOutcome.Unavailable;
        }
    }

    private static bool IsExpectedStoreException(Exception ex)
        => ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException;

    private static IDisposable? Acquire(IFlowerRackSellAttemptStore store)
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

    private static FlowerRackSellAttemptFileRead? Read(IFlowerRackSellAttemptStore store)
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

    private static bool TryWriteVerified(IFlowerRackSellAttemptStore store, FlowerRackSellAttemptLedger state)
    {
        try
        {
            store.Write(state);
            var read = store.Read();
            return read.Status == FlowerRackSellAttemptFileStatus.Valid && read.Ledger is not null && read.Ledger.Equals(state);
        }
        catch (Exception ex) when (IsExpectedStoreException(ex))
        { return false; }
    }
}