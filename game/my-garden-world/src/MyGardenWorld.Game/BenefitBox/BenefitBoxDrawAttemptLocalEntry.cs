using MyGardenWorld.Rules.BenefitBox;

namespace MyGardenWorld.Game.BenefitBox;

/// <summary>Why an explicit local archive run was invoked. All triggers are explicit caller
/// decisions; none of them is automatic or default-on.</summary>
public enum BenefitBoxDrawAttemptArchiveTrigger
{
    Manual = 0,
    CrossDay = 1,
    BeforeReserve = 2,
    CapacityPressure = 3,
}

/// <summary>
/// Default-off, explicit local entry point for benefit-box draw attempt archiving and
/// high-water attempt-id reservation. Nothing invokes it automatically: the host only registers
/// it, and a caller must call <see cref="Archive"/> (for example on a day change, before a
/// reserve, or when the live ledger is full) or <see cref="ReserveNext"/> explicitly.
/// Archiving never sends a request and never advances a phase; reserving only records a
/// write-intent in the live ledger, exactly like <see cref="BenefitBoxDrawAttemptCoordinator.Reserve"/>.
///
/// Attempt ids are strictly increasing across the whole history, not just the live ledger:
/// archiving moves entries out of the live ledger, so the live maximum alone would let a new
/// reservation reuse an archived id. <see cref="ReserveNext"/> therefore reads the live ledger
/// and every known monthly archive shard and reserves max + 1. <see cref="TryMergeArchive"/>
/// independently rejects a merge that would re-introduce an already archived AttemptId.
/// </summary>
public sealed class BenefitBoxDrawAttemptLocalEntry
{
    private readonly IBenefitBoxDrawAttemptStore _live;
    private readonly IBenefitBoxDrawAttemptArchiveResolver _archives;

    public BenefitBoxDrawAttemptLocalEntry(IBenefitBoxDrawAttemptStore live, IBenefitBoxDrawAttemptArchiveResolver archives)
    {
        _live = live ?? throw new ArgumentNullException(nameof(live));
        _archives = archives ?? throw new ArgumentNullException(nameof(archives));
    }

    public BenefitBoxDrawAttemptArchiveCoordinator.ArchiveOutcome Archive(string? currentDayKey,
        BenefitBoxDrawAttemptArchiveTrigger trigger = BenefitBoxDrawAttemptArchiveTrigger.Manual)
        => BenefitBoxDrawAttemptArchiveCoordinator.Archive(_live, _archives.ForMonth, currentDayKey);

    public BenefitBoxDrawAttemptCoordinator.CoordinatorOutcome ReserveNext(string dayKey, long drawNo, long sentUnixMs, out long attemptId)
    {
        attemptId = 0;
        if (!BenefitBoxDrawAttemptRules.IsValidDayKey(dayKey) || drawNo < 1 || sentUnixMs < 0)
            return BenefitBoxDrawAttemptCoordinator.CoordinatorOutcome.Unavailable;
        long max;
        try
        {
            var liveRead = _live.Read();
            if (liveRead.Status == BenefitBoxDrawAttemptFileStatus.Invalid) return BenefitBoxDrawAttemptCoordinator.CoordinatorOutcome.Unavailable;
            max = liveRead.Ledger is { Entries.Length: > 0 } ? liveRead.Ledger.Entries.Max(e => e.AttemptId) : 0;
            foreach (var monthKey in _archives.KnownMonthKeys())
            {
                var shardRead = _archives.ForMonth(monthKey).Read();
                if (shardRead.Status == BenefitBoxDrawAttemptFileStatus.Invalid)
                    return BenefitBoxDrawAttemptCoordinator.CoordinatorOutcome.Unavailable;
                if (shardRead.Ledger is not null && shardRead.Ledger.Entries.Length > 0)
                    max = Math.Max(max, shardRead.Ledger.Entries.Max(e => e.AttemptId));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            return BenefitBoxDrawAttemptCoordinator.CoordinatorOutcome.Unavailable;
        }
        attemptId = max + 1;
        var outcome = BenefitBoxDrawAttemptCoordinator.Reserve(_live, attemptId, dayKey, drawNo, sentUnixMs);
        if (outcome != BenefitBoxDrawAttemptCoordinator.CoordinatorOutcome.Reserved) attemptId = 0;
        return outcome;
    }
}
