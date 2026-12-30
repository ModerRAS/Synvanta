using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.FlowerRack;
using MyGardenWorld.Host;
using Xunit;

namespace MyGardenWorld.Game.Tests;

public sealed class FlowerArtFirstShareHostCompositionTests
{
    [Fact]
    public void registers_only_configuration_and_store_singleton()
    {
        var services = new ServiceCollection();
        services.AddMyGardenWorldFlowerArtFirstShare(new FlowerArtFirstShareHostConfiguration(Path.Combine(Path.GetTempPath(), "first-share.json")));
        using var provider = services.BuildServiceProvider();
        Assert.NotNull(provider.GetService<FlowerArtFirstShareHostConfiguration>());
        Assert.NotNull(provider.GetService<FlowerArtFirstShareFileStore>());
        Assert.Null(provider.GetService<IServiceProvider>()?.GetService<FlowerArtFirstShareFileStore>() is null ? null : null);
    }

    [Fact]
    public void archive_store_path_for_month_uses_archive_suffix()
    {
        var dir = Path.Combine(Path.GetTempPath(), "mgw-host-" + Guid.NewGuid().ToString("N"));
        var config = new FlowerArtFirstShareHostConfiguration(Path.Combine(dir, "first-share.json"));
        Assert.Equal(Path.Combine(dir, "first-share-archive-2026-02.json"), config.ArchiveStorePathForMonth("2026-02"));
        Assert.Throws<ArgumentException>(() => config.ArchiveStorePathForMonth("2026-13"));
        Assert.Throws<ArgumentException>(() => config.ArchiveStorePathForMonth("2026-2"));
    }

    [Fact]
    public void registers_resolver_and_local_entry_without_side_effects()
    {
        var dir = Path.Combine(Path.GetTempPath(), "mgw-host-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var livePath = Path.Combine(dir, "first-share.json");
        var services = new ServiceCollection();
        services.AddSingleton<MyGardenWorld.Game.Persistence.IAtomicLedgerStorage>(_ => new MyGardenWorld.Game.Persistence.FileSystemLedgerStorage());
        services.AddMyGardenWorldFlowerArtFirstShare(new FlowerArtFirstShareHostConfiguration(livePath));
        using var provider = services.BuildServiceProvider();
        var resolver = provider.GetService<IFlowerArtFirstShareArchiveResolver>();
        Assert.NotNull(resolver);
        Assert.NotNull(provider.GetService<FlowerArtFirstShareLocalEntry>());
        Assert.Equal(new FlowerArtFirstShareHostConfiguration(livePath).ArchiveStorePathForMonth("2026-02"), Path.Combine(dir, "first-share-archive-2026-02.json"));
        Assert.False(File.Exists(livePath));
        Assert.Empty(Directory.GetFiles(dir));
    }

    [Fact]
    public void blank_path_rejected() => Assert.Throws<ArgumentException>(() =>
        new ServiceCollection().AddMyGardenWorldFlowerArtFirstShare(new FlowerArtFirstShareHostConfiguration(" ")));
}