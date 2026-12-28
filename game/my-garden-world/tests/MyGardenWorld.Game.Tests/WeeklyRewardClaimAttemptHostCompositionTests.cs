using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.WeeklyRewards;
using MyGardenWorld.Host;
using Xunit;

namespace MyGardenWorld.Game.Tests;

public sealed class WeeklyRewardClaimAttemptHostCompositionTests
{
    [Fact]
    public void registers_only_configuration_and_store_singleton()
    {
        var services = new ServiceCollection();
        services.AddMyGardenWorldWeeklyRewardClaimAttempt(new WeeklyRewardClaimAttemptHostConfiguration(Path.Combine(Path.GetTempPath(), "weekly-claim-attempt.json")));
        using var provider = services.BuildServiceProvider();
        Assert.NotNull(provider.GetService<WeeklyRewardClaimAttemptHostConfiguration>());
        Assert.NotNull(provider.GetService<WeeklyRewardClaimAttemptFileStore>());
    }

    [Fact]
    public void blank_path_rejected() => Assert.Throws<ArgumentException>(() =>
        new ServiceCollection().AddMyGardenWorldWeeklyRewardClaimAttempt(new WeeklyRewardClaimAttemptHostConfiguration(" ")));
}