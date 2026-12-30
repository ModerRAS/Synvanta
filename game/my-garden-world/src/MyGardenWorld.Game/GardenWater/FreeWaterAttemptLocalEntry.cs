using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.GardenWater;

namespace MyGardenWorld.Game.GardenWater;

/// <summary>
/// Default-off local entry for the free-water attempt ledger: it allocates the next attempt id
/// across the live ledger and every known monthly archive shard, reserves that id in the live
/// ledger under one lease set, and archives terminal prior-day entries on explicit request.
/// It never sends a request, observes a receipt, advances a phase or runs on a timer; callers
/// invoke it explicitly. The live lease is taken first, then each known shard lease in ascending
/// month order; every store is read exactly once while the leases are held. Any invalid store,
/// busy lease or duplicate business key reports Unavailable (or the Coordinator's duplicate
/// outcome) without writing. The next id is the maximum AttemptId over the live ledger and all
/// shards plus one; long.MaxValue overflow reports Unavailable.
/// </summary>
public sealed class FreeWaterAttemptLocalEntry
{
    private readonly IFreeWaterAttemptStore _live;
    private readonly IFreeWaterAttemptArchiveResolver _archives;

    public FreeWaterAttemptLocalEntry(IFreeWaterAttemptStore live, IFreeWaterAttemptArchiveResolver archives)
    {
        _live = live ?? throw new ArgumentNullException(nameof(live));
        _archives = archives ?? throw new ArgumentNullException(nameof(archives));
    }

    public FreeWaterAttemptArchiveCoordinator.ArchiveOutcome Archive(string? currentDayKey)
        => FreeWaterAttemptArchiveCoordinator.Archive(_live, _archives.ForMonth, currentDayKey);

    public FreeWaterAttemptCoordinator.CoordinatorOutcome ReserveNext(string? dayKey, long slotIndex, long sentUnixMs, out long attemptId)
    {
        attemptId = 0;
        if (!FreeWaterAttemptRules.IsValidDayKey(dayKey) || slotIndex < 0 || sentUnixMs < 0)
            return FreeWaterAttemptCoordinator.CoordinatorOutcome.Unavailable;
        var shardLeases = new List<ILedgerLease?>();
        try
        {
            using var liveLease = _live.TryAcquireExclusiveLease(out _);
            if (liveLease is null) return FreeWaterAttemptCoordinator.CoordinatorOutcome.Unavailable;
            var months = _archives.KnownMonthKeys().OrderBy(m => m, StringComparer.Ordinal).ToArray();
            var shards = new List<(string Month, IFreeWaterAttemptStore Store, FreeWaterAttemptLedger Ledger)>();
            foreach (var month in months)
            {
                var shard = _archives.ForMonth(month);
                if (shard is null) return FreeWaterAttemptCoordinator.CoordinatorOutcome.Unavailable;
                var lease = shard.TryAcquireExclusiveLease(out _);
                if (lease is null) return FreeWaterAttemptCoordinator.CoordinatorOutcome.Unavailable;
                shardLeases.Add(lease);
                var read = shard.Read();
                if (read.Status == FreeWaterAttemptFileStatus.Invalid) return FreeWaterAttemptCoordinator.CoordinatorOutcome.Unavailable;
                var shardLedger = read.Ledger ?? FreeWaterAttemptLedger.Empty;
                if (!FreeWaterAttemptRules.IsValid(shardLedger, FreeWaterAttemptRules.MaxArchivedAttemptsPerMonth))
                    return FreeWaterAttemptCoordinator.CoordinatorOutcome.Unavailable;
                if (shardLedger.Entries.Any(e => e.Phase is not (FreeWaterAttemptPhase.Confirmed or FreeWaterAttemptPhase.Rejected)))
                    return FreeWaterAttemptCoordinator.CoordinatorOutcome.Unavailable;
                shards.Add((month, shard, shardLedger));
            }

            var liveRead = _live.Read();
            if (liveRead.Status == FreeWaterAttemptFileStatus.Invalid) return FreeWaterAttemptCoordinator.CoordinatorOutcome.Unavailable;
            var liveLedger = liveRead.Ledger ?? FreeWaterAttemptLedger.Empty;
            if (!FreeWaterAttemptRules.IsValid(liveLedger)) return FreeWaterAttemptCoordinator.CoordinatorOutcome.Unavailable;

            if (liveLedger.Entries.Any(e => e.DayKey == dayKey && e.SlotIndex == slotIndex)
                || shards.Any(s => s.Ledger.Entries.Any(e => e.DayKey == dayKey && e.SlotIndex == slotIndex)))
                return FreeWaterAttemptCoordinator.CoordinatorOutcome.SlotDayAlreadyAttempted;

            var maxId = 0L;
            foreach (var entry in liveLedger.Entries) if (entry.AttemptId > maxId) maxId = entry.AttemptId;
            foreach (var shard in shards) foreach (var entry in shard.Ledger.Entries) if (entry.AttemptId > maxId) maxId = entry.AttemptId;
            if (maxId == long.MaxValue) return FreeWaterAttemptCoordinator.CoordinatorOutcome.Unavailable;
            var nextId = maxId + 1;

            var transition = FreeWaterAttemptRules.Reserve(liveLedger, nextId, dayKey, slotIndex, sentUnixMs);
            if (!transition.Accepted)
            {
                return transition.Reason switch
                {
                    "free-water-attempt-duplicate-attempt-id" => FreeWaterAttemptCoordinator.CoordinatorOutcome.AlreadyRecorded,
                    "free-water-attempt-id-not-increasing" => FreeWaterAttemptCoordinator.CoordinatorOutcome.IdNotIncreasing,
                    "free-water-attempt-slot-day-already-attempted" => FreeWaterAttemptCoordinator.CoordinatorOutcome.SlotDayAlreadyAttempted,
                    _ => FreeWaterAttemptCoordinator.CoordinatorOutcome.Unavailable,
                };
            }
            if (!TryWriteVerified(_live, transition.State!)) return FreeWaterAttemptCoordinator.CoordinatorOutcome.Unavailable;
            attemptId = nextId;
            return FreeWaterAttemptCoordinator.CoordinatorOutcome.Reserved;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            return FreeWaterAttemptCoordinator.CoordinatorOutcome.Unavailable;
        }
        finally
        {
            foreach (var lease in shardLeases) lease?.Dispose();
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
