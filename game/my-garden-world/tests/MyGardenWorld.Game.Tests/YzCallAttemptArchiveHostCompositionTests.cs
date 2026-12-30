using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.ActivityRewards;
using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Host;

namespace MyGardenWorld.Game.Tests;

public sealed class YzCallAttemptArchiveHostCompositionTests
{
    [Fact]
    public void ArchiveStorePathForMonth_keeps_parent_and_extension_with_archive_stem()
    {
        var config = new YzCallAttemptHostConfiguration(Path.Combine("data", "yzcall-attempt.json"));
        Assert.Equal(Path.Combine("data", "yzcall-attempt-archive-2026-11.json"), config.ArchiveStorePathForMonth("2026-11"));
    }

    [Theory]
    [InlineData("2026-13")]
    [InlineData("2026-2")]
    [InlineData("2026/11")]
    [InlineData("")]
    public void ArchiveStorePathForMonth_rejects_invalid_month_keys(string monthKey)
    {
        var config = new YzCallAttemptHostConfiguration("yzcall-attempt.json");
        Assert.Throws<ArgumentException>(() => config.ArchiveStorePathForMonth(monthKey));
    }

    [Fact]
    public void registration_exposes_resolver_and_local_entry_without_side_effects()
    {
        var dir = Path.Combine(Path.GetTempPath(), "mgw-yzcall-archive-host-" + Guid.NewGuid().ToString("N"));
        try
        {
            var services = new ServiceCollection();
            services.AddMyGardenWorldYzCallAttempt(new YzCallAttemptHostConfiguration(Path.Combine(dir, "yzcall-attempt.json")));
            using var provider = services.BuildServiceProvider();
            var resolver = provider.GetRequiredService<IYzCallAttemptArchiveResolver>();
            Assert.NotNull(provider.GetService<YzCallAttemptLocalEntry>());
            Assert.NotNull(provider.GetService<YzCallAttemptFileStore>());
            Assert.Equal(Path.Combine(dir, "yzcall-attempt-archive-2026-01.json"), resolver.PathForMonth("2026-01"));
            Assert.Empty(resolver.KnownMonthKeys());
            Assert.False(Directory.Exists(dir));
            var storage = provider.GetRequiredService<IAtomicLedgerStorage>();
            var shard = resolver.ForMonth("2026-01");
            Assert.IsType<YzCallAttemptArchiveFileStore>(shard);
            Assert.Equal(resolver.PathForMonth("2026-01"), ((YzCallAttemptArchiveFileStore)shard).FullPath);
            Assert.NotNull(storage);
        }
        finally { try { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); } catch { } }
    }

    [Fact]
    public void resolver_rejects_invalid_month_keys_and_blank_paths()
    {
        var storage = new FileSystemLedgerStorage();
        var resolver = new YzCallAttemptArchiveFileResolver("attempts.json", storage, path => new YzCallAttemptArchiveFileStore(path, storage));
        Assert.Throws<ArgumentException>(() => resolver.ForMonth("2026-00"));
        Assert.Throws<ArgumentException>(() => resolver.PathForMonth("2026-1"));
        Assert.Throws<ArgumentException>(() => new YzCallAttemptArchiveFileResolver(" ", storage, path => new YzCallAttemptArchiveFileStore(path, storage)));
        Assert.Throws<ArgumentNullException>(() => new YzCallAttemptArchiveFileResolver("attempts.json", null!, path => new YzCallAttemptArchiveFileStore(path, storage)));
    }
}
