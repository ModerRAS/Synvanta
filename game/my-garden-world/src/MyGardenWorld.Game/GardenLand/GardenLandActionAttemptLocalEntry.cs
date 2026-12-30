using MyGardenWorld.Rules.GardenLand;

namespace MyGardenWorld.Game.GardenLand;

public sealed class GardenLandActionAttemptLocalEntry
{
    private readonly IGardenLandActionAttemptStore _live;
    private readonly IGardenLandActionAttemptArchiveResolver _archives;

    public GardenLandActionAttemptLocalEntry(IGardenLandActionAttemptStore live, IGardenLandActionAttemptArchiveResolver archives)
    {
        _live = live ?? throw new ArgumentNullException(nameof(live));
        _archives = archives ?? throw new ArgumentNullException(nameof(archives));
    }

    public GardenLandActionAttemptArchiveCoordinator.ArchiveOutcome Archive(string? currentDayKey)
        => GardenLandActionAttemptArchiveCoordinator.Archive(_live, _archives.ForMonth, currentDayKey);

    public GardenLandActionAttemptCoordinator.CoordinatorOutcome ReserveNext(string dayKey, GardenLandActionKind action, long landId, long flowerId, long sentUnixMs, out long attemptId)
    {
        attemptId = 0;
        if (!GardenLandActionAttemptRules.IsValidDayKey(dayKey) || landId < 1 || sentUnixMs < 0
            || action is < GardenLandActionKind.Water or > GardenLandActionKind.SpeedUpFree
            || (action == GardenLandActionKind.Plant ? flowerId <= 0 : flowerId != 0))
            return GardenLandActionAttemptCoordinator.CoordinatorOutcome.Unavailable;
        var liveLease = Acquire(_live);
        if (liveLease is null) return GardenLandActionAttemptCoordinator.CoordinatorOutcome.Unavailable;
        var shardLeases = new List<IDisposable>();
        try
        {
            var shards = new List<(string MonthKey, IGardenLandActionAttemptStore Store)>();
            foreach (var monthKey in _archives.KnownMonthKeys().OrderBy(k => k, StringComparer.Ordinal))
            {
                var shard = _archives.ForMonth(monthKey);
                if (shard is null) return GardenLandActionAttemptCoordinator.CoordinatorOutcome.Unavailable;
                var lease = Acquire(shard);
                if (lease is null) return GardenLandActionAttemptCoordinator.CoordinatorOutcome.Unavailable;
                shardLeases.Add(lease);
                shards.Add((monthKey, shard));
            }

            var liveRead = Read(_live);
            if (liveRead is null || liveRead.Status == GardenLandActionAttemptFileStatus.Invalid
                || (liveRead.Status == GardenLandActionAttemptFileStatus.Valid && liveRead.Ledger is null))
                return GardenLandActionAttemptCoordinator.CoordinatorOutcome.Unavailable;
            if (liveRead.Ledger is not null && !GardenLandActionAttemptRules.IsValid(liveRead.Ledger)) return GardenLandActionAttemptCoordinator.CoordinatorOutcome.Unavailable;
            long max = liveRead.Ledger is { Entries.Length: > 0 } ? liveRead.Ledger.Entries.Max(e => e.AttemptId) : 0;
            var shardLedgers = new List<GardenLandActionAttemptLedger?>();
            foreach (var (_, shard) in shards)
            {
                var shardRead = Read(shard);
                if (shardRead is null || shardRead.Status == GardenLandActionAttemptFileStatus.Invalid
                    || (shardRead.Status == GardenLandActionAttemptFileStatus.Valid && shardRead.Ledger is null))
                    return GardenLandActionAttemptCoordinator.CoordinatorOutcome.Unavailable;
                if (shardRead.Ledger is not null)
                {
                    if (!GardenLandActionAttemptRules.IsValid(shardRead.Ledger, GardenLandActionAttemptRules.MaxArchivedAttemptsPerMonth)) return GardenLandActionAttemptCoordinator.CoordinatorOutcome.Unavailable;
                    if (shardRead.Ledger.Entries.Any(e => e.Phase is not (GardenLandActionAttemptPhase.Confirmed or GardenLandActionAttemptPhase.Rejected))) return GardenLandActionAttemptCoordinator.CoordinatorOutcome.Unavailable;
                    shardLedgers.Add(shardRead.Ledger);
                    if (shardRead.Ledger.Entries.Length > 0) max = Math.Max(max, shardRead.Ledger.Entries.Max(e => e.AttemptId));
                }
                else shardLedgers.Add(null);
            }

            var liveLedger = liveRead.Ledger ?? GardenLandActionAttemptLedger.Empty;
            if (liveLedger.Entries.Any(e => e.DayKey == dayKey && e.Action == action && e.LandId == landId))
                return GardenLandActionAttemptCoordinator.CoordinatorOutcome.LandActionDayAlreadyAttempted;
            foreach (var shardLedger in shardLedgers)
            {
                if (shardLedger is not null && shardLedger.Entries.Any(e => e.DayKey == dayKey && e.Action == action && e.LandId == landId))
                    return GardenLandActionAttemptCoordinator.CoordinatorOutcome.LandActionDayAlreadyAttempted;
            }
            if (max == long.MaxValue) return GardenLandActionAttemptCoordinator.CoordinatorOutcome.Unavailable;

            var nextId = max + 1;
            var transition = GardenLandActionAttemptRules.Reserve(liveLedger, nextId, dayKey, action, landId, flowerId, sentUnixMs);
            if (!transition.Accepted)
            {
                return transition.Reason switch
                {
                    "garden-land-action-attempt-id-already-recorded" => GardenLandActionAttemptCoordinator.CoordinatorOutcome.AlreadyRecorded,
                    "garden-land-action-attempt-id-not-increasing" => GardenLandActionAttemptCoordinator.CoordinatorOutcome.IdNotIncreasing,
                    "garden-land-action-attempt-land-action-day-already-attempted" => GardenLandActionAttemptCoordinator.CoordinatorOutcome.LandActionDayAlreadyAttempted,
                    _ => GardenLandActionAttemptCoordinator.CoordinatorOutcome.Unavailable,
                };
            }
            if (!TryWriteVerified(_live, transition.State)) return GardenLandActionAttemptCoordinator.CoordinatorOutcome.Unavailable;
            attemptId = nextId;
            return GardenLandActionAttemptCoordinator.CoordinatorOutcome.Reserved;
        }
        catch (Exception)
        {
            return GardenLandActionAttemptCoordinator.CoordinatorOutcome.Unavailable;
        }
        finally
        {
            for (var i = shardLeases.Count - 1; i >= 0; i--) shardLeases[i].Dispose();
            liveLease.Dispose();
        }
    }

    private static bool IsExpectedStoreException(Exception ex)
        => ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException;

    private static IDisposable? Acquire(IGardenLandActionAttemptStore store)
    {
        try { return store.TryAcquireExclusiveLease(out _); }
        catch (Exception ex) when (IsExpectedStoreException(ex)) { return null; }
    }

    private static GardenLandActionAttemptFileRead? Read(IGardenLandActionAttemptStore store)
    {
        try { return store.Read(); }
        catch (Exception ex) when (IsExpectedStoreException(ex)) { return null; }
    }

    private static bool TryWriteVerified(IGardenLandActionAttemptStore store, GardenLandActionAttemptLedger state)
    {
        try
        {
            store.Write(state);
            var read = store.Read();
            return read.Status == GardenLandActionAttemptFileStatus.Valid && read.Ledger is not null && read.Ledger.Equals(state);
        }
        catch (Exception ex) when (IsExpectedStoreException(ex)) { return false; }
    }
}
