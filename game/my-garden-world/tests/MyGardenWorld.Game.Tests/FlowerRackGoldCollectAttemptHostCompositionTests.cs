using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.FlowerRack;
using MyGardenWorld.Host;
using Xunit;

namespace MyGardenWorld.Game.Tests;

public sealed class FlowerRackGoldCollectAttemptHostCompositionTests
{
    [Fact]
    public void registers_only_configuration_and_store_singleton()
    {
        var services = new ServiceCollection();
        services.AddMyGardenWorldFlowerRackGoldCollectAttempt(new FlowerRackGoldCollectAttemptHostConfiguration(Path.Combine(Path.GetTempPath(), "flower-rack-gold-collect-attempt.json")));
        using var provider = services.BuildServiceProvider();
        Assert.NotNull(provider.GetService<FlowerRackGoldCollectAttemptHostConfiguration>());
        Assert.NotNull(provider.GetService<FlowerRackGoldCollectAttemptFileStore>());
    }

    [Fact]
    public void blank_path_rejected() => Assert.Throws<ArgumentException>(() =>
        new ServiceCollection().AddMyGardenWorldFlowerRackGoldCollectAttempt(new FlowerRackGoldCollectAttemptHostConfiguration(" ")));
}
