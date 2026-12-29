using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.FlowerRack;
using MyGardenWorld.Host;
using Xunit;

namespace MyGardenWorld.Game.Tests;

public sealed class FlowerRackSellAttemptHostCompositionTests
{
    [Fact]
    public void registers_only_configuration_and_store_singleton()
    {
        var services = new ServiceCollection();
        services.AddMyGardenWorldFlowerRackSellAttempt(new FlowerRackSellAttemptHostConfiguration(Path.Combine(Path.GetTempPath(), "flower-rack-sell-attempt.json")));
        using var provider = services.BuildServiceProvider();
        Assert.NotNull(provider.GetService<FlowerRackSellAttemptHostConfiguration>());
        Assert.NotNull(provider.GetService<FlowerRackSellAttemptFileStore>());
    }

    [Fact]
    public void blank_path_rejected() => Assert.Throws<ArgumentException>(() =>
        new ServiceCollection().AddMyGardenWorldFlowerRackSellAttempt(new FlowerRackSellAttemptHostConfiguration(" ")));

    [Fact]
    public void archive_store_path_for_month_derives_beside_live_store()
    {
        var live = Path.Combine(Path.GetTempPath(), "ledgers", "flower-rack-sell-attempt.json");
        var archive = new FlowerRackSellAttemptHostConfiguration(live).ArchiveStorePathForMonth("2026-12");

        Assert.Equal(Path.GetDirectoryName(live), Path.GetDirectoryName(archive));
        Assert.Equal("flower-rack-sell-attempt-archive-2026-12.json", Path.GetFileName(archive));
    }

    [Theory]
    [InlineData("2026-2")]
    [InlineData("2026-13")]
    [InlineData(" ")]
    [InlineData("2026/12")]
    public void archive_store_path_for_month_rejects_invalid_month_key(string monthKey) =>
        Assert.Throws<ArgumentException>(() => new FlowerRackSellAttemptHostConfiguration(
            Path.Combine(Path.GetTempPath(), "flower-rack-sell-attempt.json")).ArchiveStorePathForMonth(monthKey));

    [Fact]
    public void resolving_archive_services_creates_no_files()
    {
        var dir = Path.Combine(Path.GetTempPath(), "frs-host-" + Guid.NewGuid().ToString("N"));
        try
        {
            var services = new ServiceCollection();
            services.AddMyGardenWorldFlowerRackSellAttempt(new FlowerRackSellAttemptHostConfiguration(Path.Combine(dir, "flower-rack-sell-attempt.json")));
            using var provider = services.BuildServiceProvider();

            var resolver = provider.GetService<IFlowerRackSellAttemptArchiveResolver>();
            var entry = provider.GetService<FlowerRackSellAttemptLocalEntry>();

            Assert.NotNull(resolver);
            Assert.NotNull(entry);
            Assert.Same(entry, provider.GetService<FlowerRackSellAttemptLocalEntry>());
            Assert.Empty(resolver!.KnownMonthKeys());
            Assert.False(Directory.Exists(dir) && Directory.EnumerateFileSystemEntries(dir).Any());
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }
}
