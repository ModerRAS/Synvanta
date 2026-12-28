using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.SpecialOrders;
using MyGardenWorld.Host;
using Xunit;

namespace MyGardenWorld.Game.Tests;

public sealed class SpecialOrderHandinAttemptHostCompositionTests
{
    [Fact]
    public void registers_only_configuration_and_store_singleton()
    {
        var services = new ServiceCollection();
        services.AddMyGardenWorldSpecialOrderHandinAttempt(new SpecialOrderHandinAttemptHostConfiguration(Path.Combine(Path.GetTempPath(), "special-order-handin-attempt.json")));
        using var provider = services.BuildServiceProvider();
        Assert.NotNull(provider.GetService<SpecialOrderHandinAttemptHostConfiguration>());
        Assert.NotNull(provider.GetService<SpecialOrderHandinAttemptFileStore>());
    }

    [Fact]
    public void blank_path_rejected() => Assert.Throws<ArgumentException>(() =>
        new ServiceCollection().AddMyGardenWorldSpecialOrderHandinAttempt(new SpecialOrderHandinAttemptHostConfiguration(" ")));
}