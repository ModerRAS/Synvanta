using System.Collections.Immutable;
using MyGardenWorld.Game.CyclicStory;
using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.CyclicStory;

namespace MyGardenWorld.Game.Tests;

public sealed class CyclicNoteAttemptArchiveCoordinatorTests
{
    private sealed class MemoryStore : ICyclicNoteAttemptStore
    {
        public CyclicNoteAttemptLedger Current = CyclicNoteAttemptLedger.Empty;
        public int WriteCount;
        public bool LeaseHeld;

        public CyclicNoteAttemptFileRead Read() => new(CyclicNoteAttemptFileStatus.Valid, Current, null);

        public void Write(CyclicNoteAttemptLedger ledger)
        {
            WriteCount++;
            Current = ledger;
        }

        public ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage)
        {
            errorMessage = null;
            if (LeaseHeld) { errorMessage = "held"; return null; }
            LeaseHeld = true;
            return new Release(() => LeaseHeld = false);
        }

        private sealed class Release(Action release) : ILedgerLease
        {
            private Action? _release = release;
            public void Dispose() => Interlocked.Exchange(ref _release, null)?.Invoke();
        }
    }

    private sealed class MemoryResolver : ICyclicNoteAttemptArchiveResolver
    {
        public readonly Dictionary<string, MemoryStore> Stores = new(StringComparer.Ordinal);

        public ICyclicNoteAttemptStore ForPeriod(string periodKey)
            => Stores.TryGetValue(periodKey, out var store) ? store : Stores[periodKey] = new MemoryStore();

        public IReadOnlyList<string> KnownPeriodKeys() => Stores.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray();

        public string PathForPeriod(string periodKey) => "memory-" + periodKey;
    }

    private static readonly string[] P1 = ["period-1"];
    private static readonly string[] PeriodsAB = ["period-a", "period-b"];
    private static readonly string[] BadKeySet = ["period-1", ""];

    private static CyclicNoteAttemptEntry Entry(long id, long batchId = 1, string periodKey = "period-1", long taskId = 10, CyclicNoteAttemptPhase phase = CyclicNoteAttemptPhase.Confirmed)
        => new(id, new CyclicNoteAttemptKey(batchId, periodKey, taskId), phase);

    private static CyclicNoteAttemptLedger Ledger(params CyclicNoteAttemptEntry[] entries) => new(entries.ToImmutableArray());

    [Fact]
    public void Archive_MovesOnlyClosedPeriodTerminalEntries()
    {
        var live = new MemoryStore { Current = Ledger(Entry(1), Entry(2, batchId: 2, periodKey: "period-2", taskId: 20), Entry(3, taskId: 30, phase: CyclicNoteAttemptPhase.Pending)) };
        var resolver = new MemoryResolver();
        Assert.Equal(CyclicNoteAttemptArchiveCoordinator.ArchiveOutcome.Archived,
            CyclicNoteAttemptArchiveCoordinator.Archive(live, resolver, P1));
        Assert.Equal(2, live.Current.Entries.Length);
        Assert.Equal(2, live.Current.Entries[0].AttemptId);
        Assert.Equal(3, live.Current.Entries[1].AttemptId);
        Assert.Single(resolver.Stores["period-1"].Current.Entries);
        Assert.Equal(1, resolver.Stores["period-1"].Current.Entries[0].AttemptId);
        Assert.False(live.LeaseHeld);
    }

    [Fact]
    public void Archive_MovesAbandonedAsTerminal()
    {
        var live = new MemoryStore { Current = Ledger(Entry(1, phase: CyclicNoteAttemptPhase.Abandoned)) };
        var resolver = new MemoryResolver();
        Assert.Equal(CyclicNoteAttemptArchiveCoordinator.ArchiveOutcome.Archived,
            CyclicNoteAttemptArchiveCoordinator.Archive(live, resolver, P1));
        Assert.Empty(live.Current.Entries);
        Assert.Equal(CyclicNoteAttemptPhase.Abandoned, resolver.Stores["period-1"].Current.Entries[0].Phase);
    }

    [Fact]
    public void Archive_NoArchivableEntriesWritesNothing()
    {
        var live = new MemoryStore { Current = Ledger(Entry(1, phase: CyclicNoteAttemptPhase.Pending)) };
        var resolver = new MemoryResolver();
        Assert.Equal(CyclicNoteAttemptArchiveCoordinator.ArchiveOutcome.NoArchivableEntries,
            CyclicNoteAttemptArchiveCoordinator.Archive(live, resolver, P1));
        Assert.Equal(0, live.WriteCount);
        Assert.Empty(resolver.Stores);
    }

    [Fact]
    public void Archive_EmptyClosedSetWritesNothing()
    {
        var live = new MemoryStore { Current = Ledger(Entry(1)) };
        var resolver = new MemoryResolver();
        Assert.Equal(CyclicNoteAttemptArchiveCoordinator.ArchiveOutcome.NoArchivableEntries,
            CyclicNoteAttemptArchiveCoordinator.Archive(live, resolver, Array.Empty<string>()));
        Assert.Equal(0, live.WriteCount);
    }

    [Fact]
    public void Archive_NullClosedSetIsUnavailable()
    {
        var live = new MemoryStore { Current = Ledger(Entry(1)) };
        Assert.Equal(CyclicNoteAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            CyclicNoteAttemptArchiveCoordinator.Archive(live, new MemoryResolver(), null!));
        Assert.Equal(0, live.WriteCount);
    }

    [Fact]
    public void Archive_InvalidClosedKeyIsUnavailableWithoutWrites()
    {
        var live = new MemoryStore { Current = Ledger(Entry(1)) };
        Assert.Equal(CyclicNoteAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            CyclicNoteAttemptArchiveCoordinator.Archive(live, new MemoryResolver(), BadKeySet));
        Assert.Equal(0, live.WriteCount);
    }

    [Fact]
    public void Archive_TwoPeriodsCreateTwoShards()
    {
        var live = new MemoryStore { Current = Ledger(Entry(1, periodKey: "period-a"), Entry(2, batchId: 2, periodKey: "period-b", taskId: 20)) };
        var resolver = new MemoryResolver();
        Assert.Equal(CyclicNoteAttemptArchiveCoordinator.ArchiveOutcome.Archived,
            CyclicNoteAttemptArchiveCoordinator.Archive(live, resolver, PeriodsAB));
        Assert.Empty(live.Current.Entries);
        Assert.Single(resolver.Stores["period-a"].Current.Entries);
        Assert.Single(resolver.Stores["period-b"].Current.Entries);
    }

    [Fact]
    public void Archive_MergesIntoExistingShardSortedByAttemptId()
    {
        var resolver = new MemoryResolver();
        resolver.Stores["period-1"] = new MemoryStore { Current = Ledger(Entry(5, taskId: 50)) };
        var live = new MemoryStore { Current = Ledger(Entry(3, taskId: 30)) };
        Assert.Equal(CyclicNoteAttemptArchiveCoordinator.ArchiveOutcome.Archived,
            CyclicNoteAttemptArchiveCoordinator.Archive(live, resolver, P1));
        var shard = resolver.Stores["period-1"].Current;
        Assert.Equal(2, shard.Entries.Length);
        Assert.Equal(3, shard.Entries[0].AttemptId);
        Assert.Equal(5, shard.Entries[1].AttemptId);
    }

    [Fact]
    public void Archive_OverCapShardIsUnavailableAndLiveUnchanged()
    {
        var resolver = new MemoryResolver();
        resolver.Stores["period-1"] = new MemoryStore();
        var live = new MemoryStore { Current = Ledger(Entry(501, taskId: 501)) };
        // Seed a 500-entry shard for the same period by direct merge-free setup via many entries:
        var entries = Enumerable.Range(1, 500).Select(i => Entry(i, taskId: i)).ToArray();
        resolver.Stores["period-1"].Current = Ledger(entries);
        Assert.Equal(CyclicNoteAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            CyclicNoteAttemptArchiveCoordinator.Archive(live, resolver, P1));
        Assert.Equal(0, live.WriteCount);
        Assert.Equal(0, resolver.Stores["period-1"].WriteCount);
    }

    [Fact]
    public void Archive_NullStoreOrResolverIsUnavailable()
    {
        Assert.Equal(CyclicNoteAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            CyclicNoteAttemptArchiveCoordinator.Archive(null!, new MemoryResolver(), P1));
        Assert.Equal(CyclicNoteAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            CyclicNoteAttemptArchiveCoordinator.Archive(new MemoryStore(), null!, P1));
    }
}
