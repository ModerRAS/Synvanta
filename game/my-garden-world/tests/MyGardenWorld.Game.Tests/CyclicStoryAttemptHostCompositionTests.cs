using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.CyclicStory;
using MyGardenWorld.Host;
using Xunit;

namespace MyGardenWorld.Game.Tests;

public sealed class CyclicStoryAttemptHostCompositionTests
{
    [Fact]
    public void registers_configuration_store_resolver_and_local_entry()
    {
        var services = new ServiceCollection();
        services.AddMyGardenWorldCyclicStoryAttempt(new CyclicStoryAttemptHostConfiguration(Path.Combine(Path.GetTempPath(), "cyclic-story-attempt.json")));
        using var provider = services.BuildServiceProvider();
        Assert.NotNull(provider.GetService<CyclicStoryAttemptHostConfiguration>());
        Assert.NotNull(provider.GetService<CyclicStoryAttemptFileStore>());
        Assert.NotNull(provider.GetService<ICyclicStoryAttemptArchiveResolver>());
        Assert.NotNull(provider.GetService<CyclicStoryAttemptLocalEntry>());
    }

    [Fact]
    public void blank_path_rejected() => Assert.Throws<ArgumentException>(() =>
        new ServiceCollection().AddMyGardenWorldCyclicStoryAttempt(new CyclicStoryAttemptHostConfiguration(" ")));

    [Fact]
    public void ArchiveStorePathForPeriod_keeps_parent_and_extension_with_hex_stem()
    {
        var config = new CyclicStoryAttemptHostConfiguration(Path.Combine("data", "cyclic-story-attempt.json"));
        Assert.Equal(Path.Combine("data", "cyclic-story-attempt-archive-706572696f642d31.json"), config.ArchiveStorePathForPeriod("period-1"));
        Assert.Equal(Path.Combine("data", "cyclic-story-attempt-archive-506572696f642d31.json"), config.ArchiveStorePathForPeriod("Period-1"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    public void ArchiveStorePathForPeriod_rejects_invalid_period_keys(string periodKey)
    {
        var config = new CyclicStoryAttemptHostConfiguration("cyclic-story-attempt.json");
        Assert.Throws<ArgumentException>(() => config.ArchiveStorePathForPeriod(periodKey));
    }

    [Fact]
    public void ArchiveStorePathForPeriod_rejects_null_period_key()
    {
        var config = new CyclicStoryAttemptHostConfiguration("cyclic-story-attempt.json");
        Assert.Throws<ArgumentException>(() => config.ArchiveStorePathForPeriod(null!));
    }

    [Fact]
    public void registration_creates_no_files_without_invocation()
    {
        var dir = Path.Combine(Path.GetTempPath(), "mgw-cyclic-story-archive-host-" + Guid.NewGuid().ToString("N"));
        try
        {
            var services = new ServiceCollection();
            var livePath = Path.Combine(dir, "cyclic-story-attempt.json");
            services.AddMyGardenWorldCyclicStoryAttempt(new CyclicStoryAttemptHostConfiguration(livePath));
            using var provider = services.BuildServiceProvider();
            Assert.NotNull(provider.GetService<CyclicStoryAttemptLocalEntry>());
            Assert.False(File.Exists(livePath));
            Assert.False(Directory.Exists(dir));
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }
}