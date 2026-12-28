using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.PalaceOrders;
using MyGardenWorld.Host;
using Xunit;

namespace MyGardenWorld.Game.Tests;

public sealed class MainTaskRewardAttemptHostCompositionTests
{
    [Fact]
    public void registers_only_configuration_and_store_singleton()
    {
        var services = new ServiceCollection();
        services.AddMyGardenWorldMainTaskRewardAttempt(new MainTaskRewardAttemptHostConfiguration(Path.Combine(Path.GetTempPath(), "main-task-reward-attempt.json")));
        using var provider = services.BuildServiceProvider();
        Assert.NotNull(provider.GetService<MainTaskRewardAttemptHostConfiguration>());
        Assert.NotNull(provider.GetService<MainTaskRewardAttemptFileStore>());
    }

    [Fact]
    public void blank_path_rejected() => Assert.Throws<ArgumentException>(() =>
        new ServiceCollection().AddMyGardenWorldMainTaskRewardAttempt(new MainTaskRewardAttemptHostConfiguration(" ")));
}