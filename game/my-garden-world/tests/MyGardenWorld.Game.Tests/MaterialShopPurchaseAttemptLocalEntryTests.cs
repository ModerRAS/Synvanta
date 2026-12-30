using System.Collections.Immutable;
using MyGardenWorld.Game.MaterialShop;
using MyGardenWorld.Rules.MaterialShop;
using Xunit;

namespace MyGardenWorld.Game.Tests;

public sealed class MaterialShopPurchaseAttemptLocalEntryTests
{
    private static MaterialShopPurchaseAttemptEntry E(long id, string day, long shop, MaterialShopPurchaseAttemptPhase phase, int rejection = -1) =>
        MaterialShopPurchaseAttemptArchiveTestData.Entry(id, day, shop, phase, rejection);

    private static (MaterialShopPurchaseAttemptFakeStore Live, MaterialShopPurchaseAttemptFakeArchiveResolver Resolver, MaterialShopPurchaseAttemptLocalEntry Entry) Setup(params MaterialShopPurchaseAttemptEntry[] liveEntries)
    {
        var live = new MaterialShopPurchaseAttemptFakeStore();
        if (liveEntries.Length > 0) live.Write(new MaterialShopPurchaseAttemptLedger(ImmutableArray.Create(liveEntries)));
        var resolver = new MaterialShopPurchaseAttemptFakeArchiveResolver();
        return (live, resolver, new MaterialShopPurchaseAttemptLocalEntry(live, resolver));
    }

    [Fact]
    public void reserve_next_uses_cross_shard_high_water_above_500()
    {
        var (live, resolver, entry) = Setup(E(3, "2026-12-28", 1, MaterialShopPurchaseAttemptPhase.Reserved));
        resolver.Seed("2026-10", Enumerable.Range(1, 400)
            .Select(i => E(i, "2026-10-01", i, MaterialShopPurchaseAttemptPhase.Confirmed)).ToArray());
        resolver.Seed("2026-11", Enumerable.Range(401, 200)
            .Select(i => E(i, "2026-11-01", i, MaterialShopPurchaseAttemptPhase.Confirmed)).ToArray());
        Assert.Equal(MaterialShopPurchaseAttemptCoordinator.CoordinatorOutcome.Reserved,
            entry.ReserveNext("2026-12-28", 2, 100, 100, out var attemptId));
        Assert.Equal(601, attemptId);
        Assert.Equal(new long[] { 3, 601 }, live.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Fact]
    public void reserve_next_rejects_business_key_already_in_archive()
    {
        var (live, resolver, entry) = Setup();
        resolver.Seed("2026-12", E(1, "2026-12-27", 7, MaterialShopPurchaseAttemptPhase.Confirmed));
        Assert.Equal(MaterialShopPurchaseAttemptCoordinator.CoordinatorOutcome.ShopDayAlreadyAttempted,
            entry.ReserveNext("2026-12-27", 7, 100, 100, out var attemptId));
        Assert.Equal(0, attemptId);
        Assert.Equal(0, live.WriteCount);
    }

    [Fact]
    public void reserve_next_rejects_live_duplicate_without_writing()
    {
        var (live, _, entry) = Setup(E(1, "2026-12-28", 7, MaterialShopPurchaseAttemptPhase.Reserved));
        Assert.Equal(MaterialShopPurchaseAttemptCoordinator.CoordinatorOutcome.ShopDayAlreadyAttempted,
            entry.ReserveNext("2026-12-28", 7, 100, 100, out var attemptId));
        Assert.Equal(0, attemptId);
        Assert.Equal(1, live.WriteCount);
    }

    [Fact]
    public void reserve_next_non_terminal_shard_is_unavailable()
    {
        var (live, resolver, entry) = Setup();
        resolver.Seed("2026-12", E(1, "2026-12-27", 7, MaterialShopPurchaseAttemptPhase.Reserved));
        Assert.Equal(MaterialShopPurchaseAttemptCoordinator.CoordinatorOutcome.Unavailable,
            entry.ReserveNext("2026-12-28", 8, 100, 100, out var attemptId));
        Assert.Equal(0, attemptId);
        Assert.Equal(0, live.WriteCount);
    }

    [Fact]
    public void reserve_next_busy_shard_or_invalid_day_is_unavailable()
    {
        var (live, resolver, entry) = Setup();
        resolver.Seed("2026-12", E(1, "2026-12-27", 7, MaterialShopPurchaseAttemptPhase.Confirmed));
        using var held = resolver.StoreFor("2026-12").TryAcquireExclusiveLease(out _);
        Assert.NotNull(held);
        Assert.Equal(MaterialShopPurchaseAttemptCoordinator.CoordinatorOutcome.Unavailable,
            entry.ReserveNext("2026-12-28", 8, 100, 100, out var attemptId));
        Assert.Equal(0, attemptId);
        held.Dispose();
        Assert.Equal(MaterialShopPurchaseAttemptCoordinator.CoordinatorOutcome.Unavailable,
            entry.ReserveNext("2026-2-3", 8, 100, 100, out attemptId));
        Assert.Equal(0, attemptId);
        Assert.Equal(0, live.WriteCount);
    }

    [Fact]
    public async System.Threading.Tasks.Task reserve_next_assigns_unique_ids_under_concurrency()
    {
        var (live, _, entry) = Setup();
        var ids = new System.Collections.Concurrent.ConcurrentBag<long>();
        var tasks = Enumerable.Range(1, 20).Select(shop => System.Threading.Tasks.Task.Run(async () =>
        {
            for (var attempt = 0; attempt < 500; attempt++)
            {
                if (entry.ReserveNext("2026-12-28", shop, 100, 100, out var attemptId) == MaterialShopPurchaseAttemptCoordinator.CoordinatorOutcome.Reserved)
                {
                    ids.Add(attemptId);
                    return;
                }
                await System.Threading.Tasks.Task.Delay(2).ConfigureAwait(false);
            }
            throw new InvalidOperationException("ReserveNext never succeeded for shop " + shop);
        })).ToArray();
        await System.Threading.Tasks.Task.WhenAll(tasks);
        Assert.Equal(20, ids.Count);
        Assert.Equal(Enumerable.Range(1, 20).Select(i => (long)i).OrderBy(i => i).ToArray(), ids.OrderBy(i => i).ToArray());
        Assert.Equal(20, live.Ledger!.Entries.Length);
    }

    [Fact]
    public void archive_through_local_entry()
    {
        var (live, resolver, entry) = Setup(
            E(1, "2026-11-30", 1, MaterialShopPurchaseAttemptPhase.Confirmed),
            E(2, "2026-12-28", 2, MaterialShopPurchaseAttemptPhase.Reserved));
        Assert.Equal(MaterialShopPurchaseAttemptArchiveCoordinator.ArchiveOutcome.Archived, entry.Archive("2026-12-28"));
        Assert.Equal(new long[] { 2 }, live.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.Equal(new long[] { 1 }, resolver.StoreFor("2026-11").Ledger!.Entries.Select(e => e.AttemptId).ToArray());
    }
}
