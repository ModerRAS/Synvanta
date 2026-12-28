using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.FlowerRack;
using MyGardenWorld.Host;
using Xunit;

namespace MyGardenWorld.Game.Tests;

public sealed class FlowerRackMakeAttemptHostCompositionTests
{
    [Fact]
    public void registers_only_configuration_and_store_singleton()
    {
        var services = new ServiceCollection();
        services.AddMyGardenWorldFlowerRackMakeAttempt(new FlowerRackMakeAttemptHostConfiguration(Path.Combine(Path.GetTempPath(), "flower-rack-make-attempt.json")));
        using var provider = services.BuildServiceProvider();
        Assert.NotNull(provider.GetService<FlowerRackMakeAttemptHostConfiguration>());
        Assert.NotNull(provider.GetService<FlowerRackMakeAttemptFileStore>());
    }

    [Fact]
    public void blank_path_rejected() => Assert.Throws<ArgumentException>(() =>
        new ServiceCollection().AddMyGardenWorldFlowerRackMakeAttempt(new FlowerRackMakeAttemptHostConfiguration(" ")));
}