using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.GardenLand;
using MyGardenWorld.Host;
using Xunit;

namespace MyGardenWorld.Game.Tests;

public sealed class GardenLandActionAttemptHostCompositionTests
{
    [Fact]
    public void registers_only_configuration_and_store_singleton()
    {
        var services = new ServiceCollection();
        services.AddMyGardenWorldGardenLandActionAttempt(new GardenLandActionAttemptHostConfiguration(Path.Combine(Path.GetTempPath(), "garden-land-action-attempt.json")));
        using var provider = services.BuildServiceProvider();
        Assert.NotNull(provider.GetService<GardenLandActionAttemptHostConfiguration>());
        Assert.NotNull(provider.GetService<GardenLandActionAttemptFileStore>());
    }

    [Fact]
    public void blank_path_rejected() => Assert.Throws<ArgumentException>(() =>
        new ServiceCollection().AddMyGardenWorldGardenLandActionAttempt(new GardenLandActionAttemptHostConfiguration(" ")));
}