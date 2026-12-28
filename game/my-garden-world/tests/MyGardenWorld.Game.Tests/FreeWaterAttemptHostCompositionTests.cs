using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.GardenWater;
using MyGardenWorld.Host;
using Xunit;

namespace MyGardenWorld.Game.Tests;

public sealed class FreeWaterAttemptHostCompositionTests
{
    [Fact]
    public void registers_only_configuration_and_store()
    {
        var path = Path.Combine(Path.GetTempPath(), "free-water-host-" + Guid.NewGuid().ToString("N") + ".json");
        var services = new ServiceCollection();
        services.AddMyGardenWorldFreeWaterAttempt(new FreeWaterAttemptHostConfiguration(path));
        using var provider = services.BuildServiceProvider();
        var store = provider.GetService<FreeWaterAttemptFileStore>();
        Assert.NotNull(store);
        Assert.Equal(path, store!.FullPath);
        Assert.Same(store, provider.GetService<FreeWaterAttemptFileStore>());
    }

    [Fact]
    public void rejects_empty_store_path()
    {
        var services = new ServiceCollection();
        Assert.Throws<ArgumentException>(() => services.AddMyGardenWorldFreeWaterAttempt(new FreeWaterAttemptHostConfiguration("  ")));
    }
}
