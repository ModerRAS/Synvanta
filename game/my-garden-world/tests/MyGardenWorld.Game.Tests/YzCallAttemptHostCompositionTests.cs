using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.ActivityRewards;
using MyGardenWorld.Host;
using Xunit;

namespace MyGardenWorld.Game.Tests;

public sealed class YzCallAttemptHostCompositionTests
{
    [Fact]
    public void registers_only_configuration_and_store_singleton()
    {
        var services = new ServiceCollection();
        services.AddMyGardenWorldYzCallAttempt(new YzCallAttemptHostConfiguration(Path.Combine(Path.GetTempPath(), "yz-call-attempt.json")));
        using var provider = services.BuildServiceProvider();
        Assert.NotNull(provider.GetService<YzCallAttemptHostConfiguration>());
        Assert.NotNull(provider.GetService<YzCallAttemptFileStore>());
    }

    [Fact]
    public void blank_path_rejected() => Assert.Throws<ArgumentException>(() =>
        new ServiceCollection().AddMyGardenWorldYzCallAttempt(new YzCallAttemptHostConfiguration(" ")));
}