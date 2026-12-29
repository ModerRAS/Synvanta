using MyGardenWorld.Rules.FlowerRack;

namespace MyGardenWorld.Game.FlowerRack;

/// <summary>Explicit monthly archive coordinator for the flower-rack gold-collect attempt ledger.
/// Archivable entries (Confirmed/Rejected strictly before the current day) are merged into one
/// monthly shard per yyyy-MM, each capped at MaxArchivedAttemptsPerMonth. Lock order is always
/// live first, then shards in ascending month-key order; leases are released in reverse order.
/// All shards are preflighted (read, validity and capacity) before any write; a missing shard is
/// treated as an empty ledger. Shards are written and read back before the trimmed live ledger is
/// written; any write or read-back failure leaves the live ledger untouched (a shard may already
/// hold the entry, making a retry idempotent). Never sends a request.</summary>
public static class FlowerRackGoldCollectAttemptArchiveCoordinator
{
    public enum ArchiveOutcome
    {
        Archived = 0,
        NoArchivableEntries = 1,
        Unavailable = 2,
    }

    public static ArchiveOutcome Archive(IFlowerRackGoldCollectAttemptStore live,
        IFlowerRackGoldCollectAttemptArchiveResolver archives, string? currentDayKey)
    {
        if (archives is null) return ArchiveOutcome.Unavailable;
        return Archive(live, archives.ForMonth, currentDayKey);
    }

    public static ArchiveOutcome Archive(IFlowerRackGoldCollectAttemptStore live,
        Func<string, IFlowerRackGoldCollectAttemptStore> resolveShard, string? currentDayKey)
    {
        if (live is null || resolveShard is null) return ArchiveOutcome.Unavailable;
        if (!FlowerRackGoldCollectAttemptRules.TryParseDayKey(currentDayKey, out _)) return ArchiveOutcome.Unavailable;

        var liveLease = Acquire(live);
        if (liveLease is null) return ArchiveOutcome.Unavailable;
        var shardLeases = new List<IDisposable>();
        try
        {
            var liveRead = Read(live);
            if (liveRead is null || liveRead.Status == FlowerRackGoldCollectAttemptFileStatus.Invalid)
                return ArchiveOutcome.Unavailable;
            var current = liveRead.Status == FlowerRackGoldCollectAttemptFileStatus.Valid
                ? liveRead.Ledger! : FlowerRackGoldCollectAttemptLedger.Empty;
            if (!FlowerRackGoldCollectAttemptRules.TryPartitionArchivable(current, currentDayKey, out var byMonth, out var remaining))
                return ArchiveOutcome.Unavailable;
            if (byMonth.Count == 0) return ArchiveOutcome.NoArchivableEntries;

            var monthKeys = byMonth.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray();
            var shards = new List<(string MonthKey, IFlowerRackGoldCollectAttemptStore Store, FlowerRackGoldCollectAttemptLedger Merged)>();
            foreach (var monthKey in monthKeys)
            {
                var shard = Resolve(resolveShard, monthKey);
                if (shard is null) return ArchiveOutcome.Unavailable;
                var lease = Acquire(shard);
                if (lease is null) return ArchiveOutcome.Unavailable;
                shardLeases.Add(lease);
                var shardRead = Read(shard);
                if (shardRead is null || shardRead.Status == FlowerRackGoldCollectAttemptFileStatus.Invalid)
                    return ArchiveOutcome.Unavailable;
                var existing = shardRead.Status == FlowerRackGoldCollectAttemptFileStatus.Valid
                    ? shardRead.Ledger : FlowerRackGoldCollectAttemptLedger.Empty;
                if (existing is null || !FlowerRackGoldCollectAttemptRules.IsValid(existing)
                    || existing.Entries.Length > FlowerRackGoldCollectAttemptRules.MaxArchivedAttemptsPerMonth)
                    return ArchiveOutcome.Unavailable;
                if (!FlowerRackGoldCollectAttemptRules.TryMergeArchive(existing, byMonth[monthKey], out var merged))
                    return ArchiveOutcome.Unavailable;
                shards.Add((monthKey, shard, merged));
            }

            foreach (var (_, shard, merged) in shards)
            {
                if (!TryWriteAndVerify(shard, merged)) return ArchiveOutcome.Unavailable;
            }
            if (!TryWriteAndVerify(live, remaining)) return ArchiveOutcome.Unavailable;
            return ArchiveOutcome.Archived;
        }
        catch (Exception ex) when (IsExpectedStoreException(ex))
        {
            return ArchiveOutcome.Unavailable;
        }
        finally
        {
            for (var i = shardLeases.Count - 1; i >= 0; i--) shardLeases[i].Dispose();
            liveLease.Dispose();
        }
    }

    private static bool IsExpectedStoreException(Exception ex)
        => ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException;

    private static IDisposable? Acquire(IFlowerRackGoldCollectAttemptStore store)
    {
        try { return store.TryAcquireExclusiveLease(out _); }
        catch (Exception ex) when (IsExpectedStoreException(ex)) { return null; }
    }

    private static IFlowerRackGoldCollectAttemptStore? Resolve(Func<string, IFlowerRackGoldCollectAttemptStore> resolveShard, string monthKey)
    {
        try { return resolveShard(monthKey); }
        catch (Exception ex) when (IsExpectedStoreException(ex)) { return null; }
    }

    private static FlowerRackGoldCollectAttemptFileRead? Read(IFlowerRackGoldCollectAttemptStore store)
    {
        try { return store.Read(); }
        catch (Exception ex) when (IsExpectedStoreException(ex)) { return null; }
    }

    private static bool TryWriteAndVerify(IFlowerRackGoldCollectAttemptStore store, FlowerRackGoldCollectAttemptLedger state)
    {
        try
        {
            store.Write(state);
            var read = store.Read();
            return read.Status == FlowerRackGoldCollectAttemptFileStatus.Valid && read.Ledger is not null && read.Ledger.Equals(state);
        }
        catch (Exception ex) when (IsExpectedStoreException(ex)) { return false; }
    }
}
