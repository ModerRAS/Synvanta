using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.MaterialShop;

namespace MyGardenWorld.Game.MaterialShop;

/// <summary>Archives terminal (Confirmed/Rejected) material-shop refresh attempts whose DayKey
/// is strictly before the given current day into per-month shards. Live is leased first, then
/// target shards in ascending month order; all targets are pre-checked before any write,
/// and every shard and the trimmed live ledger are written and read back verified.</summary>
public static class MaterialShopRefreshAttemptArchiveCoordinator
{
    public enum ArchiveOutcome { Archived, NoArchivableEntries, Unavailable }

    public static ArchiveOutcome Archive(IMaterialShopRefreshAttemptStore live, Func<string, IMaterialShopRefreshAttemptStore> archiveByMonth, string? currentDayKey)
    {
        if (live is null || archiveByMonth is null || !MaterialShopRefreshAttemptRules.IsValidDayKey(currentDayKey))
            return ArchiveOutcome.Unavailable;
        ILedgerLease? liveLease = null;
        try
        {
            if (!live.TryAcquireExclusiveLease(out liveLease) || liveLease is null) return ArchiveOutcome.Unavailable;
            using (liveLease)
            {
                var liveStatus = live.TryRead(out var liveLedger);
                if (liveStatus == MaterialShopRefreshAttemptFileStoreReadStatus.Invalid) return ArchiveOutcome.Unavailable;
                if (liveStatus == MaterialShopRefreshAttemptFileStoreReadStatus.Missing) liveLedger = MaterialShopRefreshAttemptLedger.Empty;
                if ((liveStatus != MaterialShopRefreshAttemptFileStoreReadStatus.Ok && liveStatus != MaterialShopRefreshAttemptFileStoreReadStatus.Missing) || !MaterialShopRefreshAttemptRules.IsValid(liveLedger))
                    return ArchiveOutcome.Unavailable;
                if (!MaterialShopRefreshAttemptRules.TryPartition(liveLedger, currentDayKey, out var kept, out var archivable)
                    || kept is null || archivable is null)
                    return ArchiveOutcome.Unavailable;
                if (archivable.Entries.Length == 0) return ArchiveOutcome.NoArchivableEntries;

                var monthKeys = archivable.Entries.Select(e => e.DayKey[..7]).Distinct(StringComparer.Ordinal).OrderBy(k => k, StringComparer.Ordinal).ToArray();
                var acquired = new List<(string MonthKey, IMaterialShopRefreshAttemptStore Store, ILedgerLease Lease)>();
                try
                {
                    foreach (var monthKey in monthKeys)
                    {
                        var shard = archiveByMonth(monthKey);
                        if (shard is null || !shard.TryAcquireExclusiveLease(out var lease) || lease is null) return ArchiveOutcome.Unavailable;
                        acquired.Add((monthKey, shard, lease));
                    }

                    var mergedByMonth = new Dictionary<string, MaterialShopRefreshAttemptLedger>(StringComparer.Ordinal);
                    foreach (var (monthKey, shard, _) in acquired)
                    {
                        var status = shard.TryRead(out var current);
                        if (status == MaterialShopRefreshAttemptFileStoreReadStatus.Invalid) return ArchiveOutcome.Unavailable;
                        if (status == MaterialShopRefreshAttemptFileStoreReadStatus.Missing) current = MaterialShopRefreshAttemptLedger.Empty;
                        if ((status != MaterialShopRefreshAttemptFileStoreReadStatus.Ok && status != MaterialShopRefreshAttemptFileStoreReadStatus.Missing) || !MaterialShopRefreshAttemptRules.IsValid(current, MaterialShopRefreshAttemptRules.MaxArchivedAttemptsPerMonth))
                            return ArchiveOutcome.Unavailable;
                        if (!MaterialShopRefreshAttemptRules.TryMergeArchive(current, archivable.Entries.Where(e => e.DayKey[..7] == monthKey).ToArray(), out var merged) || merged is null)
                            return ArchiveOutcome.Unavailable;
                        mergedByMonth[monthKey] = merged;
                    }

                    foreach (var (monthKey, shard, _) in acquired)
                    {
                        if (!WriteAndVerify(shard, mergedByMonth[monthKey])) return ArchiveOutcome.Unavailable;
                    }
                    return WriteAndVerify(live, kept) ? ArchiveOutcome.Archived : ArchiveOutcome.Unavailable;
                }
                finally
                {
                    foreach (var (_, _, lease) in acquired) lease.Dispose();
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            return ArchiveOutcome.Unavailable;
        }
    }

    private static bool WriteAndVerify(IMaterialShopRefreshAttemptStore store, MaterialShopRefreshAttemptLedger expected)
    {
        try
        {
            if (!store.TryWrite(expected)) return false;
            return store.TryRead(out var readBack) == MaterialShopRefreshAttemptFileStoreReadStatus.Ok
                && MaterialShopRefreshAttemptCodec.Serialize(readBack) == MaterialShopRefreshAttemptCodec.Serialize(expected);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        { return false; }
    }
}
