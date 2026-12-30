using System.Globalization;
using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.GardenWater;

namespace MyGardenWorld.Game.GardenWater;

/// <summary>
/// Moves terminal (Confirmed/Rejected) free-water attempt entries whose DayKey is strictly
/// before the caller-supplied current day into per-month archive shards, trimming the live
/// ledger. The live lease is taken first, then every target shard lease in ascending month
/// order. Every target shard is prechecked (missing = empty, present shards must read Valid,
/// merge cleanly and stay within the monthly cap) before anything is written; shards are
/// written and read back before the trimmed live ledger is written and read back. Any failure
/// before the live write leaves the live file untouched; if the live write fails or its
/// read-back disagrees the result is Unavailable (the write may have taken effect; re-read to
/// confirm). A completely identical entry already in a shard is an idempotent skip.
/// </summary>
public static class FreeWaterAttemptArchiveCoordinator
{
    public enum ArchiveOutcome { Archived = 0, NoArchivableEntries = 1, Unavailable = 2 }

    public static ArchiveOutcome Archive(IFreeWaterAttemptStore live, Func<string, IFreeWaterAttemptStore> archiveByMonth, string? currentDayKey)
    {
        if (live is null || archiveByMonth is null || !FreeWaterAttemptRules.IsValidDayKey(currentDayKey)) return ArchiveOutcome.Unavailable;
        try
        {
            using var liveLease = live.TryAcquireExclusiveLease(out _);
            if (liveLease is null) return ArchiveOutcome.Unavailable;
            var liveRead = live.Read();
            if (liveRead.Status == FreeWaterAttemptFileStatus.Invalid) return ArchiveOutcome.Unavailable;
            if (!FreeWaterAttemptRules.TryPartition(liveRead.Ledger ?? FreeWaterAttemptLedger.Empty, currentDayKey, out var kept, out var archivable))
                return ArchiveOutcome.Unavailable;
            if (archivable!.Entries.IsDefault || archivable.Entries.Length == 0) return ArchiveOutcome.NoArchivableEntries;

            var targets = new SortedDictionary<string, List<FreeWaterAttemptEntry>>(StringComparer.Ordinal);
            foreach (var entry in archivable.Entries)
            {
                var month = entry.DayKey.Substring(0, 7);
                if (!targets.TryGetValue(month, out var list)) targets[month] = list = new List<FreeWaterAttemptEntry>();
                list.Add(entry);
            }

            var shardLeases = new Dictionary<string, ILedgerLease?>(StringComparer.Ordinal);
            var shardStores = new Dictionary<string, IFreeWaterAttemptStore>(StringComparer.Ordinal);
            var mergedByMonth = new Dictionary<string, FreeWaterAttemptLedger>(StringComparer.Ordinal);
            try
            {
                foreach (var (month, incoming) in targets)
                {
                    var shard = archiveByMonth(month);
                    if (shard is null) return ArchiveOutcome.Unavailable;
                    shardStores[month] = shard;
                    var lease = shard.TryAcquireExclusiveLease(out _);
                    if (lease is null) return ArchiveOutcome.Unavailable;
                    shardLeases[month] = lease;
                    var shardRead = shard.Read();
                    if (shardRead.Status == FreeWaterAttemptFileStatus.Invalid) return ArchiveOutcome.Unavailable;
                    if (!FreeWaterAttemptRules.TryMergeArchive(shardRead.Ledger ?? FreeWaterAttemptLedger.Empty, incoming, out var merged))
                        return ArchiveOutcome.Unavailable;
                    mergedByMonth[month] = merged!;
                }

                foreach (var (month, merged) in mergedByMonth)
                    if (!TryWriteVerified(shardStores[month], merged)) return ArchiveOutcome.Unavailable;
                return TryWriteVerified(live, kept!) ? ArchiveOutcome.Archived : ArchiveOutcome.Unavailable;
            }
            finally
            {
                foreach (var lease in shardLeases.Values) lease?.Dispose();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or FormatException or OverflowException)
        {
            return ArchiveOutcome.Unavailable;
        }
    }

    private static bool TryWriteVerified(IFreeWaterAttemptStore store, FreeWaterAttemptLedger state)
    {
        try
        {
            if (!store.Write(state)) return false;
            var read = store.Read();
            return read.Status == FreeWaterAttemptFileStatus.Valid && read.Ledger is not null
                && FreeWaterAttemptCodec.Serialize(read.Ledger) == FreeWaterAttemptCodec.Serialize(state);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        { return false; }
    }
}
