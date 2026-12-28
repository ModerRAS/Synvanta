using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.FlowerRack;
using MyGardenWorld.Host;
using Xunit;

namespace MyGardenWorld.Game.Tests;

public sealed class FlowerRackSellAttemptHostCompositionTests
{
    [Fact]
    public void registers_only_configuration_and_store_singleton()
    {
        var services = new ServiceCollection();
        services.AddMyGardenWorldFlowerRackSellAttempt(new FlowerRackSellAttemptHostConfiguration(Path.Combine(Path.GetTempPath(), "flower-rack-sell-attempt.json")));
        using var provider = services.BuildServiceProvider();
        Assert.NotNull(provider.GetService<FlowerRackSellAttemptHostConfiguration>());
        Assert.NotNull(provider.GetService<FlowerRackSellAttemptFileStore>());
    }

    [Fact]
    public void blank_path_rejected() => Assert.Throws<ArgumentException>(() =>
        new ServiceCollection().AddMyGardenWorldFlowerRackSellAttempt(new FlowerRackSellAttemptHostConfiguration(" ")));
}
