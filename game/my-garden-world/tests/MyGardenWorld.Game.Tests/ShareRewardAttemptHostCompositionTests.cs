using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.ShareRewards;
using MyGardenWorld.Host;
using Xunit;

namespace MyGardenWorld.Game.Tests;

public sealed class ShareRewardAttemptHostCompositionTests
{
    [Fact]
    public void registers_only_configuration_and_store_singleton()
    {
        var services = new ServiceCollection();
        services.AddMyGardenWorldShareRewardAttempt(new ShareRewardAttemptHostConfiguration(Path.Combine(Path.GetTempPath(), "share-reward-attempt.json")));
        using var provider = services.BuildServiceProvider();
        Assert.NotNull(provider.GetService<ShareRewardAttemptHostConfiguration>());
        Assert.NotNull(provider.GetService<ShareRewardAttemptFileStore>());
    }

    [Fact]
    public void blank_path_rejected() => Assert.Throws<ArgumentException>(() =>
        new ServiceCollection().AddMyGardenWorldShareRewardAttempt(new ShareRewardAttemptHostConfiguration(" ")));
}