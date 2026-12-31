using MyGardenWorld.Rules.CyclicStory;

namespace MyGardenWorld.Game.CyclicStory;

/// <summary>
/// Moves terminal (Confirmed or BusinessRejected) cyclic-story attempt entries whose
/// PeriodKey is explicitly declared closed by the caller out of the live ledger into one
/// shard per period key. The period key stays an opaque caller-supplied string; no date
/// or period inference is made, and undeclared periods always stay live. Archiving is an
/// explicit caller action: no timer or background worker calls this. The live lease is
/// taken first, then every target shard lease in ascending decoded period-key order;
/// every target is pre-checked before any shard is written, shards are written and read
/// back before the trimmed live ledger is written and read back, and leases are released
/// in reverse order. Expected IO, permission, argument and invalid operation failures
/// report Unavailable without throwing.
/// </summary>
public static class CyclicStoryAttemptArchiveCoordinator
{
    public enum ArchiveOutcome
    {
        Archived = 0,
        NoArchivableEntries = 1,
        Unavailable = 2,
    }

    /// <summary>Maximum serialized size of one per-period archive shard file, in bytes.</summary>
    public const int MaxArchiveFileBytes = 1024 * 1024;

    public static ArchiveOutcome Archive(ICyclicStoryAttemptStore liveStore, ICyclicStoryAttemptArchiveResolver resolver, IReadOnlyCollection<string>? closedPeriodKeys)
    {
        if (liveStore is null || resolver is null) return ArchiveOutcome.Unavailable;
        if (closedPeriodKeys is null || !CyclicStoryAttemptRules.TryValidateClosedPeriodKeys(closedPeriodKeys, out _))
            return ArchiveOutcome.Unavailable;
        var leases = new List<IDisposable>();
        try
        {
            var liveLease = liveStore.TryAcquireExclusiveLease(out _);
            if (liveLease is null) return ArchiveOutcome.Unavailable;
            leases.Add(liveLease);
            try
            {
                if (resolver.KnownPeriodKeys() is null) return ArchiveOutcome.Unavailable;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
            {
                return ArchiveOutcome.Unavailable;
            }
            var read = liveStore.Read();
            if (read.Status == CyclicStoryAttemptFileStatus.Invalid
                || (read.Status == CyclicStoryAttemptFileStatus.Valid && read.Ledger is null)) return ArchiveOutcome.Unavailable;
            if (!CyclicStoryAttemptRules.TryPartition(read.Ledger ?? CyclicStoryAttemptLedger.Empty, closedPeriodKeys, out var kept, out var archivable)
                || kept is null || archivable is null) return ArchiveOutcome.Unavailable;
            if (archivable.Entries.Length == 0) return ArchiveOutcome.NoArchivableEntries;

            var groups = new SortedDictionary<string, List<CyclicStoryAttemptEntry>>(StringComparer.Ordinal);
            foreach (var entry in archivable.Entries)
            {
                if (!groups.TryGetValue(entry.Key.PeriodKey, out var list))
                {
                    list = new List<CyclicStoryAttemptEntry>();
                    groups[entry.Key.PeriodKey] = list;
                }
                list.Add(entry);
            }

            var targets = new List<(string PeriodKey, ICyclicStoryAttemptStore Store, CyclicStoryAttemptLedger Merged)>();
            foreach (var (periodKey, entries) in groups)
            {
                ICyclicStoryAttemptStore store;
                try { store = resolver.ForPeriod(periodKey); }
                catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or InvalidOperationException)
                { return ArchiveOutcome.Unavailable; }
                if (store is null) return ArchiveOutcome.Unavailable;
                var lease = store.TryAcquireExclusiveLease(out _);
                if (lease is null) return ArchiveOutcome.Unavailable;
                leases.Add(lease);
                var shardRead = store.Read();
                if (shardRead.Status == CyclicStoryAttemptFileStatus.Invalid) return ArchiveOutcome.Unavailable;
                var existing = shardRead.Status == CyclicStoryAttemptFileStatus.Missing
                    ? CyclicStoryAttemptLedger.Empty
                    : shardRead.Ledger;
                if (existing is null) return ArchiveOutcome.Unavailable;
                if (!CyclicStoryAttemptRules.IsValid(existing, CyclicStoryAttemptRules.MaxArchivedAttemptsPerPeriod))
                    return ArchiveOutcome.Unavailable;
                if (!CyclicStoryAttemptRules.TryMergeArchive(existing, entries, out var merged) || merged is null)
                    return ArchiveOutcome.Unavailable;
                if (CyclicStoryAttemptCodec.Serialize(merged).Length > MaxArchiveFileBytes) return ArchiveOutcome.Unavailable;
                targets.Add((periodKey, store, merged));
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

    private static bool WriteAndVerify(ICyclicStoryAttemptStore store, CyclicStoryAttemptLedger state)
    {
        try { store.Write(state); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException) { return false; }
        var read = store.Read();
        return read.Status == CyclicStoryAttemptFileStatus.Valid && read.Ledger is not null && read.Ledger.Equals(state);
    }
}
