using MyGardenWorld.Game.MaterialShop;
using MyGardenWorld.Rules.MaterialShop;
using Xunit;

using MyGardenWorld.Game.Persistence;

namespace MyGardenWorld.Game.Tests;

public sealed class MaterialShopRefreshAttemptCoordinatorTests
{
    private static (MaterialShopRefreshAttemptCoordinator Coordinator, string Path) NewCoordinator()
    {
        var path = Path.Combine(Path.GetTempPath(), "material-shop-refresh-attempts-" + Guid.NewGuid().ToString("N") + ".json");
        return (new MaterialShopRefreshAttemptCoordinator(new MaterialShopRefreshAttemptFileStore(path, new FileSystemLedgerStorage())), path);
    }

    [Fact]
    public void ReserveOnMissingFileStartsFromEmptyAndPersists()
    {
        var (coordinator, path) = NewCoordinator();
        var result = coordinator.Reserve("2026-12-28", 1, 0, 1);
        Assert.True(result.Success);
        Assert.Equal(MaterialShopRefreshAttemptOperationStatus.Ok, result.Status);
        Assert.True(File.Exists(path));
        var reopened = new MaterialShopRefreshAttemptCoordinator(new MaterialShopRefreshAttemptFileStore(path, new FileSystemLedgerStorage()));
        Assert.False(reopened.Reserve("2026-12-28", 1, 0, 1).Success);
    }

    [Fact]
    public void FullFlowPersistsAcrossReopen()
    {
        var (coordinator, path) = NewCoordinator();
        Assert.True(coordinator.Reserve("2026-12-28", 1, 4, 7).Success);
        Assert.True(coordinator.MarkPending("2026-12-28", 1).Success);
        var reopened = new MaterialShopRefreshAttemptCoordinator(new MaterialShopRefreshAttemptFileStore(path, new FileSystemLedgerStorage()));
        Assert.True(reopened.MarkConfirmed("2026-12-28", 1).Success);
        Assert.False(reopened.MarkPending("2026-12-28", 1).Success);
    }

    [Fact]
    public void LockBusyFailsClosed()
    {
        var (coordinator, path) = NewCoordinator();
        Assert.True(coordinator.Reserve("2026-12-28", 1, 0, 1).Success);
        var store = new MaterialShopRefreshAttemptFileStore(path, new FileSystemLedgerStorage());
        Assert.True(store.TryAcquireExclusiveLease(out var lease));
        using (lease)
        {
            var blocked = coordinator.MarkPending("2026-12-28", 1);
            Assert.False(blocked.Success);
            Assert.Equal(MaterialShopRefreshAttemptOperationStatus.Unavailable, blocked.Status);
            Assert.Equal("material-shop-refresh-attempt-file-lock-busy", blocked.Reason);
        }
        Assert.True(coordinator.MarkPending("2026-12-28", 1).Success);
    }

    [Fact]
    public void CorruptFileIsUnavailableNotEmpty()
    {
        var (coordinator, path) = NewCoordinator();
        File.WriteAllText(path, "garbage");
        var result = coordinator.Reserve("2026-12-28", 1, 0, 1);
        Assert.False(result.Success);
        Assert.Equal(MaterialShopRefreshAttemptOperationStatus.Unavailable, result.Status);
        Assert.Equal("material-shop-refresh-attempt-file-invalid", result.Reason);
        Assert.Equal("garbage", File.ReadAllText(path));
    }
}
