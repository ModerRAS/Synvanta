using MyGardenWorld.Rules.ResidentOrders;

namespace MyGardenWorld.Game.ResidentOrders;

/// <summary>
/// Moves terminal (Confirmed/Rejected) resident-milestone attempt entries whose DayKey is strictly
/// before an explicit currentDayKey out of the live ledger into one month shard per yyyy-MM.
/// Entries still Reserved or Pending, and same-day or future entries, stay in the live ledger.
/// Archiving is an explicit caller action: no timer or background worker calls this. Writes are
/// all-or-nothing in intent: every target month is pre-checked before any shard is written, shards
/// are written and read back before the trimmed live ledger is written and read back, and a failed
/// shard write leaves the live ledger untouched. A live write that is followed by a mismatching
/// read back is reported Unavailable so the caller re-reads before deciding.
/// </summary>
public static class ResidentMilestoneAttemptArchiveCoordinator
{
    public enum ArchiveOutcome
    {
        Archived = 0,
        NoArchivableEntries = 1,
        Unavailable = 2,
    }

    public static ArchiveOutcome Archive(IResidentMilestoneAttemptStore liveStore, IResidentMilestoneAttemptArchiveResolver resolver, string currentDayKey)
    {
        if (liveStore is null || resolver is null) return ArchiveOutcome.Unavailable;
        try
        {
            using var liveLease = liveStore.TryAcquireExclusiveLease(out _);
            if (liveLease is null) return ArchiveOutcome.Unavailable;
            var read = liveStore.Read();
            if (read.Status == ResidentMilestoneAttemptFileStatus.Invalid
                || (read.Status == ResidentMilestoneAttemptFileStatus.Valid && read.Ledger is null)) return ArchiveOutcome.Unavailable;
            if (!ResidentMilestoneAttemptRules.TryPartition(read.Ledger ?? ResidentMilestoneAttemptLedger.Empty, currentDayKey, out var kept, out var archivable) || kept is null || archivable is null)
                return ArchiveOutcome.Unavailable;
            if (archivable.Entries.Length == 0) return ArchiveOutcome.NoArchivableEntries;

            var groups = new SortedDictionary<string, List<ResidentMilestoneAttemptEntry>>(StringComparer.Ordinal);
            foreach (var entry in archivable.Entries)
            {
                var monthKey = entry.DayKey.Substring(0, 7);
                if (!groups.TryGetValue(monthKey, out var list))
                {
                    list = new List<ResidentMilestoneAttemptEntry>();
                    groups[monthKey] = list;
                }
                list.Add(entry);
            }

            var targets = new List<(string MonthKey, IResidentMilestoneAttemptStore Store, ResidentMilestoneAttemptLedger Merged)>();
            var leases = new List<IDisposable>();
            try
            {
                foreach (var (monthKey, entries) in groups)
                {
                    IResidentMilestoneAttemptStore store;
                    try { store = resolver.ForMonth(monthKey); }
                    catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or InvalidOperationException)
                    { return ArchiveOutcome.Unavailable; }
                    if (store is null) return ArchiveOutcome.Unavailable;
                    var lease = store.TryAcquireExclusiveLease(out _);
                    if (lease is null) return ArchiveOutcome.Unavailable;
                    leases.Add(lease);
                    var shardRead = store.Read();
                    if (shardRead.Status == ResidentMilestoneAttemptFileStatus.Invalid) return ArchiveOutcome.Unavailable;
                    var existing = shardRead.Status == ResidentMilestoneAttemptFileStatus.Missing
                        ? ResidentMilestoneAttemptLedger.Empty
                        : shardRead.Ledger;
                    if (existing is null) return ArchiveOutcome.Unavailable;
                    if (!ResidentMilestoneAttemptRules.TryMergeArchive(existing, entries, out var merged) || merged is null)
                        return ArchiveOutcome.Unavailable;
                    targets.Add((monthKey, store, merged));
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

    private static bool WriteAndVerify(IResidentMilestoneAttemptStore store, ResidentMilestoneAttemptLedger state)
    {
        try
        {
            store.Write(state);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        { return false; }
        var read = store.Read();
        return read.Status == ResidentMilestoneAttemptFileStatus.Valid && read.Ledger is not null && read.Ledger.Equals(state);
    }
}