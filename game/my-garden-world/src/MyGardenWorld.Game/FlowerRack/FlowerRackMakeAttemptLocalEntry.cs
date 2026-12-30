using MyGardenWorld.Rules.FlowerRack;

namespace MyGardenWorld.Game.FlowerRack;

public sealed class FlowerRackMakeAttemptLocalEntry
{
    private readonly IFlowerRackMakeAttemptStore _live;
    private readonly IFlowerRackMakeAttemptArchiveResolver _archives;

    public FlowerRackMakeAttemptLocalEntry(IFlowerRackMakeAttemptStore live, IFlowerRackMakeAttemptArchiveResolver archives)
    {
        _live = live ?? throw new ArgumentNullException(nameof(live));
        _archives = archives ?? throw new ArgumentNullException(nameof(archives));
    }

    public FlowerRackMakeAttemptArchiveCoordinator.ArchiveOutcome Archive(string? currentDayKey)
        => FlowerRackMakeAttemptArchiveCoordinator.Archive(_live, _archives.ForMonth, currentDayKey);

    public FlowerRackMakeAttemptCoordinator.CoordinatorOutcome ReserveNext(string dayKey, long artId, long sentUnixMs, out long attemptId)
    {
        attemptId = 0;
        if (!FlowerRackMakeAttemptRules.IsValidDayKey(dayKey) || artId < 1 || sentUnixMs < 0)
            return FlowerRackMakeAttemptCoordinator.CoordinatorOutcome.Unavailable;
        var liveLease = Acquire(_live);
        if (liveLease is null) return FlowerRackMakeAttemptCoordinator.CoordinatorOutcome.Unavailable;
        var shardLeases = new List<IDisposable>();
        try
        {
            var shards = new List<(string MonthKey, IFlowerRackMakeAttemptStore Store)>();
            foreach (var monthKey in _archives.KnownMonthKeys().OrderBy(k => k, StringComparer.Ordinal))
            {
                var shard = _archives.ForMonth(monthKey);
                if (shard is null) return FlowerRackMakeAttemptCoordinator.CoordinatorOutcome.Unavailable;
                var lease = Acquire(shard);
                if (lease is null) return FlowerRackMakeAttemptCoordinator.CoordinatorOutcome.Unavailable;
                shardLeases.Add(lease);
                shards.Add((monthKey, shard));
            }

            var liveRead = Read(_live);
            if (liveRead is null || liveRead.Status == FlowerRackMakeAttemptFileStatus.Invalid
                || (liveRead.Status == FlowerRackMakeAttemptFileStatus.Valid && liveRead.Ledger is null))
                return FlowerRackMakeAttemptCoordinator.CoordinatorOutcome.Unavailable;
            if (liveRead.Ledger is not null && !FlowerRackMakeAttemptRules.IsValid(liveRead.Ledger)) return FlowerRackMakeAttemptCoordinator.CoordinatorOutcome.Unavailable;
            long max = liveRead.Ledger is { Entries.Length: > 0 } ? liveRead.Ledger.Entries.Max(e => e.AttemptId) : 0;
            var shardLedgers = new List<FlowerRackMakeAttemptLedger?>();
            foreach (var (_, shard) in shards)
            {
                var shardRead = Read(shard);
                if (shardRead is null || shardRead.Status == FlowerRackMakeAttemptFileStatus.Invalid
                    || (shardRead.Status == FlowerRackMakeAttemptFileStatus.Valid && shardRead.Ledger is null))
                    return FlowerRackMakeAttemptCoordinator.CoordinatorOutcome.Unavailable;
                if (shardRead.Ledger is not null)
                {
                    if (!FlowerRackMakeAttemptRules.IsValid(shardRead.Ledger, FlowerRackMakeAttemptRules.MaxArchivedAttemptsPerMonth)) return FlowerRackMakeAttemptCoordinator.CoordinatorOutcome.Unavailable;
                    if (shardRead.Ledger.Entries.Any(e => e.Phase is not (FlowerRackMakeAttemptPhase.Confirmed or FlowerRackMakeAttemptPhase.Rejected))) return FlowerRackMakeAttemptCoordinator.CoordinatorOutcome.Unavailable;
                    shardLedgers.Add(shardRead.Ledger);
                    if (shardRead.Ledger.Entries.Length > 0) max = Math.Max(max, shardRead.Ledger.Entries.Max(e => e.AttemptId));
                }
                else shardLedgers.Add(null);
            }

            var liveLedger = liveRead.Ledger ?? FlowerRackMakeAttemptLedger.Empty;
            if (liveLedger.Entries.Any(e => e.DayKey == dayKey && e.ArtId == artId))
                return FlowerRackMakeAttemptCoordinator.CoordinatorOutcome.ArtDayAlreadyAttempted;
            foreach (var shardLedger in shardLedgers)
            {
                if (shardLedger is not null && shardLedger.Entries.Any(e => e.DayKey == dayKey && e.ArtId == artId))
                    return FlowerRackMakeAttemptCoordinator.CoordinatorOutcome.ArtDayAlreadyAttempted;
            }
            if (max == long.MaxValue) return FlowerRackMakeAttemptCoordinator.CoordinatorOutcome.Unavailable;

            var nextId = max + 1;
            var transition = FlowerRackMakeAttemptRules.Reserve(liveLedger, nextId, dayKey, artId, sentUnixMs);
            if (!transition.Accepted)
            {
                return transition.Reason switch
                {
                    "flower-rack-make-attempt-duplicate-attempt-id" => FlowerRackMakeAttemptCoordinator.CoordinatorOutcome.AlreadyRecorded,
                    "flower-rack-make-attempt-id-not-increasing" => FlowerRackMakeAttemptCoordinator.CoordinatorOutcome.IdNotIncreasing,
                    "flower-rack-make-attempt-art-day-already-attempted" => FlowerRackMakeAttemptCoordinator.CoordinatorOutcome.ArtDayAlreadyAttempted,
                    _ => FlowerRackMakeAttemptCoordinator.CoordinatorOutcome.Unavailable,
                };
            }
            if (!TryWriteVerified(_live, transition.State!)) return FlowerRackMakeAttemptCoordinator.CoordinatorOutcome.Unavailable;
            attemptId = nextId;
            return FlowerRackMakeAttemptCoordinator.CoordinatorOutcome.Reserved;
        }
        catch (Exception)
        {
            return FlowerRackMakeAttemptCoordinator.CoordinatorOutcome.Unavailable;
        }
        finally
        {
            for (var i = shardLeases.Count - 1; i >= 0; i--) shardLeases[i].Dispose();
            liveLease.Dispose();
        }
    }

    private static bool IsExpectedStoreException(Exception ex)
        => ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException;

    private static IDisposable? Acquire(IFlowerRackMakeAttemptStore store)
    {
        try { return store.TryAcquireExclusiveLease(out _); }
        catch (Exception ex) when (IsExpectedStoreException(ex)) { return null; }
    }

    private static FlowerRackMakeAttemptFileRead? Read(IFlowerRackMakeAttemptStore store)
    {
        try { return store.Read(); }
        catch (Exception ex) when (IsExpectedStoreException(ex)) { return null; }
    }

    private static bool TryWriteVerified(IFlowerRackMakeAttemptStore store, FlowerRackMakeAttemptLedger state)
    {
        try
        {
            store.Write(state);
            var read = store.Read();
            return read.Status == FlowerRackMakeAttemptFileStatus.Valid && read.Ledger is not null && read.Ledger.Entries.SequenceEqual(state.Entries);
        }
        catch (Exception ex) when (IsExpectedStoreException(ex)) { return false; }
    }
}
