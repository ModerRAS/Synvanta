using MyGardenWorld.Rules.FlowerRack;

namespace MyGardenWorld.Game.FlowerRack;

public sealed class FlowerArtFirstShareLocalEntry
{
    private readonly IFlowerArtFirstShareStore _live;
    private readonly IFlowerArtFirstShareArchiveResolver _archives;

    public FlowerArtFirstShareLocalEntry(IFlowerArtFirstShareStore live, IFlowerArtFirstShareArchiveResolver archives)
    {
        _live = live ?? throw new ArgumentNullException(nameof(live));
        _archives = archives ?? throw new ArgumentNullException(nameof(archives));
    }

    public FlowerArtFirstShareArchiveCoordinator.ArchiveOutcome Archive(string? currentDayKey)
        => FlowerArtFirstShareArchiveCoordinator.Archive(_live, _archives.ForMonth, currentDayKey);

    public FlowerArtFirstShareCoordinator.CoordinatorOutcome ReserveNext(string dayKey, long flowerArtId, int cycleAttempts, out long attemptId)
    {
        attemptId = 0;
        if (!FlowerArtFirstShareRules.IsValidDayKey(dayKey) || flowerArtId < 1 || cycleAttempts < 0)
            return FlowerArtFirstShareCoordinator.CoordinatorOutcome.Unavailable;
        var liveLease = Acquire(_live);
        if (liveLease is null) return FlowerArtFirstShareCoordinator.CoordinatorOutcome.Unavailable;
        var shardLeases = new List<IDisposable>();
        try
        {
            var shards = new List<(string MonthKey, IFlowerArtFirstShareStore Store)>();
            foreach (var monthKey in _archives.KnownMonthKeys().OrderBy(k => k, StringComparer.Ordinal))
            {
                var shard = _archives.ForMonth(monthKey);
                if (shard is null) return FlowerArtFirstShareCoordinator.CoordinatorOutcome.Unavailable;
                var lease = Acquire(shard);
                if (lease is null) return FlowerArtFirstShareCoordinator.CoordinatorOutcome.Unavailable;
                shardLeases.Add(lease);
                shards.Add((monthKey, shard));
            }

            var liveRead = Read(_live);
            if (liveRead is null || liveRead.Status == FlowerArtFirstShareFileStatus.Invalid
                || (liveRead.Status == FlowerArtFirstShareFileStatus.Valid && liveRead.Ledger is null))
                return FlowerArtFirstShareCoordinator.CoordinatorOutcome.Unavailable;
            if (liveRead.Ledger is not null && !FlowerArtFirstShareRules.IsValid(liveRead.Ledger)) return FlowerArtFirstShareCoordinator.CoordinatorOutcome.Unavailable;
            long max = liveRead.Ledger is { Entries.Length: > 0 } ? liveRead.Ledger.Entries.Max(e => e.AttemptId) : 0;
            var shardLedgers = new List<FlowerArtFirstShareLedger?>();
            foreach (var (_, shard) in shards)
            {
                var shardRead = Read(shard);
                if (shardRead is null || shardRead.Status == FlowerArtFirstShareFileStatus.Invalid
                    || (shardRead.Status == FlowerArtFirstShareFileStatus.Valid && shardRead.Ledger is null))
                    return FlowerArtFirstShareCoordinator.CoordinatorOutcome.Unavailable;
                if (shardRead.Ledger is not null)
                {
                    if (!FlowerArtFirstShareRules.IsValid(shardRead.Ledger, FlowerArtFirstShareRules.MaxArchivedAttemptsPerMonth)) return FlowerArtFirstShareCoordinator.CoordinatorOutcome.Unavailable;
                    if (shardRead.Ledger.Entries.Any(e => e.Phase is not (FlowerArtFirstSharePhase.Confirmed or FlowerArtFirstSharePhase.Rejected))) return FlowerArtFirstShareCoordinator.CoordinatorOutcome.Unavailable;
                    shardLedgers.Add(shardRead.Ledger);
                    if (shardRead.Ledger.Entries.Length > 0) max = Math.Max(max, shardRead.Ledger.Entries.Max(e => e.AttemptId));
                }
                else shardLedgers.Add(null);
            }

            var liveLedger = liveRead.Ledger ?? FlowerArtFirstShareLedger.Empty;
            if (liveLedger.Entries.Any(e => e.DayKey == dayKey && e.FlowerArtId == flowerArtId))
                return FlowerArtFirstShareCoordinator.CoordinatorOutcome.AlreadyRecorded;
            foreach (var shardLedger in shardLedgers)
            {
                if (shardLedger is not null && shardLedger.Entries.Any(e => e.DayKey == dayKey && e.FlowerArtId == flowerArtId))
                    return FlowerArtFirstShareCoordinator.CoordinatorOutcome.AlreadyRecorded;
            }
            if (max == long.MaxValue) return FlowerArtFirstShareCoordinator.CoordinatorOutcome.Unavailable;

            var nextId = max + 1;
            var transition = FlowerArtFirstShareRules.Reserve(liveLedger, nextId, dayKey, flowerArtId, cycleAttempts);
            if (!transition.Accepted)
            {
                return transition.Reason switch
                {
                    "flower-art-first-share-already-recorded" or "flower-art-first-share-attempt-id-already-recorded" => FlowerArtFirstShareCoordinator.CoordinatorOutcome.AlreadyRecorded,
                    _ => FlowerArtFirstShareCoordinator.CoordinatorOutcome.Unavailable,
                };
            }
            if (!TryWriteVerified(_live, transition.State!)) return FlowerArtFirstShareCoordinator.CoordinatorOutcome.Unavailable;
            attemptId = nextId;
            return FlowerArtFirstShareCoordinator.CoordinatorOutcome.Reserved;
        }
        catch (Exception)
        {
            return FlowerArtFirstShareCoordinator.CoordinatorOutcome.Unavailable;
        }
        finally
        {
            for (var i = shardLeases.Count - 1; i >= 0; i--) shardLeases[i].Dispose();
            liveLease.Dispose();
        }
    }

    private static bool IsExpectedStoreException(Exception ex)
        => ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException;

    private static IDisposable? Acquire(IFlowerArtFirstShareStore store)
    {
        try { return store.TryAcquireExclusiveLease(out _); }
        catch (Exception ex) when (IsExpectedStoreException(ex)) { return null; }
    }

    private static FlowerArtFirstShareFileRead? Read(IFlowerArtFirstShareStore store)
    {
        try { return store.Read(); }
        catch (Exception ex) when (IsExpectedStoreException(ex)) { return null; }
    }

    private static bool TryWriteVerified(IFlowerArtFirstShareStore store, FlowerArtFirstShareLedger state)
    {
        try
        {
            store.Write(state);
            var read = store.Read();
            return read.Status == FlowerArtFirstShareFileStatus.Valid && read.Ledger is not null && read.Ledger.Entries.SequenceEqual(state.Entries);
        }
        catch (Exception ex) when (IsExpectedStoreException(ex)) { return false; }
    }
}
