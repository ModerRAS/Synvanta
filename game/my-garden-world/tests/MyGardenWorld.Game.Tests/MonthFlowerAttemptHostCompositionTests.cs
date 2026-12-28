using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.VipTiming;
using MyGardenWorld.Host;
using Xunit;

namespace MyGardenWorld.Game.Tests;

public sealed class MonthFlowerAttemptHostCompositionTests
{
    [Fact]
    public void registers_only_configuration_and_store_singleton()
    {
        var services = new ServiceCollection();
        services.AddMyGardenWorldMonthFlowerAttempt(new MonthFlowerAttemptHostConfiguration(Path.Combine(Path.GetTempPath(), "month-flower-attempt.json")));
        using var provider = services.BuildServiceProvider();
        Assert.NotNull(provider.GetService<MonthFlowerAttemptHostConfiguration>());
        Assert.NotNull(provider.GetService<MonthFlowerAttemptFileStore>());
    }

    [Fact]
    public void blank_path_rejected() => Assert.Throws<ArgumentException>(() =>
        new ServiceCollection().AddMyGardenWorldMonthFlowerAttempt(new MonthFlowerAttemptHostConfiguration(" ")));
}