using MyGardenWorld.Rules.MaterialShop;

namespace MyGardenWorld.Game.MaterialShop;

public sealed class MaterialShopPurchaseAttemptLocalEntry
{
    private readonly IMaterialShopPurchaseAttemptStore _live;
    private readonly IMaterialShopPurchaseAttemptArchiveResolver _archives;

    public MaterialShopPurchaseAttemptLocalEntry(IMaterialShopPurchaseAttemptStore live, IMaterialShopPurchaseAttemptArchiveResolver archives)
    {
        _live = live ?? throw new ArgumentNullException(nameof(live));
        _archives = archives ?? throw new ArgumentNullException(nameof(archives));
    }

    public MaterialShopPurchaseAttemptArchiveCoordinator.ArchiveOutcome Archive(string? currentDayKey)
        => MaterialShopPurchaseAttemptArchiveCoordinator.Archive(_live, _archives.ForMonth, currentDayKey);

    public MaterialShopPurchaseAttemptCoordinator.CoordinatorOutcome ReserveNext(string dayKey, long shopId, long goldCost, long sentUnixMs, out long attemptId)
    {
        attemptId = 0;
        if (!MaterialShopPurchaseAttemptRules.IsValidDayKey(dayKey) || shopId < 1 || goldCost < 1 || sentUnixMs < 0)
            return MaterialShopPurchaseAttemptCoordinator.CoordinatorOutcome.Unavailable;
        var liveLease = Acquire(_live);
        if (liveLease is null) return MaterialShopPurchaseAttemptCoordinator.CoordinatorOutcome.Unavailable;
        var shardLeases = new List<IDisposable>();
        try
        {
            var shards = new List<(string MonthKey, IMaterialShopPurchaseAttemptStore Store)>();
            foreach (var monthKey in _archives.KnownMonthKeys().OrderBy(k => k, StringComparer.Ordinal))
            {
                var shard = _archives.ForMonth(monthKey);
                if (shard is null) return MaterialShopPurchaseAttemptCoordinator.CoordinatorOutcome.Unavailable;
                var lease = Acquire(shard);
                if (lease is null) return MaterialShopPurchaseAttemptCoordinator.CoordinatorOutcome.Unavailable;
                shardLeases.Add(lease);
                shards.Add((monthKey, shard));
            }

            var liveRead = Read(_live);
            if (liveRead is null || liveRead.Status == MaterialShopPurchaseAttemptFileStatus.Invalid
                || (liveRead.Status == MaterialShopPurchaseAttemptFileStatus.Valid && liveRead.Ledger is null))
                return MaterialShopPurchaseAttemptCoordinator.CoordinatorOutcome.Unavailable;
            if (liveRead.Ledger is not null && !MaterialShopPurchaseAttemptRules.IsValid(liveRead.Ledger)) return MaterialShopPurchaseAttemptCoordinator.CoordinatorOutcome.Unavailable;
            long max = liveRead.Ledger is { Entries.Length: > 0 } ? liveRead.Ledger.Entries.Max(e => e.AttemptId) : 0;
            var shardLedgers = new List<MaterialShopPurchaseAttemptLedger?>();
            foreach (var (_, shard) in shards)
            {
                var shardRead = Read(shard);
                if (shardRead is null || shardRead.Status == MaterialShopPurchaseAttemptFileStatus.Invalid
                    || (shardRead.Status == MaterialShopPurchaseAttemptFileStatus.Valid && shardRead.Ledger is null))
                    return MaterialShopPurchaseAttemptCoordinator.CoordinatorOutcome.Unavailable;
                if (shardRead.Ledger is not null)
                {
                    if (!MaterialShopPurchaseAttemptRules.IsValid(shardRead.Ledger, MaterialShopPurchaseAttemptRules.MaxArchivedAttemptsPerMonth)) return MaterialShopPurchaseAttemptCoordinator.CoordinatorOutcome.Unavailable;
                    if (shardRead.Ledger.Entries.Any(e => e.Phase is not (MaterialShopPurchaseAttemptPhase.Confirmed or MaterialShopPurchaseAttemptPhase.Rejected))) return MaterialShopPurchaseAttemptCoordinator.CoordinatorOutcome.Unavailable;
                    shardLedgers.Add(shardRead.Ledger);
                    if (shardRead.Ledger.Entries.Length > 0) max = Math.Max(max, shardRead.Ledger.Entries.Max(e => e.AttemptId));
                }
                else shardLedgers.Add(null);
            }

            var liveLedger = liveRead.Ledger ?? MaterialShopPurchaseAttemptLedger.Empty;
            if (liveLedger.Entries.Any(e => e.DayKey == dayKey && e.ShopId == shopId))
                return MaterialShopPurchaseAttemptCoordinator.CoordinatorOutcome.ShopDayAlreadyAttempted;
            foreach (var shardLedger in shardLedgers)
            {
                if (shardLedger is not null && shardLedger.Entries.Any(e => e.DayKey == dayKey && e.ShopId == shopId))
                    return MaterialShopPurchaseAttemptCoordinator.CoordinatorOutcome.ShopDayAlreadyAttempted;
            }
            if (max == long.MaxValue) return MaterialShopPurchaseAttemptCoordinator.CoordinatorOutcome.Unavailable;

            var nextId = max + 1;
            var transition = MaterialShopPurchaseAttemptRules.Reserve(liveLedger, nextId, dayKey, shopId, goldCost, sentUnixMs);
            if (!transition.Accepted)
            {
                return transition.Reason switch
                {
                    "material-shop-purchase-attempt-id-already-recorded" => MaterialShopPurchaseAttemptCoordinator.CoordinatorOutcome.AlreadyRecorded,
                    "material-shop-purchase-attempt-id-not-increasing" => MaterialShopPurchaseAttemptCoordinator.CoordinatorOutcome.IdNotIncreasing,
                    "material-shop-purchase-attempt-shop-day-already-attempted" => MaterialShopPurchaseAttemptCoordinator.CoordinatorOutcome.ShopDayAlreadyAttempted,
                    _ => MaterialShopPurchaseAttemptCoordinator.CoordinatorOutcome.Unavailable,
                };
            }
            if (!TryWriteVerified(_live, transition.State!)) return MaterialShopPurchaseAttemptCoordinator.CoordinatorOutcome.Unavailable;
            attemptId = nextId;
            return MaterialShopPurchaseAttemptCoordinator.CoordinatorOutcome.Reserved;
        }
        catch (Exception)
        {
            return MaterialShopPurchaseAttemptCoordinator.CoordinatorOutcome.Unavailable;
        }
        finally
        {
            for (var i = shardLeases.Count - 1; i >= 0; i--) shardLeases[i].Dispose();
            liveLease.Dispose();
        }
    }

    private static bool IsExpectedStoreException(Exception ex)
        => ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException;

    private static IDisposable? Acquire(IMaterialShopPurchaseAttemptStore store)
    {
        try { return store.TryAcquireExclusiveLease(out _); }
        catch (Exception ex) when (IsExpectedStoreException(ex)) { return null; }
    }

    private static MaterialShopPurchaseAttemptFileRead? Read(IMaterialShopPurchaseAttemptStore store)
    {
        try { return store.Read(); }
        catch (Exception ex) when (IsExpectedStoreException(ex)) { return null; }
    }

    private static bool TryWriteVerified(IMaterialShopPurchaseAttemptStore store, MaterialShopPurchaseAttemptLedger state)
    {
        try
        {
            store.Write(state);
            var read = store.Read();
            return read.Status == MaterialShopPurchaseAttemptFileStatus.Valid && read.Ledger is not null && read.Ledger.Entries.SequenceEqual(state.Entries);
        }
        catch (Exception ex) when (IsExpectedStoreException(ex)) { return false; }
    }
}
