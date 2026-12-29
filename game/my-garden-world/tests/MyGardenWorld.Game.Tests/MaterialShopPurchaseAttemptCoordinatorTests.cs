using MyGardenWorld.Game.MaterialShop;
using MyGardenWorld.Rules.MaterialShop;
using Xunit;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;

public sealed class MaterialShopPurchaseAttemptCoordinatorTests
{
    private static string NewPath() => Path.Combine(Path.GetTempPath(), "material-shop-purchase-" + Guid.NewGuid().ToString("N") + ".json");

    [Fact]
    public void reserve_pending_confirm_persists()
    {
        var store = new MaterialShopPurchaseAttemptFileStore(NewPath(), new FileSystemLedgerStorage());
        Assert.Equal(MaterialShopPurchaseAttemptCoordinator.CoordinatorOutcome.Reserved,
            MaterialShopPurchaseAttemptCoordinator.Reserve(store, 1, "2026-12-28", 7, 100, 100));
        Assert.Equal(MaterialShopPurchaseAttemptCoordinator.CoordinatorOutcome.Pending,
            MaterialShopPurchaseAttemptCoordinator.MarkPending(store, 1));
        Assert.Equal(MaterialShopPurchaseAttemptCoordinator.CoordinatorOutcome.Confirmed,
            MaterialShopPurchaseAttemptCoordinator.MarkConfirmed(store, 1));
        var read = store.Read();
        Assert.Equal(MaterialShopPurchaseAttemptFileStatus.Valid, read.Status);
        Assert.Equal(new long[] { 7 }, MaterialShopPurchaseAttemptRules.AttemptedShopIdsForDay(read.Ledger, "2026-12-28"));
    }

    [Fact]
    public void same_shop_same_day_blocked()
    {
        var store = new MaterialShopPurchaseAttemptFileStore(NewPath(), new FileSystemLedgerStorage());
        Assert.Equal(MaterialShopPurchaseAttemptCoordinator.CoordinatorOutcome.Reserved,
            MaterialShopPurchaseAttemptCoordinator.Reserve(store, 1, "2026-12-28", 7, 100, 100));
        Assert.Equal(MaterialShopPurchaseAttemptCoordinator.CoordinatorOutcome.ShopDayAlreadyAttempted,
            MaterialShopPurchaseAttemptCoordinator.Reserve(store, 2, "2026-12-28", 7, 100, 200));
        Assert.Equal(MaterialShopPurchaseAttemptCoordinator.CoordinatorOutcome.Reserved,
            MaterialShopPurchaseAttemptCoordinator.Reserve(store, 2, "2026-12-29", 7, 100, 200));
    }

    [Fact]
    public void non_increasing_reserve_rejected_without_writing_bad_file()
    {
        var path = NewPath();
        var store = new MaterialShopPurchaseAttemptFileStore(path, new FileSystemLedgerStorage());
        Assert.Equal(MaterialShopPurchaseAttemptCoordinator.CoordinatorOutcome.Reserved,
            MaterialShopPurchaseAttemptCoordinator.Reserve(store, 5, "2026-12-28", 7, 100, 100));
        var before = File.ReadAllText(path);
        Assert.Equal(MaterialShopPurchaseAttemptCoordinator.CoordinatorOutcome.IdNotIncreasing,
            MaterialShopPurchaseAttemptCoordinator.Reserve(store, 2, "2026-12-28", 8, 50, 200));
        Assert.Equal(before, File.ReadAllText(path));
        Assert.Equal(MaterialShopPurchaseAttemptCoordinator.CoordinatorOutcome.Reserved,
            MaterialShopPurchaseAttemptCoordinator.Reserve(store, 6, "2026-12-28", 8, 50, 200));
        var read = store.Read();
        Assert.Equal(MaterialShopPurchaseAttemptFileStatus.Valid, read.Status);
        Assert.Equal(new long[] { 5, 6 }, read.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Fact]
    public void lock_unknown_and_reject_persist()
    {
        var store = new MaterialShopPurchaseAttemptFileStore(NewPath(), new FileSystemLedgerStorage());
        MaterialShopPurchaseAttemptCoordinator.Reserve(store, 1, "2026-12-28", 7, 100, 100);
        MaterialShopPurchaseAttemptCoordinator.MarkPending(store, 1);
        Assert.Equal(MaterialShopPurchaseAttemptCoordinator.CoordinatorOutcome.LockedUnknown,
            MaterialShopPurchaseAttemptCoordinator.MarkLockedUnknown(store, 1));
        Assert.Equal(new long[] { 7 }, MaterialShopPurchaseAttemptRules.LockedShopIdsForDay(store.Read().Ledger, "2026-12-28"));
        MaterialShopPurchaseAttemptCoordinator.Reserve(store, 2, "2026-12-28", 9, 50, 100);
        MaterialShopPurchaseAttemptCoordinator.MarkPending(store, 2);
        Assert.Equal(MaterialShopPurchaseAttemptCoordinator.CoordinatorOutcome.Rejected,
            MaterialShopPurchaseAttemptCoordinator.MarkRejected(store, 2, MaterialShopPurchaseRejectionCategory.ServerRejected));
    }

    [Fact]
    public void lease_busy_is_unavailable()
    {
        var store = new MaterialShopPurchaseAttemptFileStore(NewPath(), new FileSystemLedgerStorage());
        using var held = store.TryAcquireExclusiveLease(out _);
        Assert.NotNull(held);
        Assert.Equal(MaterialShopPurchaseAttemptCoordinator.CoordinatorOutcome.Unavailable,
            MaterialShopPurchaseAttemptCoordinator.Reserve(store, 1, "2026-12-28", 7, 100, 100));
        Assert.Equal(MaterialShopPurchaseAttemptFileStatus.Missing, store.Read().Status);
    }

    [Fact]
    public void invalid_store_content_is_unavailable()
    {
        var path = NewPath(); File.WriteAllText(path, "garbage");
        var store = new MaterialShopPurchaseAttemptFileStore(path, new FileSystemLedgerStorage());
        Assert.Equal(MaterialShopPurchaseAttemptCoordinator.CoordinatorOutcome.Unavailable,
            MaterialShopPurchaseAttemptCoordinator.Reserve(store, 1, "2026-12-28", 7, 100, 100));
        Assert.Equal("garbage", File.ReadAllText(path));
    }
}