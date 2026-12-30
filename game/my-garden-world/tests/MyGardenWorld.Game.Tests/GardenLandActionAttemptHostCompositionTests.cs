using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.GardenLand;
using MyGardenWorld.Host;
using Xunit;

namespace MyGardenWorld.Game.Tests;

public sealed class GardenLandActionAttemptHostCompositionTests
{
    [Fact]
    public void registers_only_configuration_and_store_singleton()
    {
        var services = new ServiceCollection();
        services.AddMyGardenWorldGardenLandActionAttempt(new GardenLandActionAttemptHostConfiguration(Path.Combine(Path.GetTempPath(), "garden-land-action-attempt.json")));
        using var provider = services.BuildServiceProvider();
        Assert.NotNull(provider.GetService<GardenLandActionAttemptHostConfiguration>());
        Assert.NotNull(provider.GetService<GardenLandActionAttemptFileStore>());
    }

    [Fact]
    public void blank_path_rejected() => Assert.Throws<ArgumentException>(() =>
        new ServiceCollection().AddMyGardenWorldGardenLandActionAttempt(new GardenLandActionAttemptHostConfiguration(" ")));

    [Fact]
    public void registers_archive_resolver_and_local_entry()
    {
        var services = new ServiceCollection();
        services.AddMyGardenWorldGardenLandActionAttempt(new GardenLandActionAttemptHostConfiguration(Path.Combine(Path.GetTempPath(), "garden-land-action-attempt.json")));
        using var provider = services.BuildServiceProvider();
        Assert.NotNull(provider.GetService<IGardenLandActionAttemptArchiveResolver>());
        Assert.NotNull(provider.GetService<GardenLandActionAttemptLocalEntry>());
    }

    [Fact]
    public void archive_store_path_for_month_derives_from_live_path()
    {
        var config = new GardenLandActionAttemptHostConfiguration(Path.Combine(Path.GetTempPath(), "sub", "garden-land-action-attempts.json"));
        var derived = config.ArchiveStorePathForMonth("2026-12");
        Assert.Equal("garden-land-action-attempts-archive-2026-12.json", Path.GetFileName(derived));
        Assert.Equal(Path.GetDirectoryName(config.AttemptStorePath), Path.GetDirectoryName(derived));
        Assert.Throws<ArgumentException>(() => config.ArchiveStorePathForMonth("2026-13"));
        Assert.Throws<ArgumentException>(() => config.ArchiveStorePathForMonth("2026-1"));
    }
}