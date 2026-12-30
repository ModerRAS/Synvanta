using System.Collections.Immutable;
using MyGardenWorld.Game.CyclicStory;
using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.CyclicStory;

namespace MyGardenWorld.Game.Tests;

public sealed class CyclicStoryAttemptLocalEntryTests
{
    private sealed class MemoryStore : ICyclicStoryAttemptStore
    {
        public CyclicStoryAttemptLedger Current = CyclicStoryAttemptLedger.Empty;
        public int WriteCount;
        public bool LeaseHeld;

        public CyclicStoryAttemptFileRead Read() => new(CyclicStoryAttemptFileStatus.Valid, Current, null);

        public void Write(CyclicStoryAttemptLedger ledger)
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

    private sealed class MemoryResolver : ICyclicStoryAttemptArchiveResolver
    {
        public readonly Dictionary<string, MemoryStore> Stores = new(StringComparer.Ordinal);

        public ICyclicStoryAttemptStore ForPeriod(string periodKey)
            => Stores.TryGetValue(periodKey, out var store) ? store : Stores[periodKey] = new MemoryStore();

        public IReadOnlyList<string> KnownPeriodKeys() => Stores.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray();

        public string PathForPeriod(string periodKey) => "memory-" + periodKey;
    }

    private static readonly string[] P1 = ["period-1"];

    private static CyclicStoryAttemptEntry Entry(long id, long batchId = 1, string periodKey = "period-1", long orderIdx = 10, CyclicStoryAttemptPhase phase = CyclicStoryAttemptPhase.Confirmed)
        => new(id, new CyclicStoryAttemptKey(batchId, periodKey, orderIdx), phase);

    private static CyclicStoryAttemptLedger Ledger(params CyclicStoryAttemptEntry[] entries) => new(entries.ToImmutableArray());

    [Fact]
    public void ReserveNext_ReservesWithNextId()
    {
        var live = new MemoryStore();
        var entry = new CyclicStoryAttemptLocalEntry(live, new MemoryResolver());
        var result = entry.ReserveNext(1, "period-1", 10, out var attemptId);
        Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Applied, result.Status);
        Assert.Equal(1, attemptId);
        Assert.Single(live.Current.Entries);
        Assert.Equal(CyclicStoryAttemptPhase.Pending, live.Current.Entries[0].Phase);
    }

    [Fact]
    public void ReserveNext_UsesMaxIdAcrossArchiveShardsPlusOne()
    {
        var resolver = new MemoryResolver();
        resolver.Stores["period-1"] = new MemoryStore { Current = Ledger(Entry(7, orderIdx: 70)) };
        resolver.Stores["period-2"] = new MemoryStore { Current = Ledger(Entry(3, batchId: 2, periodKey: "period-2", orderIdx: 30)) };
        var live = new MemoryStore { Current = Ledger(Entry(5, batchId: 3, periodKey: "period-3", orderIdx: 50, phase: CyclicStoryAttemptPhase.BusinessRejected)) };
        var entry = new CyclicStoryAttemptLocalEntry(live, resolver);
        var result = entry.ReserveNext(9, "period-9", 90, out var attemptId);
        Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Applied, result.Status);
        Assert.Equal(8, attemptId);
    }

    [Fact]
    public void ReserveNext_RejectsKeyAlreadyInLive()
    {
        var live = new MemoryStore { Current = Ledger(Entry(1)) };
        var entry = new CyclicStoryAttemptLocalEntry(live, new MemoryResolver());
        var result = entry.ReserveNext(1, "period-1", 10, out var attemptId);
        Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Rejected, result.Status);
        Assert.Equal(0, attemptId);
        Assert.Equal(0, live.WriteCount);
    }

    [Fact]
    public void ReserveNext_RejectsArchivedKeyPermanently()
    {
        var resolver = new MemoryResolver();
        resolver.Stores["period-1"] = new MemoryStore { Current = Ledger(Entry(4)) };
        var live = new MemoryStore();
        var entry = new CyclicStoryAttemptLocalEntry(live, resolver);
        var result = entry.ReserveNext(1, "period-1", 10, out var attemptId);
        Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Rejected, result.Status);
        Assert.Equal("cyclic-story-attempt-target-already-recorded", result.Reason);
        Assert.Equal(0, attemptId);
        Assert.Equal(0, live.WriteCount);
    }

    [Fact]
    public void ReserveNext_RejectsDuplicateInAnyShard()
    {
        var resolver = new MemoryResolver();
        resolver.Stores["period-9"] = new MemoryStore { Current = Ledger(Entry(2, batchId: 9, periodKey: "period-9", orderIdx: 90)) };
        var live = new MemoryStore();
        var entry = new CyclicStoryAttemptLocalEntry(live, resolver);
        var result = entry.ReserveNext(9, "period-9", 90, out var attemptId);
        Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Rejected, result.Status);
        Assert.Equal(0, attemptId);
        Assert.Equal(0, live.WriteCount);
    }

    [Fact]
    public void ReserveNext_SecondUnresolvedReservationIsRejected()
    {
        var live = new MemoryStore();
        var entry = new CyclicStoryAttemptLocalEntry(live, new MemoryResolver());
        Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Applied, entry.ReserveNext(1, "period-1", 10, out _).Status);
        var second = entry.ReserveNext(1, "period-1", 11, out var attemptId);
        Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Rejected, second.Status);
        Assert.Equal(0, attemptId);
    }

    [Fact]
    public void ReserveNext_InvalidPeriodKeyIsRejected()
    {
        var live = new MemoryStore();
        var entry = new CyclicStoryAttemptLocalEntry(live, new MemoryResolver());
        var result = entry.ReserveNext(1, "", 10, out var attemptId);
        Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Rejected, result.Status);
        Assert.Equal(0, attemptId);
        Assert.Equal(0, live.WriteCount);
    }

    [Fact]
    public void ReserveNext_LiveLeaseBusyIsUnavailable()
    {
        var live = new MemoryStore { LeaseHeld = true };
        var entry = new CyclicStoryAttemptLocalEntry(live, new MemoryResolver());
        var result = entry.ReserveNext(1, "period-1", 10, out var attemptId);
        Assert.Equal(CyclicStoryAttemptCoordinatorStatus.Unavailable, result.Status);
        Assert.Equal(0, attemptId);
    }

    [Fact]
    public void Archive_DelegatesWithClosedPeriodKeys()
    {
        var live = new MemoryStore { Current = Ledger(Entry(1)) };
        var entry = new CyclicStoryAttemptLocalEntry(live, new MemoryResolver());
        Assert.Equal(CyclicStoryAttemptArchiveCoordinator.ArchiveOutcome.Archived, entry.Archive(P1));
        Assert.Empty(live.Current.Entries);
    }
}