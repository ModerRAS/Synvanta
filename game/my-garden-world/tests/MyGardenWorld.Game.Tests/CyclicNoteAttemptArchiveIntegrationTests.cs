using System.Collections.Immutable;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using MyGardenWorld.Game.CyclicStory;
using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Host;
using MyGardenWorld.Rules.CyclicStory;

namespace MyGardenWorld.Game.Tests;

public sealed class CyclicNoteAttemptArchiveIntegrationTests : IDisposable
{
    private static readonly string[] P1 = ["period-1"];
    private static readonly string[] PeriodsCase = ["Period-1", "period-1"];

    private readonly string _dir;

    public CyclicNoteAttemptArchiveIntegrationTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "cyclic-note-archive-" + Guid.NewGuid().ToString("N"));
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
        services.AddMyGardenWorldCyclicNoteAttempt(new CyclicNoteAttemptHostConfiguration(livePath));
        return services.BuildServiceProvider();
    }

    private static CyclicNoteAttemptLedger Ledger(params CyclicNoteAttemptEntry[] entries)
        => new(entries.ToImmutableArray());

    private static CyclicNoteAttemptEntry Entry(long id, long batchId, string periodKey, long taskId, CyclicNoteAttemptPhase phase)
        => new(id, new CyclicNoteAttemptKey(batchId, periodKey, taskId), phase);

    [Fact]
    public void Archive_RealFiles_MovesClosedPeriodTerminalEntriesToHexShard()
    {
        var livePath = Path.Combine(_dir, "cyclic-note.json");
        using var provider = BuildProvider(livePath);
        var store = provider.GetRequiredService<CyclicNoteAttemptFileStore>();
        using (store.TryAcquireExclusiveLease(out _))
        {
            store.Write(Ledger(
                Entry(1, 1, "period-1", 10, CyclicNoteAttemptPhase.Confirmed),
                Entry(2, 1, "period-1", 11, CyclicNoteAttemptPhase.Pending),
                Entry(3, 2, "period-2", 20, CyclicNoteAttemptPhase.Confirmed),
                Entry(4, 1, "period-1", 12, CyclicNoteAttemptPhase.Abandoned)));
        }
        var entry = provider.GetRequiredService<CyclicNoteAttemptLocalEntry>();
        Assert.Equal(CyclicNoteAttemptArchiveCoordinator.ArchiveOutcome.Archived, entry.Archive(P1));
        var shardPath = new CyclicNoteAttemptHostConfiguration(livePath).ArchiveStorePathForPeriod("period-1");
        Assert.True(File.Exists(shardPath));
        Assert.Equal("cyclic-note-archive-" + Convert.ToHexString(Encoding.UTF8.GetBytes("period-1")).ToLowerInvariant() + ".json", Path.GetFileName(shardPath));
        var shard = new CyclicNoteAttemptFileStore(shardPath, provider.GetRequiredService<IAtomicLedgerStorage>());
        Assert.Equal(new long[] { 1, 4 }, shard.Read().Ledger!.Entries.Select(e => e.AttemptId).ToArray());
        Assert.Equal(new long[] { 2, 3 }, store.Read().Ledger!.Entries.Select(e => e.AttemptId).ToArray());
    }

    [Fact]
    public void KnownPeriodKeys_RejectsMalformedArchiveFileName()
    {
        var livePath = Path.Combine(_dir, "cyclic-note.json");
        using var provider = BuildProvider(livePath);
        File.WriteAllText(Path.Combine(_dir, "cyclic-note-archive-zzzz.json"), "{}");
        var resolver = provider.GetRequiredService<ICyclicNoteAttemptArchiveResolver>();
        Assert.Throws<IOException>(() => resolver.KnownPeriodKeys());
    }

    [Fact]
    public void KnownPeriodKeys_IgnoresUnrelatedFilesAndDecodesHex()
    {
        var livePath = Path.Combine(_dir, "cyclic-note.json");
        using var provider = BuildProvider(livePath);
        File.WriteAllText(Path.Combine(_dir, "other-archive-6162.json"), "{}");
        File.WriteAllText(Path.Combine(_dir, "cyclic-note-archive-706572696f642d31.json"), "{}");
        var resolver = provider.GetRequiredService<ICyclicNoteAttemptArchiveResolver>();
        Assert.Equal(P1, resolver.KnownPeriodKeys());
    }

    [Fact]
    public void Archive_RealFiles_MalformedShardName_ReturnsUnavailableAndWritesNothing()
    {
        var livePath = Path.Combine(_dir, "cyclic-note.json");
        using var provider = BuildProvider(livePath);
        var store = provider.GetRequiredService<CyclicNoteAttemptFileStore>();
        using (store.TryAcquireExclusiveLease(out _))
            store.Write(Ledger(Entry(1, 1, "period-1", 10, CyclicNoteAttemptPhase.Confirmed)));
        var liveBefore = File.ReadAllBytes(livePath);
        File.WriteAllText(Path.Combine(_dir, "cyclic-note-archive-ZZ.json"), "{}");
        var entry = provider.GetRequiredService<CyclicNoteAttemptLocalEntry>();
        Assert.Equal(CyclicNoteAttemptArchiveCoordinator.ArchiveOutcome.Unavailable, entry.Archive(P1));
        Assert.Equal(liveBefore, File.ReadAllBytes(livePath));
        Assert.False(File.Exists(new CyclicNoteAttemptHostConfiguration(livePath).ArchiveStorePathForPeriod("period-1")));
    }

    [Fact]
    public void Archive_RealFiles_UnrelatedFilesAreIgnoredAndArchiveSucceeds()
    {
        var livePath = Path.Combine(_dir, "cyclic-note.json");
        using var provider = BuildProvider(livePath);
        var store = provider.GetRequiredService<CyclicNoteAttemptFileStore>();
        using (store.TryAcquireExclusiveLease(out _))
            store.Write(Ledger(Entry(1, 1, "period-1", 10, CyclicNoteAttemptPhase.Confirmed)));
        File.WriteAllText(Path.Combine(_dir, "other-archive-ZZ.json"), "{}");
        File.WriteAllText(Path.Combine(_dir, "cyclic-note-archive-ZZ.txt"), "{}");
        var entry = provider.GetRequiredService<CyclicNoteAttemptLocalEntry>();
        Assert.Equal(CyclicNoteAttemptArchiveCoordinator.ArchiveOutcome.Archived, entry.Archive(P1));
        Assert.True(File.Exists(new CyclicNoteAttemptHostConfiguration(livePath).ArchiveStorePathForPeriod("period-1")));
    }

    [Fact]
    public void CaseSensitivePeriodKeysUseSeparateShards()
    {
        var livePath = Path.Combine(_dir, "cyclic-note.json");
        using var provider = BuildProvider(livePath);
        var store = provider.GetRequiredService<CyclicNoteAttemptFileStore>();
        using (store.TryAcquireExclusiveLease(out _))
        {
            store.Write(Ledger(
                Entry(1, 1, "Period-1", 10, CyclicNoteAttemptPhase.Confirmed),
                Entry(2, 2, "period-1", 20, CyclicNoteAttemptPhase.Confirmed)));
        }
        var entry = provider.GetRequiredService<CyclicNoteAttemptLocalEntry>();
        Assert.Equal(CyclicNoteAttemptArchiveCoordinator.ArchiveOutcome.Archived, entry.Archive(PeriodsCase));
        Assert.True(File.Exists(new CyclicNoteAttemptHostConfiguration(livePath).ArchiveStorePathForPeriod("Period-1")));
        Assert.True(File.Exists(new CyclicNoteAttemptHostConfiguration(livePath).ArchiveStorePathForPeriod("period-1")));
        Assert.Empty(store.Read().Ledger!.Entries);
    }

    [Fact]
    public void ReserveNext_RealFiles_UsesShardHighWaterAndRejectsArchivedKey()
    {
        var livePath = Path.Combine(_dir, "cyclic-note.json");
        using var provider = BuildProvider(livePath);
        var entry = provider.GetRequiredService<CyclicNoteAttemptLocalEntry>();
        Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Applied, entry.ReserveNext(1, "period-1", 10, out var firstId).Status);
        Assert.Equal(1, firstId);
        Assert.Equal(CyclicNoteAttemptArchiveCoordinator.ArchiveOutcome.NoArchivableEntries, entry.Archive(P1)); // still Pending
        var store = provider.GetRequiredService<CyclicNoteAttemptFileStore>();
        using (store.TryAcquireExclusiveLease(out _))
        {
            var ledger = store.Read().Ledger!;
            store.Write(ledger with { Entries = ledger.Entries.SetItem(0, ledger.Entries[0] with { Phase = CyclicNoteAttemptPhase.Confirmed }) });
        }
        Assert.Equal(CyclicNoteAttemptArchiveCoordinator.ArchiveOutcome.Archived, entry.Archive(P1));
        var rejected = entry.ReserveNext(1, "period-1", 10, out var rejectedId);
        Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Rejected, rejected.Status);
        Assert.Equal(0, rejectedId);
        var next = entry.ReserveNext(2, "period-2", 20, out var nextId);
        Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Applied, next.Status);
        Assert.Equal(2, nextId);
    }
}
