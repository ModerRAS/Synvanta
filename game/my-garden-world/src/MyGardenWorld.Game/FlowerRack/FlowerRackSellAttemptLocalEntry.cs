using MyGardenWorld.Rules.FlowerRack;

namespace MyGardenWorld.Game.FlowerRack;

/// <summary>
/// Default-off, explicit local entry point for flower-rack sell attempt archiving and high-water
/// attempt-id reservation. Nothing invokes it automatically: the host only registers it, and a caller
/// must call <see cref="Archive"/> or <see cref="ReserveNext"/> explicitly. Archiving never sends a
/// request and never advances a phase; reserving only records a write-intent in the live ledger,
/// exactly like <see cref="FlowerRackSellAttemptCoordinator.Reserve"/>.
///
/// Attempt ids are strictly increasing across the whole history, not just the live ledger: archiving
/// moves entries out of the live ledger, so the live maximum alone would let a new reservation reuse
/// an archived id. <see cref="ReserveNext"/> therefore reads the live ledger and every known monthly
/// archive shard and reserves max + 1. A reservation is also rejected when the same (DayKey, SellKey)
/// business key already exists in the live ledger or in any known archive shard.
///
/// <see cref="ReserveNext"/> must read that whole-history maximum and reserve under one common
/// exclusion, or two concurrent calls could both read the same maximum and both try max + 1. No
/// single joint lease token spans the live store and the shards:
/// <see cref="IFlowerRackSellAttemptStore.TryAcquireExclusiveLease"/> is per store (per file path).
/// The common exclusion is therefore the set of per-store leases held at once: the live lease is
/// taken first, then every known shard lease in ascending month-key order, the shard set is
/// enumerated only after the live lease is held so a shard cannot appear unseen, and the maximum is
/// read and the reservation is written while all of those leases are still held. A concurrent
/// <see cref="ReserveNext"/> or archive run that cannot take the live (or a shard) lease reports
/// <see cref="FlowerRackSellAttemptCoordinator.CoordinatorOutcome.Unavailable"/> and writes nothing;
/// retrying after the lease is released is safe and never creates a duplicate AttemptId, because the
/// retry re-reads the whole-history maximum. <see cref="ReserveNext"/> does not archive first: a caller
/// that wants archiving must call <see cref="Archive"/> explicitly.
/// </summary>
public sealed class FlowerRackSellAttemptLocalEntry
{
    private readonly IFlowerRackSellAttemptStore _live;
    private readonly IFlowerRackSellAttemptArchiveResolver _archives;

    public FlowerRackSellAttemptLocalEntry(IFlowerRackSellAttemptStore live, IFlowerRackSellAttemptArchiveResolver archives)
    {
        _live = live ?? throw new ArgumentNullException(nameof(live));
        _archives = archives ?? throw new ArgumentNullException(nameof(archives));
    }

    /// <summary>Archives prior-day Confirmed and Rejected entries into per-month archive shards.
    /// This entry point takes no trigger parameter: every call is an explicit caller decision and
    /// produces exactly the same archiving behaviour.</summary>
    public FlowerRackSellAttemptArchiveCoordinator.ArchiveOutcome Archive(string? currentDayKey)
        => FlowerRackSellAttemptArchiveCoordinator.Archive(_live, _archives.ForMonth, currentDayKey);

