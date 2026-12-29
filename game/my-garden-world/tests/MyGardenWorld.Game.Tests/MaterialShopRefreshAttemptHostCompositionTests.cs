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

    [Fact]
    public void NullServicesRejected()
    {
        Assert.Throws<ArgumentNullException>(() => ((IServiceCollection)null!).AddMaterialShopRefreshAttempt("ledger.json"));
    }

    [Fact]
    public void DuplicateRegistrationSamePathIsNoOp()
    {
        var path = Path.Combine(Path.GetTempPath(), "material-shop-refresh-host-" + Guid.NewGuid().ToString("N") + ".json");
        var services = new ServiceCollection();
        services.AddMaterialShopRefreshAttempt(path);
        services.AddMaterialShopRefreshAttempt(path);
        Assert.Equal(1, services.Count(d => d.ServiceType == typeof(MaterialShopRefreshAttemptFileStore)));
        Assert.Equal(1, services.Count(d => d.ServiceType == typeof(MaterialShopRefreshAttemptCoordinator)));
    }

    [Fact]
    public void DuplicateRegistrationDifferentPathThrows()
    {
        var services = new ServiceCollection();
        services.AddMaterialShopRefreshAttempt(Path.Combine(Path.GetTempPath(), "material-shop-refresh-host-a-" + Guid.NewGuid().ToString("N") + ".json"));
        Assert.Throws<InvalidOperationException>(() => services.AddMaterialShopRefreshAttempt(Path.Combine(Path.GetTempPath(), "material-shop-refresh-host-b-" + Guid.NewGuid().ToString("N") + ".json")));
    }
}
