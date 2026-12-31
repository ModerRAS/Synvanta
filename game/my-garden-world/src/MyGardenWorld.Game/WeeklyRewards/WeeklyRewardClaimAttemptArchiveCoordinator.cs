using MyGardenWorld.Rules.WeeklyRewards;

namespace MyGardenWorld.Game.WeeklyRewards;

/// <summary>
/// Moves terminal (Confirmed or Rejected) weekly-reward claim attempt entries whose WeekKey
/// is explicitly declared closed by the caller out of the live ledger into one shard per
/// week key. The week key stays an opaque caller-supplied string; no date, week-number or
/// timestamp inference is made, and undeclared weeks always stay live. Archiving is an
/// explicit caller action: no timer or background worker calls this. The live lease is
/// taken first, then every target shard lease in ascending decoded week-key order; every
/// target is pre-checked before any shard is written, shards are written and read back
/// before the trimmed live ledger is written and read back, and leases are released in
/// reverse order. Expected IO, permission, argument and invalid operation failures report
/// Unavailable without throwing.
/// </summary>
public static class WeeklyRewardClaimAttemptArchiveCoordinator
{
    public enum ArchiveOutcome
    {
        Archived = 0,
        NoArchivableEntries = 1,
        Unavailable = 2,
    }

    /// <summary>Maximum serialized size of one per-week archive shard file, in bytes.</summary>
    public const int MaxArchiveFileBytes = 1024 * 1024;

    public static ArchiveOutcome Archive(IWeeklyRewardClaimAttemptStore liveStore, IWeeklyRewardClaimAttemptArchiveResolver resolver, IReadOnlyCollection<string>? closedWeekKeys)
    {
        if (liveStore is null || resolver is null) return ArchiveOutcome.Unavailable;
        if (closedWeekKeys is null || !WeeklyRewardClaimAttemptRules.TryValidateClosedPeriodKeys(closedWeekKeys, out _))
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
            if (read.Status == WeeklyRewardClaimAttemptFileStatus.Invalid
                || (read.Status == WeeklyRewardClaimAttemptFileStatus.Valid && read.Ledger is null)) return ArchiveOutcome.Unavailable;
            if (!WeeklyRewardClaimAttemptRules.TryPartition(read.Ledger ?? WeeklyRewardClaimAttemptLedger.Empty, closedWeekKeys, out var kept, out var archivable)
                || kept is null || archivable is null) return ArchiveOutcome.Unavailable;
            if (archivable.Entries.Length == 0) return ArchiveOutcome.NoArchivableEntries;

            var groups = new SortedDictionary<string, List<WeeklyRewardClaimAttemptEntry>>(StringComparer.Ordinal);
            foreach (var entry in archivable.Entries)
            {
                if (!groups.TryGetValue(entry.WeekKey, out var list))
                {
                    list = new List<WeeklyRewardClaimAttemptEntry>();
                    groups[entry.WeekKey] = list;
                }
                list.Add(entry);
            }

            var targets = new List<(string WeekKey, IWeeklyRewardClaimAttemptStore Store, WeeklyRewardClaimAttemptLedger Merged)>();
            foreach (var (weekKey, entries) in groups)
            {
                IWeeklyRewardClaimAttemptStore store;
                try { store = resolver.ForPeriod(weekKey); }
                catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or InvalidOperationException)
                { return ArchiveOutcome.Unavailable; }
                if (store is null) return ArchiveOutcome.Unavailable;
                var lease = store.TryAcquireExclusiveLease(out _);
                if (lease is null) return ArchiveOutcome.Unavailable;
                leases.Add(lease);
                var shardRead = store.Read();
                if (shardRead.Status == WeeklyRewardClaimAttemptFileStatus.Invalid) return ArchiveOutcome.Unavailable;
                var existing = shardRead.Status == WeeklyRewardClaimAttemptFileStatus.Missing
                    ? WeeklyRewardClaimAttemptLedger.Empty
                    : shardRead.Ledger;
                if (existing is null) return ArchiveOutcome.Unavailable;
                if (!WeeklyRewardClaimAttemptRules.IsValid(existing, WeeklyRewardClaimAttemptRules.MaxArchivedAttemptsPerPeriod))
                    return ArchiveOutcome.Unavailable;
                if (!WeeklyRewardClaimAttemptRules.TryMergeArchive(existing, entries, out var merged) || merged is null)
                    return ArchiveOutcome.Unavailable;
                if (WeeklyRewardClaimAttemptCodec.Serialize(merged).Length > MaxArchiveFileBytes) return ArchiveOutcome.Unavailable;
                targets.Add((weekKey, store, merged));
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

    private static bool WriteAndVerify(IWeeklyRewardClaimAttemptStore store, WeeklyRewardClaimAttemptLedger state)
    {
        try { store.Write(state); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException) { return false; }
        var read = store.Read();
        return read.Status == WeeklyRewardClaimAttemptFileStatus.Valid && read.Ledger is not null && read.Ledger.Equals(state);
    }
}