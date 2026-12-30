using MyGardenWorld.Rules.FlowerRack;

namespace MyGardenWorld.Game.FlowerRack;

public static class FlowerArtFirstShareArchiveCoordinator
{
    public enum ArchiveOutcome
    {
        Archived = 0,
        NoArchivableEntries = 1,
        Unavailable = 2,
    }

    public static ArchiveOutcome Archive(IFlowerArtFirstShareStore live, Func<string, IFlowerArtFirstShareStore> archiveByMonth, string? currentDayKey)
    {
        if (live is null || archiveByMonth is null || !FlowerArtFirstShareRules.IsValidDayKey(currentDayKey))
            return ArchiveOutcome.Unavailable;
        try
        {
            using var liveLease = Acquire(live);
            if (liveLease is null) return ArchiveOutcome.Unavailable;
            var liveRead = Read(live);
            if (liveRead is null || liveRead.Status == FlowerArtFirstShareFileStatus.Invalid) return ArchiveOutcome.Unavailable;
            if (!FlowerArtFirstShareRules.TryPartition(liveRead.Ledger ?? FlowerArtFirstShareLedger.Empty, currentDayKey, out var kept, out var archivable))
                return ArchiveOutcome.Unavailable;
            if (archivable is null || archivable.Entries.Length == 0) return ArchiveOutcome.NoArchivableEntries;

            var byMonth = new SortedDictionary<string, List<FlowerArtFirstShareEntry>>(StringComparer.Ordinal);
            foreach (var entry in archivable.Entries)
            {
                var monthKey = entry.DayKey[..7];
                if (!byMonth.TryGetValue(monthKey, out var list)) byMonth[monthKey] = list = new List<FlowerArtFirstShareEntry>();
                list.Add(entry);
            }

            var shardLeases = new List<IDisposable>();
            try
            {
                var shards = new List<(string MonthKey, IFlowerArtFirstShareStore Store)>();
                foreach (var monthKey in byMonth.Keys)
                {
                    var shard = archiveByMonth(monthKey);
                    if (shard is null) return ArchiveOutcome.Unavailable;
                    var lease = Acquire(shard);
                    if (lease is null) return ArchiveOutcome.Unavailable;
                    shardLeases.Add(lease);
                    shards.Add((monthKey, shard));
                }

                var mergedByMonth = new Dictionary<string, FlowerArtFirstShareLedger>(StringComparer.Ordinal);
                foreach (var (monthKey, shard) in shards)
                {
                    var shardRead = Read(shard);
                    if (shardRead is null || shardRead.Status == FlowerArtFirstShareFileStatus.Invalid) return ArchiveOutcome.Unavailable;
                    if (!FlowerArtFirstShareRules.TryMergeArchive(shardRead.Ledger ?? FlowerArtFirstShareLedger.Empty, byMonth[monthKey],
                            FlowerArtFirstShareRules.MaxArchivedAttemptsPerMonth, out var merged) || merged is null)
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

    private static IDisposable? Acquire(IFlowerArtFirstShareStore store)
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

    private static FlowerArtFirstShareFileRead? Read(IFlowerArtFirstShareStore store)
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

    private static bool TryWriteVerified(IFlowerArtFirstShareStore store, FlowerArtFirstShareLedger state)
    {
        try
        {
            store.Write(state);
            var read = store.Read();
            return read.Status == FlowerArtFirstShareFileStatus.Valid && read.Ledger is not null && read.Ledger.Entries.SequenceEqual(state.Entries);
        }
        catch (Exception ex) when (IsExpectedStoreException(ex))
        { return false; }
    }
}
