using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.GardenLand;
using MyGardenWorld.Host;
using Xunit;

namespace MyGardenWorld.Game.Tests;

public sealed class GardenLandHarvestAttemptHostCompositionTests
{
    [Fact]
    public void registers_only_configuration_and_store_singleton()
    {
        var services = new ServiceCollection();
        services.AddMyGardenWorldGardenLandHarvestAttempt(new GardenLandHarvestAttemptHostConfiguration(Path.Combine(Path.GetTempPath(), "harvest-attempt.json")));
        using var provider = services.BuildServiceProvider();
        Assert.NotNull(provider.GetService<GardenLandHarvestAttemptHostConfiguration>());
        Assert.NotNull(provider.GetService<GardenLandHarvestAttemptFileStore>());
        Assert.NotNull(provider.GetService<IGardenLandHarvestAttemptArchiveResolver>());
        Assert.NotNull(provider.GetService<GardenLandHarvestAttemptLocalEntry>());
    }

    [Fact]
    public void blank_path_rejected() => Assert.Throws<ArgumentException>(() =>
        new ServiceCollection().AddMyGardenWorldGardenLandHarvestAttempt(new GardenLandHarvestAttemptHostConfiguration(" ")));
}
