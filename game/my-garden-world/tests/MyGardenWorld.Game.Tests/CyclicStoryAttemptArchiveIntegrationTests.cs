using System.Collections.Immutable;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.CyclicStory;
using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Host;
using MyGardenWorld.Rules.CyclicStory;

namespace MyGardenWorld.Game.Tests;

public sealed class CyclicStoryAttemptArchiveIntegrationTests : IDisposable
{
    private static readonly string[] P1 = ["period-1"];
    private static readonly string[] PeriodsCase = ["Period-1", "period-1"];

    private readonly string _dir;

    public CyclicStoryAttemptArchiveIntegrationTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "cyclic-story-archive-" + Guid.NewGuid().ToString("N"));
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
        services.AddMyGardenWorldCyclicStoryAttempt(new CyclicStoryAttemptHostConfiguration(livePath));
        return services.BuildServiceProvider();
    }

    private static CyclicStoryAttemptLedger Ledger(params CyclicStoryAttemptEntry[] entries)
        => new(entries.ToImmutableArray());

    private static CyclicStoryAttemptEntry Entry(long id, long batchId, string periodKey, long orderIdx, CyclicStoryAttemptPhase phase)
        => new(id, new CyclicStoryAttemptKey(batchId, periodKey, orderIdx), phase);

    [Fact]
    public void Archive_RealFiles_MovesClosedPeriodTerminalEntriesToHexShard()
    {
        var livePath = Path.Combine(_dir, "cyclic-story.json");
        using var provider = BuildProvider(livePath);
        var store = provider.GetRequiredService<CyclicStoryAttemptFileStore>();
        using (store.TryAcquireExclusiveLease(out _))
        {
            store.Write(Ledger(
                Entry(1, 1, "period-1", 10, CyclicStoryAttemptPhase.Confirmed),
                Entry(2, 1, "period-1", 11, CyclicStoryAttemptPhase.Pending),
                Entry(3, 2, "period-2", 20, CyclicStoryAttemptPhase.Confirmed),
                Entry(4, 1, "period-1", 12, CyclicStoryAttemptPhase.BusinessRejected)));
        }
        var entry = provider.GetRequiredService<CyclicStoryAttemptLocalEntry>();
        Assert.Equal(CyclicStoryAttemptArchiveCoordinator.ArchiveOutcome.Archived, entry.Archive(P1));
        var shardPath = new CyclicStoryAttemptHostConfiguration(livePath).ArchiveStorePathForPeriod("period-1");
        Assert.True(File.Exists(shardPath));
        Assert.Equal("cyclic-story-archive-" + Convert.ToHexString(Encoding.UTF8.GetBytes("period-1")).ToLowerInvariant() + ".json", Path.GetFileName(shardPath));
        var shard = new CyclicStoryAttemptFileStore(shardPath, provider.GetRequiredService<IAtomicLedgerStorage>());
        Assert.Equal(new long[] { 1, 4 }, shard.Read().Ledger!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.Equal(new long[] { 2, 3 }, store.Read().Ledger!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Fact]
    public void KnownPeriodKeys_RejectsMalformedArchiveFileName()
    {
        var livePath = Path.Combine(_dir, "cyclic-story.json");
        using var provider = BuildProvider(livePath);
        File.WriteAllText(Path.Combine(_dir, "cyclic-story-archive-zzzz.json"), "{}");
        var resolver = provider.GetRequiredService<ICyclicStoryAttemptArchiveResolver>();
        Assert.Throws<IOException>(() => resolver.KnownPeriodKeys());
    }

    [Fact]
    public void KnownPeriodKeys_IgnoresUnrelatedFilesAndDecodesHex()
    {
        var livePath = Path.Combine(_dir, "cyclic-story.json");
        using var provider = BuildProvider(livePath);
        File.WriteAllText(Path.Combine(_dir, "other-archive-6162.json"), "{}");
        File.WriteAllText(Path.Combine(_dir, "cyclic-story-archive-706572696f642d31.json"), "{}");
        var resolver = provider.GetRequiredService<ICyclicStoryAttemptArchiveResolver>();
        Assert.Equal(P1, resolver.KnownPeriodKeys());
    }

    [Fact]
    public void Archive_RealFiles_MalformedShardName_ReturnsUnavailableAndWritesNothing()
    {
        var livePath = Path.Combine(_dir, "cyclic-story.json");
        using var provider = BuildProvider(livePath);
        var store = provider.GetRequiredService<CyclicStoryAttemptFileStore>();
        using (store.TryAcquireExclusiveLease(out _))
            store.Write(Ledger(Entry(1, 1, "period-1", 10, CyclicStoryAttemptPhase.Confirmed)));
        var liveBefore = File.ReadAllBytes(livePath);
        File.WriteAllText(Path.Combine(_dir, "cyclic-story-archive-ZZ.json"), "{}");
        var entry = provider.GetRequiredService<CyclicStoryAttemptLocalEntry>();
        Assert.Equal(CyclicStoryAttemptArchiveCoordinator.ArchiveOutcome.Unavailable, entry.Archive(P1));
        Assert.Equal(liveBefore, File.ReadAllBytes(livePath));
        Assert.False(File.Exists(new CyclicStoryAttemptHostConfiguration(livePath).ArchiveStorePathForPeriod("period-1")));
    }

    [Fact]
    public void Archive_RealFiles_UnrelatedFilesAreIgnoredAndArchiveSucceeds()
    {
        var livePath = Path.Combine(_dir, "cyclic-story.json");
        using var provider = BuildProvider(livePath);
        var store = provider.GetRequiredService<CyclicStoryAttemptFileStore>();
        using (store.TryAcquireExclusiveLease(out _))
            store.Write(Ledger(Entry(1, 1, "period-1", 10, CyclicStoryAttemptPhase.Confirmed)));
        File.WriteAllText(Path.Combine(_dir, "other-archive-ZZ.json"), "{}");
        File.WriteAllText(Path.Combine(_dir, "cyclic-story-archive-ZZ.txt"), "{}");
        var entry = provider.GetRequiredService<CyclicStoryAttemptLocalEntry>();
        Assert.Equal(CyclicStoryAttemptArchiveCoordinator.ArchiveOutcome.Archived, entry.Archive(P1));
        Assert.True(File.Exists(new CyclicStoryAttemptHostConfiguration(livePath).ArchiveStorePathForPeriod("period-1")));
    }

    [Fact]
    public void CaseSensitivePeriodKeysUseSeparateShards()
    {
        var livePath = Path.Combine(_dir, "cyclic-story.json");
        using var provider = BuildProvider(livePath);
        var store = provider.GetRequiredService<CyclicStoryAttemptFileStore>();
        using (store.TryAcquireExclusiveLease(out _))
        {
            store.Write(Ledger(
                Entry(1, 1, "Period-1", 10, CyclicStoryAttemptPhase.Confirmed),
                Entry(2, 2, "period-1", 20, CyclicStoryAttemptPhase.Confirmed)));
        }
        var entry = provider.GetRequiredService<CyclicStoryAttemptLocalEntry>();
        Assert.Equal(CyclicStoryAttemptArchiveCoordinator.ArchiveOutcome.Archived, entry.Archive(PeriodsCase));
        Assert.True(File.Exists(new CyclicStoryAttemptHostConfiguration(livePath).ArchiveStorePathForPeriod("Period-1")));
        Assert.True(File.Exists(new CyclicStoryAttemptHostConfiguration(livePath).ArchiveStorePathForPeriod("period-1")));
        Assert.Empty(store.Read().Ledger!.Entries);
    }

    [Fact]
    public void ReserveNext_RealFiles_UsesShardHighWaterAndRejectsArchivedKey()
    {
        var livePath = Path.Combine(_dir, "cyclic-story.json");
        using var provider = BuildProvider(livePath);
        var entry = provider.GetRequiredService<CyclicStoryAttemptLocalEntry>();
        Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Applied, entry.ReserveNext(1, "period-1", 10, out var firstId).Status);
        Assert.Equal(1, firstId);
        Assert.Equal(CyclicStoryAttemptArchiveCoordinator.ArchiveOutcome.NoArchivableEntries, entry.Archive(P1)); // still Pending
        var store = provider.GetRequiredService<CyclicStoryAttemptFileStore>();
        using (store.TryAcquireExclusiveLease(out _))
        {
            var ledger = store.Read().Ledger!;
            store.Write(ledger with { Entries = ledger.Entries.SetItem(0, ledger.Entries[0] with { Phase = CyclicStoryAttemptPhase.Confirmed }) });
        }
        Assert.Equal(CyclicStoryAttemptArchiveCoordinator.ArchiveOutcome.Archived, entry.Archive(P1));
        var rejected = entry.ReserveNext(1, "period-1", 10, out var rejectedId);
        Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Rejected, rejected.Status);
        Assert.Equal(0, rejectedId);
        var next = entry.ReserveNext(2, "period-2", 20, out var nextId);
        Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Applied, next.Status);
        Assert.Equal(2, nextId);
    }
}