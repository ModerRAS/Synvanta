using MyGardenWorld.Rules.GardenLand;

namespace MyGardenWorld.Game.GardenLand;

public sealed class GardenLandHarvestAttemptLocalEntry
{
    private readonly IGardenLandHarvestAttemptStore _live;
    private readonly IGardenLandHarvestAttemptArchiveResolver _archives;

    public GardenLandHarvestAttemptLocalEntry(IGardenLandHarvestAttemptStore live, IGardenLandHarvestAttemptArchiveResolver archives)
    {
        _live = live ?? throw new ArgumentNullException(nameof(live));
        _archives = archives ?? throw new ArgumentNullException(nameof(archives));
    }

    public GardenLandHarvestAttemptArchiveCoordinator.ArchiveOutcome Archive(string? currentDayKey)
        => GardenLandHarvestAttemptArchiveCoordinator.Archive(_live, _archives.ForMonth, currentDayKey);

    public GardenLandHarvestAttemptCoordinator.CoordinatorOutcome ReserveNext(string dayKey, long landId, long sentUnixMs, out long attemptId)
    {
        attemptId = 0;
        if (!GardenLandHarvestAttemptRules.IsValidDayKey(dayKey) || landId < 1 || sentUnixMs < 0)
            return GardenLandHarvestAttemptCoordinator.CoordinatorOutcome.Unavailable;
        var liveLease = Acquire(_live);
        if (liveLease is null) return GardenLandHarvestAttemptCoordinator.CoordinatorOutcome.Unavailable;
        var shardLeases = new List<IDisposable>();
        try
        {
            var shards = new List<(string MonthKey, IGardenLandHarvestAttemptStore Store)>();
            foreach (var monthKey in _archives.KnownMonthKeys().OrderBy(k => k, StringComparer.Ordinal))
            {
                var shard = _archives.ForMonth(monthKey);
                if (shard is null) return GardenLandHarvestAttemptCoordinator.CoordinatorOutcome.Unavailable;
                var lease = Acquire(shard);
                if (lease is null) return GardenLandHarvestAttemptCoordinator.CoordinatorOutcome.Unavailable;
                shardLeases.Add(lease);
                shards.Add((monthKey, shard));
            }

            var liveRead = Read(_live);
            if (liveRead is null || liveRead.Status == GardenLandHarvestAttemptFileStatus.Invalid
                || (liveRead.Status == GardenLandHarvestAttemptFileStatus.Valid && liveRead.Ledger is null))
                return GardenLandHarvestAttemptCoordinator.CoordinatorOutcome.Unavailable;
            if (liveRead.Ledger is not null && !GardenLandHarvestAttemptRules.IsValid(liveRead.Ledger)) return GardenLandHarvestAttemptCoordinator.CoordinatorOutcome.Unavailable;
            long max = liveRead.Ledger is { Entries.Length: > 0 } ? liveRead.Ledger.Entries.Max(e => e.AttemptId) : 0;
            var shardLedgers = new List<GardenLandHarvestAttemptLedger?>();
            foreach (var (_, shard) in shards)
            {
                var shardRead = Read(shard);
                if (shardRead is null || shardRead.Status == GardenLandHarvestAttemptFileStatus.Invalid
                    || (shardRead.Status == GardenLandHarvestAttemptFileStatus.Valid && shardRead.Ledger is null))
                    return GardenLandHarvestAttemptCoordinator.CoordinatorOutcome.Unavailable;
                if (shardRead.Ledger is not null)
                {
                    if (!GardenLandHarvestAttemptRules.IsValid(shardRead.Ledger, GardenLandHarvestAttemptRules.MaxArchivedAttemptsPerMonth)) return GardenLandHarvestAttemptCoordinator.CoordinatorOutcome.Unavailable;
                    if (shardRead.Ledger.Entries.Any(e => e.Phase is not (GardenLandHarvestAttemptPhase.Confirmed or GardenLandHarvestAttemptPhase.Rejected))) return GardenLandHarvestAttemptCoordinator.CoordinatorOutcome.Unavailable;
                    shardLedgers.Add(shardRead.Ledger);
                    if (shardRead.Ledger.Entries.Length > 0) max = Math.Max(max, shardRead.Ledger.Entries.Max(e => e.AttemptId));
                }
                else shardLedgers.Add(null);
            }

            var liveLedger = liveRead.Ledger ?? GardenLandHarvestAttemptLedger.Empty;
            if (liveLedger.Entries.Any(e => e.DayKey == dayKey && e.LandId == landId))
                return GardenLandHarvestAttemptCoordinator.CoordinatorOutcome.LandDayAlreadyAttempted;
            foreach (var shardLedger in shardLedgers)
            {
                if (shardLedger is not null && shardLedger.Entries.Any(e => e.DayKey == dayKey && e.LandId == landId))
                    return GardenLandHarvestAttemptCoordinator.CoordinatorOutcome.LandDayAlreadyAttempted;
            }
            if (max == long.MaxValue) return GardenLandHarvestAttemptCoordinator.CoordinatorOutcome.Unavailable;

            var nextId = max + 1;
            var transition = GardenLandHarvestAttemptRules.Reserve(liveLedger, nextId, dayKey, landId, sentUnixMs);
            if (!transition.Accepted)
            {
                return transition.Reason switch
                {
                    "garden-land-harvest-attempt-id-already-recorded" => GardenLandHarvestAttemptCoordinator.CoordinatorOutcome.AlreadyRecorded,
                    "garden-land-harvest-attempt-id-not-increasing" => GardenLandHarvestAttemptCoordinator.CoordinatorOutcome.IdNotIncreasing,
                    "garden-land-harvest-attempt-land-day-already-attempted" => GardenLandHarvestAttemptCoordinator.CoordinatorOutcome.LandDayAlreadyAttempted,
                    _ => GardenLandHarvestAttemptCoordinator.CoordinatorOutcome.Unavailable,
                };
            }
            if (!TryWriteVerified(_live, transition.State!)) return GardenLandHarvestAttemptCoordinator.CoordinatorOutcome.Unavailable;
            attemptId = nextId;
            return GardenLandHarvestAttemptCoordinator.CoordinatorOutcome.Reserved;
        }
        catch (Exception)
        {
            return GardenLandHarvestAttemptCoordinator.CoordinatorOutcome.Unavailable;
        }
        finally
        {
            for (var i = shardLeases.Count - 1; i >= 0; i--) shardLeases[i].Dispose();
            liveLease.Dispose();
        }
    }

    private static bool IsExpectedStoreException(Exception ex)
        => ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException;

    private static IDisposable? Acquire(IGardenLandHarvestAttemptStore store)
    {
        try { return store.TryAcquireExclusiveLease(out _); }
        catch (Exception ex) when (IsExpectedStoreException(ex)) { return null; }
    }

    private static GardenLandHarvestAttemptFileRead? Read(IGardenLandHarvestAttemptStore store)
    {
        try { return store.Read(); }
        catch (Exception ex) when (IsExpectedStoreException(ex)) { return null; }
    }

    private static bool TryWriteVerified(IGardenLandHarvestAttemptStore store, GardenLandHarvestAttemptLedger state)
    {
        try
        {
            store.Write(state);
            var read = store.Read();
            return read.Status == GardenLandHarvestAttemptFileStatus.Valid && read.Ledger is not null && read.Ledger.Entries.SequenceEqual(state.Entries);
        }
        catch (Exception ex) when (IsExpectedStoreException(ex)) { return false; }
    }
}