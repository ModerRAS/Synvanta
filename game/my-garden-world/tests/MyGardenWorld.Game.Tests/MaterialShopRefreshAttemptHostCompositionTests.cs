using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.MaterialShop;
using MyGardenWorld.Host;
using Xunit;

namespace MyGardenWorld.Game.Tests;

public sealed class MaterialShopRefreshAttemptHostCompositionTests
{
    [Fact]
    public void RegistersOnlyStoreAndCoordinatorSingletons()
    {
        var path = Path.Combine(Path.GetTempPath(), "material-shop-refresh-host-" + Guid.NewGuid().ToString("N") + ".json");
        var services = new ServiceCollection();
        services.AddMaterialShopRefreshAttempt(path);
        using var provider = services.BuildServiceProvider();
        Assert.NotNull(provider.GetService<MaterialShopRefreshAttemptFileStore>());
        Assert.NotNull(provider.GetService<MaterialShopRefreshAttemptCoordinator>());
        Assert.Same(provider.GetService<MaterialShopRefreshAttemptFileStore>(), provider.GetService<MaterialShopRefreshAttemptFileStore>());
        Assert.Same(provider.GetService<MaterialShopRefreshAttemptCoordinator>(), provider.GetService<MaterialShopRefreshAttemptCoordinator>());
    }

    [Fact]
    public void BlankPathRejected()
    {
        Assert.Throws<ArgumentException>(() => new ServiceCollection().AddMaterialShopRefreshAttempt("  "));
    }
}
