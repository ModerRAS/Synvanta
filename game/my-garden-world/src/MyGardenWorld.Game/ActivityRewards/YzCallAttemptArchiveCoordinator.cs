using MyGardenWorld.Rules.ActivityRewards;

namespace MyGardenWorld.Game.ActivityRewards;

/// <summary>
/// Moves Attempted YzCall attempt entries whose Period is strictly before an explicit
/// <paramref name="currentDay"/> out of the live ledger into one month shard per yyyy-MM
/// derived from each entry's Period. Reserved entries, same-day and future entries stay live.
/// Attempted is terminal but its outcome is unknown; archived entries keep phase Attempted and
/// are never re-labelled as confirmed or successful. Archiving is an explicit caller action:
/// no timer or background worker calls this. The live lease is taken first, then every target
/// shard lease in ascending month order; every target is pre-checked before any shard is written,
/// shards are written and read back before the trimmed live ledger is written and read back,
/// and leases are released in reverse order. Expected IO, permission, argument and invalid
/// operation failures report Unavailable without throwing.
/// </summary>
public static class YzCallAttemptArchiveCoordinator
{
    public enum ArchiveOutcome
    {
        Archived = 0,
        NoArchivableEntries = 1,
        Unavailable = 2,
    }

    /// <summary>Maximum serialized size of one monthly archive shard file, in bytes.</summary>
    public const int MaxArchiveFileBytes = 1024 * 1024;

    public static ArchiveOutcome Archive(IYzCallAttemptStore liveStore, IYzCallAttemptArchiveResolver resolver, DateOnly currentDay)
    {
        if (liveStore is null || resolver is null) return ArchiveOutcome.Unavailable;
        var leases = new List<IDisposable>();
        try
        {
            var liveLease = liveStore.TryAcquireExclusiveLease(out _);
            if (liveLease is null) return ArchiveOutcome.Unavailable;
            leases.Add(liveLease);
            var read = liveStore.Read();
            if (read.Status == YzCallAttemptFileStatus.Invalid
                || (read.Status == YzCallAttemptFileStatus.Valid && read.Ledger is null)) return ArchiveOutcome.Unavailable;
            if (!YzCallAttemptRules.TryPartition(read.Ledger ?? YzCallAttemptLedger.Empty, currentDay, out var kept, out var archivable)
                || kept is null || archivable is null) return ArchiveOutcome.Unavailable;
            if (archivable.Entries.Length == 0) return ArchiveOutcome.NoArchivableEntries;

            var groups = new SortedDictionary<string, List<YzCallAttemptEntry>>(StringComparer.Ordinal);
            foreach (var entry in archivable.Entries)
            {
                var monthKey = entry.Key.Period.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture);
                if (!groups.TryGetValue(monthKey, out var list))
                {
                    list = new List<YzCallAttemptEntry>();
                    groups[monthKey] = list;
                }
                list.Add(entry);
            }

            var targets = new List<(string MonthKey, IYzCallAttemptStore Store, YzCallAttemptLedger Merged)>();
            foreach (var (monthKey, entries) in groups)
            {
                IYzCallAttemptStore store;
                try { store = resolver.ForMonth(monthKey); }
                catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or InvalidOperationException)
                { return ArchiveOutcome.Unavailable; }
                if (store is null) return ArchiveOutcome.Unavailable;
                var lease = store.TryAcquireExclusiveLease(out _);
                if (lease is null) return ArchiveOutcome.Unavailable;
                leases.Add(lease);
                var shardRead = store.Read();
                if (shardRead.Status == YzCallAttemptFileStatus.Invalid) return ArchiveOutcome.Unavailable;
                var existing = shardRead.Status == YzCallAttemptFileStatus.Missing
                    ? YzCallAttemptLedger.Empty
                    : shardRead.Ledger;
                if (existing is null) return ArchiveOutcome.Unavailable;
                if (!YzCallAttemptRules.IsValid(existing, YzCallAttemptRules.MaxArchivedAttemptsPerMonth))
                    return ArchiveOutcome.Unavailable;
                if (!YzCallAttemptRules.TryMergeArchive(existing, entries, out var merged) || merged is null)
                    return ArchiveOutcome.Unavailable;
                if (YzCallAttemptCodec.Serialize(merged).Length > MaxArchiveFileBytes) return ArchiveOutcome.Unavailable;
                targets.Add((monthKey, store, merged));
            }

            foreach (var target in targets)
                if (!WriteAndVerify(target.Store, target.Merged)) return ArchiveOutcome.Unavailable;

            return WriteAndVerify(liveStore, kept) ? ArchiveOutcome.Archived : ArchiveOutcome.Unavailable;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        { return ArchiveOutcome.Unavailable; }
        finally
        {
            for (var i = leases.Count - 1; i >= 0; i--) leases[i].Dispose();
        }
    }

    private static bool WriteAndVerify(IYzCallAttemptStore store, YzCallAttemptLedger state)
    {
        try { store.Write(state); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException) { return false; }
        var read = store.Read();
        return read.Status == YzCallAttemptFileStatus.Valid && read.Ledger is not null && read.Ledger.Equals(state);
    }
}
