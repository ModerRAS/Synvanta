using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.Cultivation;
using MyGardenWorld.Host;
using Xunit;

namespace MyGardenWorld.Game.Tests;

public sealed class CultivationAttemptHostCompositionTests
{
    [Fact]
    public void registers_only_configuration_and_store_singleton()
    {
        var services = new ServiceCollection();
        services.AddMyGardenWorldCultivationAttempt(new CultivationAttemptHostConfiguration(Path.Combine(Path.GetTempPath(), "cultivation-attempt.json")));
        using var provider = services.BuildServiceProvider();
        Assert.NotNull(provider.GetService<CultivationAttemptHostConfiguration>());
        Assert.NotNull(provider.GetService<CultivationAttemptFileStore>());
    }

    [Fact]
    public void blank_path_rejected() => Assert.Throws<ArgumentException>(() =>
        new ServiceCollection().AddMyGardenWorldCultivationAttempt(new CultivationAttemptHostConfiguration(" ")));
}