using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.VideoRewards;
using MyGardenWorld.Host;
using Xunit;

namespace MyGardenWorld.Game.Tests;

public sealed class VideoRewardAttemptHostCompositionTests
{
    [Fact]
    public void registers_only_configuration_and_store_singleton()
    {
        var services = new ServiceCollection();
        services.AddMyGardenWorldVideoRewardAttempt(new VideoRewardAttemptHostConfiguration(Path.Combine(Path.GetTempPath(), "video-reward-attempt.json")));
        using var provider = services.BuildServiceProvider();
        Assert.NotNull(provider.GetService<VideoRewardAttemptHostConfiguration>());
        Assert.NotNull(provider.GetService<VideoRewardAttemptFileStore>());
    }

    [Fact]
    public void blank_path_rejected() => Assert.Throws<ArgumentException>(() =>
        new ServiceCollection().AddMyGardenWorldVideoRewardAttempt(new VideoRewardAttemptHostConfiguration(" ")));
}
