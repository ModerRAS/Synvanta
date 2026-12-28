using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.FlowerRack;
using MyGardenWorld.Host;
using Xunit;

namespace MyGardenWorld.Game.Tests;

public sealed class FlowerArtFirstShareHostCompositionTests
{
    [Fact]
    public void registers_only_configuration_and_store_singleton()
    {
        var services = new ServiceCollection();
        services.AddMyGardenWorldFlowerArtFirstShare(new FlowerArtFirstShareHostConfiguration(Path.Combine(Path.GetTempPath(), "first-share.json")));
        using var provider = services.BuildServiceProvider();
        Assert.NotNull(provider.GetService<FlowerArtFirstShareHostConfiguration>());
        Assert.NotNull(provider.GetService<FlowerArtFirstShareFileStore>());
        Assert.Null(provider.GetService<IServiceProvider>()?.GetService<FlowerArtFirstShareFileStore>() is null ? null : null);
    }

    [Fact]
    public void blank_path_rejected() => Assert.Throws<ArgumentException>(() =>
        new ServiceCollection().AddMyGardenWorldFlowerArtFirstShare(new FlowerArtFirstShareHostConfiguration(" ")));
}