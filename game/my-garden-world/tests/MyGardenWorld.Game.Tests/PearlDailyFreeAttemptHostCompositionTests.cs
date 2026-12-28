using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.Pearl;
using MyGardenWorld.Host;
using Xunit;

namespace MyGardenWorld.Game.Tests;

public sealed class PearlDailyFreeAttemptHostCompositionTests
{
    [Fact]
    public void registers_only_configuration_and_store_singleton()
    {
        var services = new ServiceCollection();
        services.AddMyGardenWorldPearlDailyFreeAttempt(new PearlDailyFreeAttemptHostConfiguration(Path.Combine(Path.GetTempPath(), "pearl-daily-free-attempt.json")));
        using var provider = services.BuildServiceProvider();
        Assert.NotNull(provider.GetService<PearlDailyFreeAttemptHostConfiguration>());
        Assert.NotNull(provider.GetService<PearlDailyFreeAttemptFileStore>());
    }

    [Fact]
    public void blank_path_rejected() => Assert.Throws<ArgumentException>(() =>
        new ServiceCollection().AddMyGardenWorldPearlDailyFreeAttempt(new PearlDailyFreeAttemptHostConfiguration(" ")));
}
