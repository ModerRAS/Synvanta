using MyGardenWorld.Rules.BenefitBox;

namespace MyGardenWorld.Game.BenefitBox;

/// <summary>
/// Moves terminal Confirmed benefit-box draw attempt entries from a previous day out of the live
/// ledger into a separate archive ledger. It never sends a request or advances a phase; it only
/// relocates already-confirmed entries that no longer affect today's decisions. LockedUnknown and
/// Rejected entries are locks and are never archived, and same-day Confirmed entries stay live.
/// The archive lease is taken before the live lease, the archive write is verified by re-reading
/// before the live ledger is trimmed, and any read/write failure reports Unavailable without
/// claiming success. A live write failure after the archive write leaves the entries in both
/// ledgers; the next run re-merges them idempotently instead of losing them.
/// </summary>
public static class BenefitBoxDrawAttemptArchiveCoordinator
{
    public enum ArchiveOutcome
    {
        Archived = 0,
        NoArchivableEntries = 1,
        Unavailable = 2,
    }

    public static ArchiveOutcome Archive(IBenefitBoxDrawAttemptStore live, IBenefitBoxDrawAttemptStore archive, string? currentDayKey)
    {
        if (live is null || archive is null) return ArchiveOutcome.Unavailable;
        using var archiveLease = archive.TryAcquireExclusiveLease(out _);
        if (archiveLease is null) return ArchiveOutcome.Unavailable;
        using var liveLease = live.TryAcquireExclusiveLease(out _);
        if (liveLease is null) return ArchiveOutcome.Unavailable;
        var archiveRead = archive.Read();
        if (archiveRead.Status == BenefitBoxDrawAttemptFileStatus.Invalid) return ArchiveOutcome.Unavailable;
        var liveRead = live.Read();
        if (liveRead.Status == BenefitBoxDrawAttemptFileStatus.Invalid) return ArchiveOutcome.Unavailable;
        if (!BenefitBoxDrawAttemptRules.TryPartition(liveRead.Ledger ?? BenefitBoxDrawAttemptLedger.Empty, currentDayKey, out var kept, out var archivable))
            return ArchiveOutcome.Unavailable;
        if (archivable is null || archivable.Entries.Length == 0) return ArchiveOutcome.NoArchivableEntries;
        if (!BenefitBoxDrawAttemptRules.TryMergeArchive(archiveRead.Ledger ?? BenefitBoxDrawAttemptLedger.Empty, archivable.Entries, out var merged) || merged is null)
            return ArchiveOutcome.Unavailable;
        if (!TryWriteVerified(archive, merged)) return ArchiveOutcome.Unavailable;
        return TryWriteVerified(live, kept!) ? ArchiveOutcome.Archived : ArchiveOutcome.Unavailable;
    }

    private static bool TryWriteVerified(IBenefitBoxDrawAttemptStore store, BenefitBoxDrawAttemptLedger state)
    {
        try
        {
            if (!store.Write(state)) return false;
            var read = store.Read();
            return read.Status == BenefitBoxDrawAttemptFileStatus.Valid && read.Ledger is not null
                && BenefitBoxDrawAttemptCodec.Serialize(read.Ledger) == BenefitBoxDrawAttemptCodec.Serialize(state);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        { return false; }
    }
}
