using MyGardenWorld.Rules.ResidentOrders;

namespace MyGardenWorld.Game.ResidentOrders;

public sealed class ResidentOrderSubmitAttemptLocalEntry
{
    private readonly IResidentOrderSubmitAttemptStore _live;
    private readonly IResidentOrderSubmitAttemptArchiveResolver _archives;

    public ResidentOrderSubmitAttemptLocalEntry(IResidentOrderSubmitAttemptStore live, IResidentOrderSubmitAttemptArchiveResolver archives)
    {
        _live = live ?? throw new ArgumentNullException(nameof(live));
        _archives = archives ?? throw new ArgumentNullException(nameof(archives));
    }

    public ResidentOrderSubmitAttemptArchiveCoordinator.ArchiveOutcome Archive(string? currentDayKey)
        => ResidentOrderSubmitAttemptArchiveCoordinator.Archive(_live, _archives.ForMonth, currentDayKey);

    public ResidentOrderSubmitAttemptCoordinator.CoordinatorOutcome ReserveNext(string dayKey, long boxId, string orderId, long sentUnixMs, out long attemptId)
    {
        attemptId = 0;
        if (!ResidentOrderSubmitAttemptRules.IsValidDayKey(dayKey) || boxId < 1 || string.IsNullOrWhiteSpace(orderId) || sentUnixMs < 0)
            return ResidentOrderSubmitAttemptCoordinator.CoordinatorOutcome.Unavailable;
        var liveLease = Acquire(_live);
        if (liveLease is null) return ResidentOrderSubmitAttemptCoordinator.CoordinatorOutcome.Unavailable;
        var shardLeases = new List<IDisposable>();
        try
        {
            var shards = new List<(string MonthKey, IResidentOrderSubmitAttemptStore Store)>();
            foreach (var monthKey in _archives.KnownMonthKeys().OrderBy(k => k, StringComparer.Ordinal))
            {
                var shard = _archives.ForMonth(monthKey);
                if (shard is null) return ResidentOrderSubmitAttemptCoordinator.CoordinatorOutcome.Unavailable;
                var lease = Acquire(shard);
                if (lease is null) return ResidentOrderSubmitAttemptCoordinator.CoordinatorOutcome.Unavailable;
                shardLeases.Add(lease);
                shards.Add((monthKey, shard));
            }

            var liveRead = Read(_live);
            if (liveRead is null || liveRead.Status == ResidentOrderSubmitAttemptFileStatus.Invalid
                || (liveRead.Status == ResidentOrderSubmitAttemptFileStatus.Valid && liveRead.Ledger is null))
                return ResidentOrderSubmitAttemptCoordinator.CoordinatorOutcome.Unavailable;
            if (liveRead.Ledger is not null && !ResidentOrderSubmitAttemptRules.IsValid(liveRead.Ledger)) return ResidentOrderSubmitAttemptCoordinator.CoordinatorOutcome.Unavailable;
            long max = liveRead.Ledger is { Entries.Length: > 0 } ? liveRead.Ledger.Entries.Max(e => e.AttemptId) : 0;
            var shardLedgers = new List<ResidentOrderSubmitAttemptLedger?>();
            foreach (var (_, shard) in shards)
            {
                var shardRead = Read(shard);
                if (shardRead is null || shardRead.Status == ResidentOrderSubmitAttemptFileStatus.Invalid
                    || (shardRead.Status == ResidentOrderSubmitAttemptFileStatus.Valid && shardRead.Ledger is null))
                    return ResidentOrderSubmitAttemptCoordinator.CoordinatorOutcome.Unavailable;
                if (shardRead.Ledger is not null)
                {
                    if (!ResidentOrderSubmitAttemptRules.IsValid(shardRead.Ledger, ResidentOrderSubmitAttemptRules.MaxArchivedAttemptsPerMonth)) return ResidentOrderSubmitAttemptCoordinator.CoordinatorOutcome.Unavailable;
                    if (shardRead.Ledger.Entries.Any(e => e.Phase is not (ResidentOrderSubmitAttemptPhase.Confirmed or ResidentOrderSubmitAttemptPhase.Rejected))) return ResidentOrderSubmitAttemptCoordinator.CoordinatorOutcome.Unavailable;
                    shardLedgers.Add(shardRead.Ledger);
                    if (shardRead.Ledger.Entries.Length > 0) max = Math.Max(max, shardRead.Ledger.Entries.Max(e => e.AttemptId));
                }
                else shardLedgers.Add(null);
            }

            var liveLedger = liveRead.Ledger ?? ResidentOrderSubmitAttemptLedger.Empty;
            if (liveLedger.Entries.Any(e => e.DayKey == dayKey && e.BoxId == boxId && e.OrderId == orderId))
                return ResidentOrderSubmitAttemptCoordinator.CoordinatorOutcome.OrderDayAlreadyAttempted;
            foreach (var shardLedger in shardLedgers)
            {
                if (shardLedger is not null && shardLedger.Entries.Any(e => e.DayKey == dayKey && e.BoxId == boxId && e.OrderId == orderId))
                    return ResidentOrderSubmitAttemptCoordinator.CoordinatorOutcome.OrderDayAlreadyAttempted;
            }
            if (max == long.MaxValue) return ResidentOrderSubmitAttemptCoordinator.CoordinatorOutcome.Unavailable;

            var nextId = max + 1;
            var transition = ResidentOrderSubmitAttemptRules.Reserve(liveLedger, nextId, dayKey, boxId, orderId, sentUnixMs);
            if (!transition.Accepted)
            {
                return transition.Reason switch
                {
                    "resident-order-submit-attempt-id-already-recorded" => ResidentOrderSubmitAttemptCoordinator.CoordinatorOutcome.AlreadyRecorded,
                    "resident-order-submit-attempt-id-not-increasing" => ResidentOrderSubmitAttemptCoordinator.CoordinatorOutcome.IdNotIncreasing,
                    "resident-order-submit-attempt-order-day-already-attempted" => ResidentOrderSubmitAttemptCoordinator.CoordinatorOutcome.OrderDayAlreadyAttempted,
                    _ => ResidentOrderSubmitAttemptCoordinator.CoordinatorOutcome.Unavailable,
                };
            }
            if (!TryWriteVerified(_live, transition.State!)) return ResidentOrderSubmitAttemptCoordinator.CoordinatorOutcome.Unavailable;
            attemptId = nextId;
            return ResidentOrderSubmitAttemptCoordinator.CoordinatorOutcome.Reserved;
        }
        catch (Exception)
        {
            return ResidentOrderSubmitAttemptCoordinator.CoordinatorOutcome.Unavailable;
        }
        finally
        {
            for (var i = shardLeases.Count - 1; i >= 0; i--) shardLeases[i].Dispose();
            liveLease.Dispose();
        }
    }

    private static bool IsExpectedStoreException(Exception ex)
        => ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException;

    private static IDisposable? Acquire(IResidentOrderSubmitAttemptStore store)
    {
        try { return store.TryAcquireExclusiveLease(out _); }
        catch (Exception ex) when (IsExpectedStoreException(ex)) { return null; }
    }

    private static ResidentOrderSubmitAttemptFileRead? Read(IResidentOrderSubmitAttemptStore store)
    {
        try { return store.Read(); }
        catch (Exception ex) when (IsExpectedStoreException(ex)) { return null; }
    }

    private static bool TryWriteVerified(IResidentOrderSubmitAttemptStore store, ResidentOrderSubmitAttemptLedger state)
    {
        try
        {
            store.Write(state);
            var read = store.Read();
            return read.Status == ResidentOrderSubmitAttemptFileStatus.Valid && read.Ledger is not null && read.Ledger.Entries.SequenceEqual(state.Entries);
        }
        catch (Exception ex) when (IsExpectedStoreException(ex)) { return false; }
    }
}
