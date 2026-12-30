using System.Globalization;
using MyGardenWorld.Rules.Pearl;

namespace MyGardenWorld.Game.Pearl;

/// <summary>
/// Moves terminal (Confirmed/Rejected) pearl daily-free attempt entries whose DayKey is strictly
/// before an explicit currentDayKey out of the live ledger into one month shard per yyyy-MM.
/// Entries still Reserved, Pending or LockedUnknown, and same-day or future entries, stay in the
/// live ledger. Archiving is an explicit caller action: no timer or background worker calls this.
/// Writes are all-or-nothing in intent: every target month is pre-checked before any shard is
/// written, shards are written and read back before the trimmed live ledger is written and read
/// back, and a failed shard write leaves the live ledger untouched. A live write that is followed
/// by a mismatching read back is reported Unavailable so the caller re-reads before deciding.
/// </summary>
public static class PearlDailyFreeAttemptArchiveCoordinator
{
    public enum ArchiveOutcome
    {
        Archived = 0,
        NoArchivableEntries = 1,
        Unavailable = 2,
    }

    public static ArchiveOutcome Archive(IPearlDailyFreeAttemptStore liveStore, IPearlDailyFreeAttemptArchiveResolver resolver, string currentDayKey)
    {
        if (liveStore is null || resolver is null) return ArchiveOutcome.Unavailable;
        try
        {
            using var liveLease = liveStore.TryAcquireExclusiveLease(out _);
            if (liveLease is null) return ArchiveOutcome.Unavailable;
            var read = liveStore.Read();
            if (read.Status == PearlDailyFreeAttemptFileStatus.Invalid
                || (read.Status == PearlDailyFreeAttemptFileStatus.Valid && read.Ledger is null)) return ArchiveOutcome.Unavailable;
            if (!PearlDailyFreeAttemptRules.TryPartition(read.Ledger ?? PearlDailyFreeAttemptLedger.Empty, currentDayKey, out var kept, out var archivable) || kept is null || archivable is null)
                return ArchiveOutcome.Unavailable;
            if (archivable.Entries.Length == 0) return ArchiveOutcome.NoArchivableEntries;

            var groups = new SortedDictionary<string, List<PearlDailyFreeAttemptEntry>>(StringComparer.Ordinal);
            foreach (var entry in archivable.Entries)
            {
                var monthKey = entry.DayKey.Substring(0, 7);
                if (!groups.TryGetValue(monthKey, out var list))
                {
                    list = new List<PearlDailyFreeAttemptEntry>();
                    groups[monthKey] = list;
                }
                list.Add(entry);
            }

            var targets = new List<(string MonthKey, IPearlDailyFreeAttemptStore Store, PearlDailyFreeAttemptLedger Existing, PearlDailyFreeAttemptLedger Merged)>();
            var leases = new List<IDisposable>();
            try
            {
                foreach (var (monthKey, entries) in groups)
                {
                    IPearlDailyFreeAttemptStore store;
                    try { store = resolver.ForMonth(monthKey); }
                    catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or InvalidOperationException)
                    { return ArchiveOutcome.Unavailable; }
                    if (store is null) return ArchiveOutcome.Unavailable;
                    var lease = store.TryAcquireExclusiveLease(out _);
                    if (lease is null) return ArchiveOutcome.Unavailable;
                    leases.Add(lease);
                    var shardRead = store.Read();
                    if (shardRead.Status == PearlDailyFreeAttemptFileStatus.Invalid) return ArchiveOutcome.Unavailable;
                    var existing = shardRead.Status == PearlDailyFreeAttemptFileStatus.Missing
                        ? PearlDailyFreeAttemptLedger.Empty
                        : shardRead.Ledger;
                    if (existing is null) return ArchiveOutcome.Unavailable;
                    if (!PearlDailyFreeAttemptRules.TryMergeArchive(existing, entries, out var merged) || merged is null)
                        return ArchiveOutcome.Unavailable;
                    targets.Add((monthKey, store, existing, merged));
                }

                foreach (var target in targets)
                    if (!WriteAndVerify(target.Store, target.Merged)) return ArchiveOutcome.Unavailable;

                return WriteAndVerify(liveStore, kept) ? ArchiveOutcome.Archived : ArchiveOutcome.Unavailable;
            }
            finally
            {
                foreach (var lease in leases) lease.Dispose();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        { return ArchiveOutcome.Unavailable; }
    }

    private static bool WriteAndVerify(IPearlDailyFreeAttemptStore store, PearlDailyFreeAttemptLedger state)
    {
        try
        {
            if (!store.Write(state)) return false;
            var read = store.Read();
            return read.Status == PearlDailyFreeAttemptFileStatus.Valid && read.Ledger is not null
                && read.Ledger.Entries.SequenceEqual(state.Entries);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        { return false; }
    }
}
