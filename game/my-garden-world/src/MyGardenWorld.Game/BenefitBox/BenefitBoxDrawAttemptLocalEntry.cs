using MyGardenWorld.Rules.BenefitBox;

namespace MyGardenWorld.Game.BenefitBox;

/// <summary>Caller-supplied label recording why an explicit local archive run was invoked.
/// This is a label only: <see cref="BenefitBoxDrawAttemptLocalEntry.Archive"/> ignores the
/// value, so every trigger produces exactly the same archiving behaviour, shard selection,
/// capacity check and outcome. The value exists solely so a caller can record its own
/// reason (for example in its own logs); it never gates, skips or alters an archive run.
/// All triggers are explicit caller decisions; none of them is automatic or default-on.</summary>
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
///
/// <see cref="ReserveNext"/> must read that whole-history maximum and reserve under one
/// common exclusion, or two concurrent calls could both read the same maximum and both
/// try max + 1. No single joint lease token spans the live store and the shards:
/// <see cref="IBenefitBoxDrawAttemptStore.TryAcquireExclusiveLease"/> is per store (per
/// file path). The common exclusion is therefore the set of per-store leases held at
/// once: the live lease is taken first, then every known shard lease in ascending
/// month-key order (the same live-first order <see cref="BenefitBoxDrawAttemptArchiveCoordinator"/>
/// uses), the shard set is enumerated only after the live lease is held so a shard
/// cannot appear unseen, and the maximum is read and the reservation is written while
/// all of those leases are still held. A concurrent <see cref="ReserveNext"/> or archive
/// run that cannot take the live (or a shard) lease reports
/// <see cref="BenefitBoxDrawAttemptCoordinator.CoordinatorOutcome.Unavailable"/> and
/// writes nothing; retrying after the lease is released is safe and never creates a
/// duplicate AttemptId, because the retry re-reads the whole-history maximum.
/// <para>
/// The same whole-history view also enforces the per-(DayKey, DrawNo) uniqueness rule:
/// while every lease is held, the shard ledgers are retained and checked together with
/// the live ledger. If the live ledger or any shard already holds an entry for the
/// requested (dayKey, drawNo), <see cref="ReserveNext"/> reports
/// <see cref="BenefitBoxDrawAttemptCoordinator.CoordinatorOutcome.DrawDayAlreadyAttempted"/>
/// with attemptId 0 and writes nothing. A shard read that is invalid, over its monthly
/// cap, or holds a non-Confirmed (non-terminal) entry is likewise rejected as
/// <see cref="BenefitBoxDrawAttemptCoordinator.CoordinatorOutcome.Unavailable"/> before
/// any write, since archive shards only ever hold Confirmed entries.
/// </para>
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

    /// <summary>Archives prior-day Confirmed entries. <paramref name="trigger"/> is a
    /// caller label only (see <see cref="BenefitBoxDrawAttemptArchiveTrigger"/>): it is
    /// deliberately not passed on and does not affect which entries are archived, the
    /// outcome, or whether anything is written.</summary>
    public BenefitBoxDrawAttemptArchiveCoordinator.ArchiveOutcome Archive(string? currentDayKey,
        BenefitBoxDrawAttemptArchiveTrigger trigger = BenefitBoxDrawAttemptArchiveTrigger.Manual)
        => BenefitBoxDrawAttemptArchiveCoordinator.Archive(_live, _archives.ForMonth, currentDayKey);

    public BenefitBoxDrawAttemptCoordinator.CoordinatorOutcome ReserveNext(string dayKey, long drawNo, long sentUnixMs, out long attemptId)
    {
        attemptId = 0;
        if (!BenefitBoxDrawAttemptRules.IsValidDayKey(dayKey) || drawNo < 1 || sentUnixMs < 0)
            return BenefitBoxDrawAttemptCoordinator.CoordinatorOutcome.Unavailable;
        // Hold the live lease first, then every known shard lease, for the whole
        // read-maximum-and-reserve calculation (see the class remark). The reserve
        // itself is done inline under the held live lease instead of delegating to
        // BenefitBoxDrawAttemptCoordinator.Reserve, which would try to re-acquire
        // the live lease and fail while this call already holds it.
        var liveLease = Acquire(_live);
        if (liveLease is null) return BenefitBoxDrawAttemptCoordinator.CoordinatorOutcome.Unavailable;
        var shardLeases = new List<IDisposable>();
        try
        {
            var shards = new List<(string MonthKey, IBenefitBoxDrawAttemptStore Store)>();
            foreach (var monthKey in _archives.KnownMonthKeys().OrderBy(k => k, StringComparer.Ordinal))
            {
                var shard = _archives.ForMonth(monthKey);
                if (shard is null) return BenefitBoxDrawAttemptCoordinator.CoordinatorOutcome.Unavailable;
                var lease = Acquire(shard);
                if (lease is null) return BenefitBoxDrawAttemptCoordinator.CoordinatorOutcome.Unavailable;
                shardLeases.Add(lease);
                shards.Add((monthKey, shard));
            }

            var liveRead = Read(_live);
            if (liveRead is null || liveRead.Status == BenefitBoxDrawAttemptFileStatus.Invalid)
                return BenefitBoxDrawAttemptCoordinator.CoordinatorOutcome.Unavailable;
            if (liveRead.Status == BenefitBoxDrawAttemptFileStatus.Valid && liveRead.Ledger is null)
                return BenefitBoxDrawAttemptCoordinator.CoordinatorOutcome.Unavailable;
            long max = liveRead.Ledger is { Entries.Length: > 0 } ? liveRead.Ledger.Entries.Max(e => e.AttemptId) : 0;
            var shardLedgers = new List<BenefitBoxDrawAttemptLedger>();
            foreach (var (_, shard) in shards)
            {
                var shardRead = Read(shard);
                if (shardRead is null || shardRead.Status == BenefitBoxDrawAttemptFileStatus.Invalid)
                    return BenefitBoxDrawAttemptCoordinator.CoordinatorOutcome.Unavailable;
                if (shardRead.Status == BenefitBoxDrawAttemptFileStatus.Valid && shardRead.Ledger is null)
                    return BenefitBoxDrawAttemptCoordinator.CoordinatorOutcome.Unavailable;
                if (shardRead.Ledger is not null)
                {
                    // Archive shards hold Confirmed (terminal) entries only, under the
                    // monthly cap. Anything else means the shard cannot be trusted for
                    // the whole-history check, so fail closed before writing.
                    if (!BenefitBoxDrawAttemptRules.IsValid(shardRead.Ledger,
                            BenefitBoxDrawAttemptRules.MaxArchivedAttemptsPerMonth)
                        || shardRead.Ledger.Entries.Any(e => e.Phase != BenefitBoxDrawAttemptPhase.Confirmed))
                        return BenefitBoxDrawAttemptCoordinator.CoordinatorOutcome.Unavailable;
                    shardLedgers.Add(shardRead.Ledger);
                }
                if (shardRead.Ledger is { Entries.Length: > 0 })
                    max = Math.Max(max, shardRead.Ledger.Entries.Max(e => e.AttemptId));
            }
            // Uniqueness is per (DayKey, DrawNo) across the whole history, not just the
            // live ledger: an archived Confirmed entry must still block a re-reserve of
            // the same day and draw number. Check live and every retained shard ledger
            // before any write, so a rejected call leaves live untouched.
            if (liveRead.Ledger?.Entries.Any(e => e.DayKey == dayKey && e.DrawNo == drawNo) == true
                || shardLedgers.Any(ledger => ledger.Entries.Any(e => e.DayKey == dayKey && e.DrawNo == drawNo)))
                return BenefitBoxDrawAttemptCoordinator.CoordinatorOutcome.DrawDayAlreadyAttempted;
            if (max == long.MaxValue) return BenefitBoxDrawAttemptCoordinator.CoordinatorOutcome.Unavailable;

            var nextId = max + 1;
            var transition = BenefitBoxDrawAttemptRules.Reserve(
                liveRead.Ledger ?? BenefitBoxDrawAttemptLedger.Empty, nextId, dayKey, drawNo, sentUnixMs);
            if (!transition.Accepted)
            {
                return transition.Reason switch
                {
                    "benefit-box-draw-attempt-duplicate-attempt-id" => BenefitBoxDrawAttemptCoordinator.CoordinatorOutcome.AlreadyRecorded,
                    "benefit-box-draw-attempt-id-not-increasing" => BenefitBoxDrawAttemptCoordinator.CoordinatorOutcome.IdNotIncreasing,
                    "benefit-box-draw-attempt-draw-day-already-attempted" => BenefitBoxDrawAttemptCoordinator.CoordinatorOutcome.DrawDayAlreadyAttempted,
                    _ => BenefitBoxDrawAttemptCoordinator.CoordinatorOutcome.Unavailable,
                };
            }
            if (!TryWriteVerified(_live, transition.State!))
                return BenefitBoxDrawAttemptCoordinator.CoordinatorOutcome.Unavailable;
            attemptId = nextId;
            return BenefitBoxDrawAttemptCoordinator.CoordinatorOutcome.Reserved;
        }
        catch (Exception ex) when (IsExpectedStoreException(ex))
        {
            return BenefitBoxDrawAttemptCoordinator.CoordinatorOutcome.Unavailable;
        }
        finally
        {
            for (var i = shardLeases.Count - 1; i >= 0; i--) shardLeases[i].Dispose();
            liveLease.Dispose();
        }
    }

    private static bool IsExpectedStoreException(Exception ex)
        => ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException;

    private static IDisposable? Acquire(IBenefitBoxDrawAttemptStore store)
    {
        try
        {
            return store.TryAcquireExclusiveLease(out _);
        }
        catch (Exception ex) when (IsExpectedStoreException(ex))
        {
            return null;
        }
    }

    private static BenefitBoxDrawAttemptFileRead? Read(IBenefitBoxDrawAttemptStore store)
    {
        try
        {
            return store.Read();
        }
        catch (Exception ex) when (IsExpectedStoreException(ex))
        {
            return null;
        }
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
        catch (Exception ex) when (IsExpectedStoreException(ex))
        { return false; }
    }
}
