using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.Pearl;
using MyGardenWorld.Host;
using Xunit;

namespace MyGardenWorld.Game.Tests;

public sealed class PearlDailyFreeAttemptHostCompositionTests
{
    [Fact]
    public void registers_only_configuration_and_store_singleton()
    {
        var services = new ServiceCollection();
        services.AddMyGardenWorldPearlDailyFreeAttempt(new PearlDailyFreeAttemptHostConfiguration(Path.Combine(Path.GetTempPath(), "pearl-daily-free-attempt.json")));
        using var provider = services.BuildServiceProvider();
        Assert.NotNull(provider.GetService<PearlDailyFreeAttemptHostConfiguration>());
        Assert.NotNull(provider.GetService<PearlDailyFreeAttemptFileStore>());
    }

    [Fact]
    public void registers_resolver_and_local_entry_without_side_effects()
    {
        var dir = Path.Combine(Path.GetTempPath(), "pearl-host-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var livePath = Path.Combine(dir, "pearl-daily-free.json");
        var services = new ServiceCollection();
        var configuration = new PearlDailyFreeAttemptHostConfiguration(livePath);
        services.AddMyGardenWorldPearlDailyFreeAttempt(configuration);
        using var provider = services.BuildServiceProvider();
        var resolver = provider.GetRequiredService<IPearlDailyFreeAttemptArchiveResolver>();
        Assert.NotNull(provider.GetService<PearlDailyFreeAttemptLocalEntry>());
        Assert.Equal(configuration.ArchiveStorePathForMonth("2026-11"), resolver.PathForMonth("2026-11"));
        Assert.Equal(Path.Combine(dir, "pearl-daily-free-archive-2026-11.json"), resolver.PathForMonth("2026-11"));
        Assert.Empty(resolver.KnownMonthKeys());
        Assert.False(File.Exists(livePath));
        Assert.False(File.Exists(Path.Combine(dir, "pearl-daily-free-archive-2026-11.json")));
        Directory.Delete(dir, recursive: true);
    }

    [Fact]
    public void blank_path_rejected() => Assert.Throws<ArgumentException>(() =>
        new ServiceCollection().AddMyGardenWorldPearlDailyFreeAttempt(new PearlDailyFreeAttemptHostConfiguration(" ")));
}
