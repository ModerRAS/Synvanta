using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.GardenWater;
using MyGardenWorld.Host;
using Xunit;

namespace MyGardenWorld.Game.Tests;

public sealed class WaterwheelBucketAttemptHostCompositionTests
{
    [Fact]
    public void registers_only_configuration_and_store_singleton()
    {
        var services = new ServiceCollection();
        services.AddMyGardenWorldWaterwheelBucketAttempt(new WaterwheelBucketAttemptHostConfiguration(Path.Combine(Path.GetTempPath(), "waterwheel-bucket-attempt.json")));
        using var provider = services.BuildServiceProvider();
        Assert.NotNull(provider.GetService<WaterwheelBucketAttemptHostConfiguration>());
        Assert.NotNull(provider.GetService<WaterwheelBucketAttemptFileStore>());
    }

    [Fact]
    public void blank_path_rejected() => Assert.Throws<ArgumentException>(() =>
        new ServiceCollection().AddMyGardenWorldWaterwheelBucketAttempt(new WaterwheelBucketAttemptHostConfiguration(" ")));
}
