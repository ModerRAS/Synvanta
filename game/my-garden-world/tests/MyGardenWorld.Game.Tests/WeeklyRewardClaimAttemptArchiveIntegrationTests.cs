using System.Collections.Immutable;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Game.WeeklyRewards;
using MyGardenWorld.Host;
using MyGardenWorld.Rules.WeeklyRewards;

namespace MyGardenWorld.Game.Tests;

public sealed class WeeklyRewardClaimAttemptArchiveIntegrationTests : IDisposable
{
    private static readonly string[] Week1 = ["week-1"];
    private static readonly string[] WeeksCase = ["Week-1", "week-1"];

    private readonly string _dir;

    public WeeklyRewardClaimAttemptArchiveIntegrationTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "weekly-reward-claim-archive-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    private static ServiceProvider BuildProvider(string livePath)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IAtomicLedgerStorage, FileSystemLedgerStorage>();
        services.AddMyGardenWorldWeeklyRewardClaimAttempt(new WeeklyRewardClaimAttemptHostConfiguration(livePath));
        return services.BuildServiceProvider();
    }

    private static WeeklyRewardClaimAttemptLedger Ledger(params WeeklyRewardClaimAttemptEntry[] entries)
        => new(entries.ToImmutableArray());

    private static WeeklyRewardClaimAttemptEntry Entry(long id, string weekKey, string claimKey, WeeklyRewardClaimAttemptPhase phase, int rejection = WeeklyRewardClaimAttemptRules.NoRejection)
        => new(id, weekKey, WeeklyRewardClaimFamily.WeeklyActivity, claimKey, 1000, phase, rejection);

    [Fact]
    public void Archive_RealFiles_MovesClosedWeekTerminalEntriesToHexShard()
    {
        var livePath = Path.Combine(_dir, "weekly.json");
        using var provider = BuildProvider(livePath);
        var store = provider.GetRequiredService<WeeklyRewardClaimAttemptFileStore>();
        using (store.TryAcquireExclusiveLease(out _))
        {
            store.Write(Ledger(
                Entry(1, "week-1", "a", WeeklyRewardClaimAttemptPhase.Confirmed),
                Entry(2, "week-1", "b", WeeklyRewardClaimAttemptPhase.Pending),
                Entry(3, "week-2", "c", WeeklyRewardClaimAttemptPhase.Confirmed),
                Entry(4, "week-1", "d", WeeklyRewardClaimAttemptPhase.Rejected, (int)WeeklyRewardClaimRejectionCategory.GuardBlocked)));
        }
        var entry = provider.GetRequiredService<WeeklyRewardClaimAttemptLocalEntry>();
        Assert.Equal(WeeklyRewardClaimAttemptArchiveCoordinator.ArchiveOutcome.Archived, entry.Archive(Week1));
        var shardPath = new WeeklyRewardClaimAttemptHostConfiguration(livePath).ArchiveStorePathForPeriod("week-1");
        Assert.True(File.Exists(shardPath));
        Assert.Equal("weekly-archive-" + Convert.ToHexString(Encoding.UTF8.GetBytes("week-1")).ToLowerInvariant() + ".json", Path.GetFileName(shardPath));
        var shard = new WeeklyRewardClaimAttemptFileStore(shardPath, provider.GetRequiredService<IAtomicLedgerStorage>());
        var shardRead = shard.Read();
        Assert.Equal(new long[] { 1, 4 }, shardRead.Ledger!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.Equal(new long[] { 2, 3 }, store.Read().Ledger!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Fact]
    public void KnownPeriodKeys_RejectsMalformedArchiveFileName()
    {
        var livePath = Path.Combine(_dir, "weekly.json");
        using var provider = BuildProvider(livePath);
        File.WriteAllText(Path.Combine(_dir, "weekly-archive-zzzz.json"), "{}");
        var resolver = provider.GetRequiredService<IWeeklyRewardClaimAttemptArchiveResolver>();
        Assert.Throws<IOException>(() => resolver.KnownPeriodKeys());
    }

    [Fact]
    public void KnownPeriodKeys_IgnoresUnrelatedFilesAndDecodesHex()
    {
        var livePath = Path.Combine(_dir, "weekly.json");
        using var provider = BuildProvider(livePath);
        File.WriteAllText(Path.Combine(_dir, "other-archive-6162.json"), "{}");
        File.WriteAllText(Path.Combine(_dir, "weekly-archive-7765656b2d31.json"), "{}");
        var resolver = provider.GetRequiredService<IWeeklyRewardClaimAttemptArchiveResolver>();
        Assert.Equal(Week1, resolver.KnownPeriodKeys());
    }

    [Fact]
    public void Archive_RealFiles_MalformedShardName_ReturnsUnavailableAndWritesNothing()
    {
        var livePath = Path.Combine(_dir, "weekly.json");
        using var provider = BuildProvider(livePath);
        var store = provider.GetRequiredService<WeeklyRewardClaimAttemptFileStore>();
        using (store.TryAcquireExclusiveLease(out _))
            store.Write(Ledger(Entry(1, "week-1", "a", WeeklyRewardClaimAttemptPhase.Confirmed)));
        var liveBefore = File.ReadAllBytes(livePath);
        File.WriteAllText(Path.Combine(_dir, "weekly-archive-ZZ.json"), "{}");
        var entry = provider.GetRequiredService<WeeklyRewardClaimAttemptLocalEntry>();
        Assert.Equal(WeeklyRewardClaimAttemptArchiveCoordinator.ArchiveOutcome.Unavailable, entry.Archive(Week1));
        Assert.Equal(liveBefore, File.ReadAllBytes(livePath));
        Assert.False(File.Exists(new WeeklyRewardClaimAttemptHostConfiguration(livePath).ArchiveStorePathForPeriod("week-1")));
    }

    [Fact]
    public void Archive_RealFiles_UnrelatedFilesAreIgnoredAndArchiveSucceeds()
    {
        var livePath = Path.Combine(_dir, "weekly.json");
        using var provider = BuildProvider(livePath);
        var store = provider.GetRequiredService<WeeklyRewardClaimAttemptFileStore>();
        using (store.TryAcquireExclusiveLease(out _))
            store.Write(Ledger(Entry(1, "week-1", "a", WeeklyRewardClaimAttemptPhase.Confirmed)));
        File.WriteAllText(Path.Combine(_dir, "other-archive-ZZ.json"), "{}");
        File.WriteAllText(Path.Combine(_dir, "weekly-archive-ZZ.txt"), "{}");
        var entry = provider.GetRequiredService<WeeklyRewardClaimAttemptLocalEntry>();
        Assert.Equal(WeeklyRewardClaimAttemptArchiveCoordinator.ArchiveOutcome.Archived, entry.Archive(Week1));
        Assert.True(File.Exists(new WeeklyRewardClaimAttemptHostConfiguration(livePath).ArchiveStorePathForPeriod("week-1")));
    }

    [Fact]
    public void ReserveNext_RealFiles_UsesShardHighWaterAndRejectsArchivedKey()
    {
        var livePath = Path.Combine(_dir, "weekly.json");
        using var provider = BuildProvider(livePath);
        var config = new WeeklyRewardClaimAttemptHostConfiguration(livePath);
        var shardPath = config.ArchiveStorePathForPeriod("week-1");
        var shardStore = new WeeklyRewardClaimAttemptFileStore(shardPath, provider.GetRequiredService<IAtomicLedgerStorage>());
        using (shardStore.TryAcquireExclusiveLease(out _))
            shardStore.Write(Ledger(Entry(9, "week-1", "archived", WeeklyRewardClaimAttemptPhase.Confirmed)));
        var entry = provider.GetRequiredService<WeeklyRewardClaimAttemptLocalEntry>();
        Assert.Equal(WeeklyRewardClaimAttemptCoordinator.CoordinatorOutcome.ClaimWeekAlreadyAttempted,
            entry.ReserveNext("week-1", WeeklyRewardClaimFamily.WeeklyActivity, "archived", 1000, out _));
        Assert.Equal(WeeklyRewardClaimAttemptCoordinator.CoordinatorOutcome.Reserved,
            entry.ReserveNext("week-1", WeeklyRewardClaimFamily.WeeklyActivity, "fresh", 1000, out var attemptId));
        Assert.Equal(10, attemptId);
    }

    [Fact]
    public void CaseSensitiveKeys_GetSeparateShards()
    {
        var livePath = Path.Combine(_dir, "weekly.json");
        using var provider = BuildProvider(livePath);
        var config = new WeeklyRewardClaimAttemptHostConfiguration(livePath);
        Assert.NotEqual(config.ArchiveStorePathForPeriod("Week-1"), config.ArchiveStorePathForPeriod("week-1"));
        var resolver = provider.GetRequiredService<IWeeklyRewardClaimAttemptArchiveResolver>();
        var store = provider.GetRequiredService<WeeklyRewardClaimAttemptFileStore>();
        using (store.TryAcquireExclusiveLease(out _))
            store.Write(Ledger(
                Entry(1, "Week-1", "a", WeeklyRewardClaimAttemptPhase.Confirmed),
                Entry(2, "week-1", "b", WeeklyRewardClaimAttemptPhase.Confirmed)));
        var entry = provider.GetRequiredService<WeeklyRewardClaimAttemptLocalEntry>();
        Assert.Equal(WeeklyRewardClaimAttemptArchiveCoordinator.ArchiveOutcome.Archived, entry.Archive(WeeksCase));
        Assert.True(File.Exists(config.ArchiveStorePathForPeriod("Week-1")));
        Assert.True(File.Exists(config.ArchiveStorePathForPeriod("week-1")));
        Assert.Empty(store.Read().Ledger!.Entries);
    }
}