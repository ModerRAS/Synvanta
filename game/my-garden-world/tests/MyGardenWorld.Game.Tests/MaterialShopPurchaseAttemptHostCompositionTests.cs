using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.MaterialShop;
using MyGardenWorld.Host;
using Xunit;

namespace MyGardenWorld.Game.Tests;

public sealed class MaterialShopPurchaseAttemptHostCompositionTests
{
    [Fact]
    public void registers_only_configuration_and_store_singleton()
    {
        var services = new ServiceCollection();
        services.AddMyGardenWorldMaterialShopPurchaseAttempt(new MaterialShopPurchaseAttemptHostConfiguration(Path.Combine(Path.GetTempPath(), "material-shop-purchase-attempt.json")));
        using var provider = services.BuildServiceProvider();
        Assert.NotNull(provider.GetService<MaterialShopPurchaseAttemptHostConfiguration>());
        Assert.NotNull(provider.GetService<MaterialShopPurchaseAttemptFileStore>());
    }

    [Fact]
    public void blank_path_rejected() => Assert.Throws<ArgumentException>(() =>
        new ServiceCollection().AddMyGardenWorldMaterialShopPurchaseAttempt(new MaterialShopPurchaseAttemptHostConfiguration(" ")));
}