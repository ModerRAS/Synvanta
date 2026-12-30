using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.Persistence;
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

    [Fact]
    public void ArchiveStorePathForPeriod_keeps_parent_and_extension_with_hex_stem()
    {
        var config = new WeeklyRewardClaimAttemptHostConfiguration(Path.Combine("data", "weekly-claim-attempt.json"));
        Assert.Equal(Path.Combine("data", "weekly-claim-attempt-archive-7765656b2d31.json"), config.ArchiveStorePathForPeriod("week-1"));
        Assert.Equal(Path.Combine("data", "weekly-claim-attempt-archive-5765656b2d31.json"), config.ArchiveStorePathForPeriod("Week-1"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    public void ArchiveStorePathForPeriod_rejects_invalid_period_keys(string periodKey)
    {
        var config = new WeeklyRewardClaimAttemptHostConfiguration("weekly-claim-attempt.json");
        Assert.Throws<ArgumentException>(() => config.ArchiveStorePathForPeriod(periodKey));
    }

    [Fact]
    public void ArchiveStorePathForPeriod_rejects_null_period_key()
    {
        var config = new WeeklyRewardClaimAttemptHostConfiguration("weekly-claim-attempt.json");
        Assert.Throws<ArgumentException>(() => config.ArchiveStorePathForPeriod(null!));
    }

    [Fact]
    public void registration_exposes_resolver_and_local_entry_without_side_effects()
    {
        var dir = Path.Combine(Path.GetTempPath(), "mgw-weekly-claim-archive-host-" + Guid.NewGuid().ToString("N"));
        try
        {
            var services = new ServiceCollection();
            var config = new WeeklyRewardClaimAttemptHostConfiguration(Path.Combine(dir, "weekly-claim-attempt.json"));
            services.AddMyGardenWorldWeeklyRewardClaimAttempt(config);
            using var provider = services.BuildServiceProvider();
            var resolver = provider.GetRequiredService<IWeeklyRewardClaimAttemptArchiveResolver>();
            Assert.NotNull(provider.GetService<WeeklyRewardClaimAttemptLocalEntry>());
            Assert.NotNull(provider.GetService<WeeklyRewardClaimAttemptFileStore>());
            Assert.Equal(config.ArchiveStorePathForPeriod("week-1"), resolver.PathForPeriod("week-1"));
            Assert.Empty(resolver.KnownPeriodKeys());
            Assert.False(Directory.Exists(dir));
            var shard = resolver.ForPeriod("week-1");
            Assert.IsType<WeeklyRewardClaimAttemptArchiveFileStore>(shard);
            Assert.Equal(resolver.PathForPeriod("week-1"), ((WeeklyRewardClaimAttemptArchiveFileStore)shard).FullPath);
            Assert.NotNull(provider.GetRequiredService<IAtomicLedgerStorage>());
        }
        finally { try { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); } catch { } }
    }

    [Fact]
    public void resolver_rejects_invalid_period_keys_and_blank_paths()
    {
        var storage = new FileSystemLedgerStorage();
        var resolver = new WeeklyRewardClaimAttemptArchiveFileResolver("attempts.json", storage, path => new WeeklyRewardClaimAttemptArchiveFileStore(path, storage));
        Assert.Throws<ArgumentException>(() => resolver.ForPeriod(""));
        Assert.Throws<ArgumentException>(() => resolver.PathForPeriod(new string('a', 65)));
        Assert.Throws<ArgumentException>(() => new WeeklyRewardClaimAttemptArchiveFileResolver(" ", storage, path => new WeeklyRewardClaimAttemptArchiveFileStore(path, storage)));
        Assert.Throws<ArgumentNullException>(() => new WeeklyRewardClaimAttemptArchiveFileResolver("attempts.json", null!, path => new WeeklyRewardClaimAttemptArchiveFileStore(path, storage)));
    }
}