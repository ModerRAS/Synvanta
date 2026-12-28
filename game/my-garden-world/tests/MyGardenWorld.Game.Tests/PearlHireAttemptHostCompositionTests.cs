using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.Pearl;
using MyGardenWorld.Host;
using Xunit;

namespace MyGardenWorld.Game.Tests;

public sealed class PearlHireAttemptHostCompositionTests
{
    [Fact]
    public void registers_only_configuration_and_store_singleton()
    {
        var services = new ServiceCollection();
        services.AddMyGardenWorldPearlHireAttempt(new PearlHireAttemptHostConfiguration(Path.Combine(Path.GetTempPath(), "pearl-hire-attempt.json")));
        using var provider = services.BuildServiceProvider();
        Assert.NotNull(provider.GetService<PearlHireAttemptHostConfiguration>());
        Assert.NotNull(provider.GetService<PearlHireAttemptFileStore>());
    }

    [Fact]
    public void blank_path_rejected() => Assert.Throws<ArgumentException>(() =>
        new ServiceCollection().AddMyGardenWorldPearlHireAttempt(new PearlHireAttemptHostConfiguration(" ")));
}