    /// <summary>Reserves the next attempt id (whole-history maximum + 1) for the given business key
    /// in the live ledger, rejecting a business key already present in the live ledger or any known
    /// archive shard, and rejecting a full live ledger by the same rule as
    /// <see cref="FlowerRackSellAttemptCoordinator.Reserve"/>.</summary>
    public FlowerRackSellAttemptCoordinator.CoordinatorOutcome ReserveNext(string dayKey, string sellKey, int plannedItemCount, long sentUnixMs, out long attemptId)
    {
        attemptId = 0;
        if (!FlowerRackSellAttemptRules.IsValidDayKey(dayKey) || !FlowerRackSellAttemptRules.IsValidSellKey(sellKey)
            || plannedItemCount < 1 || sentUnixMs < 0)
            return FlowerRackSellAttemptCoordinator.CoordinatorOutcome.Unavailable;
        // Hold the live lease first, then every known shard lease, for the whole
        // read-maximum-and-reserve calculation (see the class remark). The reserve itself is
        // done inline under the held live lease instead of delegating to
        // FlowerRackSellAttemptCoordinator.Reserve, which would try to re-acquire the live lease
        // and fail while this call already holds it.
        var liveLease = Acquire(_live);
        if (liveLease is null) return FlowerRackSellAttemptCoordinator.CoordinatorOutcome.Unavailable;
        var shardLeases = new List<IDisposable>();
        try
        {
            var shards = new List<(string MonthKey, IFlowerRackSellAttemptStore Store)>();
            foreach (var monthKey in _archives.KnownMonthKeys().OrderBy(k => k, StringComparer.Ordinal))
            {
                var shard = _archives.ForMonth(monthKey);
                if (shard is null) return FlowerRackSellAttemptCoordinator.CoordinatorOutcome.Unavailable;
                var lease = Acquire(shard);
                if (lease is null) return FlowerRackSellAttemptCoordinator.CoordinatorOutcome.Unavailable;
                shardLeases.Add(lease);
                shards.Add((monthKey, shard));
            }

            var liveRead = Read(_live);
            if (liveRead is null || liveRead.Status == FlowerRackSellAttemptFileStatus.Invalid)
                return FlowerRackSellAttemptCoordinator.CoordinatorOutcome.Unavailable;
            if (liveRead.Status == FlowerRackSellAttemptFileStatus.Valid && liveRead.Ledger is null)
                return FlowerRackSellAttemptCoordinator.CoordinatorOutcome.Unavailable;
            if (liveRead.Ledger is not null && !FlowerRackSellAttemptRules.IsValid(liveRead.Ledger))
                return FlowerRackSellAttemptCoordinator.CoordinatorOutcome.Unavailable;
            var allLedgers = new List<FlowerRackSellAttemptLedger>();
            if (liveRead.Ledger is not null) allLedgers.Add(liveRead.Ledger);
            long max = liveRead.Ledger is { Entries.Length: > 0 } ? liveRead.Ledger.Entries.Max(e => e.AttemptId) : 0;
            foreach (var (_, shard) in shards)
            {
                var shardRead = Read(shard);
                if (shardRead is null || shardRead.Status == FlowerRackSellAttemptFileStatus.Invalid)
                    return FlowerRackSellAttemptCoordinator.CoordinatorOutcome.Unavailable;
                if (shardRead.Status == FlowerRackSellAttemptFileStatus.Valid && shardRead.Ledger is null)
                    return FlowerRackSellAttemptCoordinator.CoordinatorOutcome.Unavailable;
                if (shardRead.Ledger is not null)
                {
                    if (!FlowerRackSellAttemptRules.IsValid(shardRead.Ledger, FlowerRackSellAttemptRules.MaxArchivedAttemptsPerMonth))
                        return FlowerRackSellAttemptCoordinator.CoordinatorOutcome.Unavailable;
                    if (shardRead.Ledger.Entries.Any(e => e.Phase is not (FlowerRackSellAttemptPhase.Confirmed or FlowerRackSellAttemptPhase.Rejected)))
                        return FlowerRackSellAttemptCoordinator.CoordinatorOutcome.Unavailable;
                    allLedgers.Add(shardRead.Ledger);
                    if (shardRead.Ledger.Entries.Length > 0)
                        max = Math.Max(max, shardRead.Ledger.Entries.Max(e => e.AttemptId));
                }
            }
            foreach (var ledger in allLedgers)
                foreach (var entry in ledger.Entries)
                    if (entry.DayKey == dayKey && entry.SellKey == sellKey)
                        return FlowerRackSellAttemptCoordinator.CoordinatorOutcome.SellDayAlreadyAttempted;
            if (max == long.MaxValue) return FlowerRackSellAttemptCoordinator.CoordinatorOutcome.Unavailable;

            var nextId = max + 1;
            var transition = FlowerRackSellAttemptRules.Reserve(
                liveRead.Ledger ?? FlowerRackSellAttemptLedger.Empty, nextId, dayKey, sellKey, plannedItemCount, sentUnixMs);
            if (!transition.Accepted)
            {
                return transition.Reason switch
                {
                    "flower-rack-sell-attempt-id-already-recorded" => FlowerRackSellAttemptCoordinator.CoordinatorOutcome.AlreadyRecorded,
                    "flower-rack-sell-attempt-id-not-increasing" => FlowerRackSellAttemptCoordinator.CoordinatorOutcome.IdNotIncreasing,
                    "flower-rack-sell-attempt-sell-day-already-attempted" => FlowerRackSellAttemptCoordinator.CoordinatorOutcome.SellDayAlreadyAttempted,
                    _ => FlowerRackSellAttemptCoordinator.CoordinatorOutcome.Unavailable,
                };
            }
            if (!TryWriteVerified(_live, transition.State!))
                return FlowerRackSellAttemptCoordinator.CoordinatorOutcome.Unavailable;
            attemptId = nextId;
            return FlowerRackSellAttemptCoordinator.CoordinatorOutcome.Reserved;
        }
        catch (Exception)
        {
            return FlowerRackSellAttemptCoordinator.CoordinatorOutcome.Unavailable;
        }
        finally
        {
            for (var i = shardLeases.Count - 1; i >= 0; i--) shardLeases[i].Dispose();
            liveLease.Dispose();
        }
    }

    private static bool IsExpectedStoreException(Exception ex)
        => ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException;

    private static IDisposable? Acquire(IFlowerRackSellAttemptStore store)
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

    private static FlowerRackSellAttemptFileRead? Read(IFlowerRackSellAttemptStore store)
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

    private static bool TryWriteVerified(IFlowerRackSellAttemptStore store, FlowerRackSellAttemptLedger state)
    {
        try
        {
            store.Write(state);
            var read = store.Read();
            return read.Status == FlowerRackSellAttemptFileStatus.Valid && read.Ledger is not null && read.Ledger.Equals(state);
        }
        catch (Exception ex) when (IsExpectedStoreException(ex))
        { return false; }
    }
}
