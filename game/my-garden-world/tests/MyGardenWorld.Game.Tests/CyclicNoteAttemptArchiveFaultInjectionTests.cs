using System.Collections.Immutable;
using MyGardenWorld.Game.CyclicStory;
using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.CyclicStory;

namespace MyGardenWorld.Game.Tests;

public sealed class CyclicNoteAttemptArchiveFaultInjectionTests
{
    private class FaultStore : ICyclicNoteAttemptStore
    {
        public CyclicNoteAttemptLedger Current = CyclicNoteAttemptLedger.Empty;
        public int WriteCount;
        public bool LeaseHeld;
        public Exception? ThrowOnAcquire;
        public Exception? ThrowOnRead;
        public Exception? ThrowOnWrite;
        public bool ReturnInvalidRead;
        public bool ThrowOnWriteReadBack;

        public CyclicNoteAttemptFileRead Read()
        {
            if (ThrowOnRead is not null) throw ThrowOnRead;
            if (ThrowOnWriteReadBack && WriteCount > 0) throw new IOException("readback");
            if (ReturnInvalidRead) return new(CyclicNoteAttemptFileStatus.Invalid, null, "fault");
            return new(CyclicNoteAttemptFileStatus.Valid, Current, null);
        }

        public virtual void Write(CyclicNoteAttemptLedger ledger)
        {
            if (ThrowOnWrite is not null) throw ThrowOnWrite;
            WriteCount++;
            Current = ledger;
        }

        public ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage)
        {
            errorMessage = null;
            if (ThrowOnAcquire is not null) throw ThrowOnAcquire;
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

    private sealed class WriteProbeStore : FaultStore
    {
        public Func<IReadOnlyList<bool>>? ProbeOnWrite;
        public IReadOnlyList<bool>? ShardLeaseBusyDuringWrite;
        public override void Write(CyclicNoteAttemptLedger ledger)
        {
            if (ProbeOnWrite is not null) ShardLeaseBusyDuringWrite = ProbeOnWrite();
            base.Write(ledger);
        }
    }

    private sealed class FaultResolver : ICyclicNoteAttemptArchiveResolver
    {
        public readonly Dictionary<string, FaultStore> Stores = new(StringComparer.Ordinal);
        public Exception? ThrowOnKnown;
        public Exception? ThrowOnForPeriod;
        public readonly HashSet<string> NullPeriods = new(StringComparer.Ordinal);

        public ICyclicNoteAttemptStore ForPeriod(string periodKey)
        {
            if (ThrowOnForPeriod is not null) throw ThrowOnForPeriod;
            if (NullPeriods.Contains(periodKey)) return null!;
            return Stores.TryGetValue(periodKey, out var store) ? store : Stores[periodKey] = new FaultStore();
        }

        public IReadOnlyList<string> KnownPeriodKeys()
        {
            if (ThrowOnKnown is not null) throw ThrowOnKnown;
            return Stores.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray();
        }

        public string PathForPeriod(string periodKey) => "fault-" + periodKey;
    }

    private static readonly string[] P1 = ["period-1"];
    private static readonly string[] PeriodsAB = ["period-a", "period-b"];
    private static readonly bool[] BothBusy = [true, true];

    private static CyclicNoteAttemptEntry Entry(long id, long batchId = 1, string periodKey = "period-1", long taskId = 10, CyclicNoteAttemptPhase phase = CyclicNoteAttemptPhase.Confirmed)
        => new(id, new CyclicNoteAttemptKey(batchId, periodKey, taskId), phase);

    private static CyclicNoteAttemptLedger Ledger(params CyclicNoteAttemptEntry[] entries) => new(entries.ToImmutableArray());

    private static void AssertLeasesReleased(params FaultStore[] stores)
    {
        foreach (var store in stores) Assert.False(store.LeaseHeld);
        foreach (var store in stores)
        {
            store.ThrowOnAcquire = null;
            var lease = store.TryAcquireExclusiveLease(out _);
            Assert.NotNull(lease);
            lease!.Dispose();
        }
    }

    [Fact]
    public void ArchiveLiveLeaseThrowMapsToUnavailableWithoutWrites()
    {
        var live = new FaultStore { Current = Ledger(Entry(1)), ThrowOnAcquire = new IOException("disk") };
        Assert.Equal(CyclicNoteAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            CyclicNoteAttemptArchiveCoordinator.Archive(live, new FaultResolver(), P1));
        Assert.Equal(0, live.WriteCount);
    }

    [Fact]
    public void ArchiveLiveReadThrowMapsToUnavailableWithoutWrites()
    {
        var live = new FaultStore { Current = Ledger(Entry(1)), ThrowOnRead = new UnauthorizedAccessException("denied") };
        Assert.Equal(CyclicNoteAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            CyclicNoteAttemptArchiveCoordinator.Archive(live, new FaultResolver(), P1));
        Assert.Equal(0, live.WriteCount);
    }

    [Fact]
    public void ArchiveLiveInvalidReadIsUnavailableAndReleasesLease()
    {
        var live = new FaultStore { Current = Ledger(Entry(1)), ReturnInvalidRead = true };
        Assert.Equal(CyclicNoteAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            CyclicNoteAttemptArchiveCoordinator.Archive(live, new FaultResolver(), P1));
        AssertLeasesReleased(live);
    }

    [Fact]
    public void ArchiveShardLeaseBusyIsUnavailableAndLiveUnchanged()
    {
        var resolver = new FaultResolver();
        var shard = new FaultStore { LeaseHeld = true };
        resolver.Stores["period-1"] = shard;
        var live = new FaultStore { Current = Ledger(Entry(1)) };
        Assert.Equal(CyclicNoteAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            CyclicNoteAttemptArchiveCoordinator.Archive(live, resolver, P1));
        Assert.Equal(0, live.WriteCount);
        Assert.Equal(0, shard.WriteCount);
        Assert.False(live.LeaseHeld);
        shard.LeaseHeld = false;
        AssertLeasesReleased(live);
    }

    [Fact]
    public void ArchiveShardWriteThrowKeepsLiveAndReleasesLeases()
    {
        var resolver = new FaultResolver();
        var shard = new FaultStore { ThrowOnWrite = new IOException("write") };
        resolver.Stores["period-1"] = shard;
        var live = new FaultStore { Current = Ledger(Entry(1)) };
        Assert.Equal(CyclicNoteAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            CyclicNoteAttemptArchiveCoordinator.Archive(live, resolver, P1));
        Assert.Equal(0, live.WriteCount);
        Assert.Single(live.Current.Entries);
        AssertLeasesReleased(live, shard);
    }

    [Fact]
    public void ArchiveWriteReadBackFailureIsUnavailableAndLiveUnchanged()
    {
        var resolver = new FaultResolver();
        var shard = new FaultStore { ThrowOnWriteReadBack = true };
        resolver.Stores["period-1"] = shard;
        var live = new FaultStore { Current = Ledger(Entry(1)) };
        Assert.Equal(CyclicNoteAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            CyclicNoteAttemptArchiveCoordinator.Archive(live, resolver, P1));
        Assert.Equal(0, live.WriteCount);
        AssertLeasesReleased(live, shard);
    }

    [Fact]
    public void ArchiveShardLeasesHeldDuringShardWrite()
    {
        var live = new FaultStore { Current = Ledger(Entry(1, periodKey: "period-a"), Entry(2, batchId: 2, periodKey: "period-b", taskId: 20)) };
        var resolver = new FaultResolver();
        var probeA = new WriteProbeStore();
        var probeB = new WriteProbeStore();
        resolver.Stores["period-a"] = probeA;
        resolver.Stores["period-b"] = probeB;
        probeA.ProbeOnWrite = () => new[] { probeA.LeaseHeld, probeB.LeaseHeld };
        probeB.ProbeOnWrite = () => new[] { probeA.LeaseHeld, probeB.LeaseHeld };
        Assert.Equal(CyclicNoteAttemptArchiveCoordinator.ArchiveOutcome.Archived,
            CyclicNoteAttemptArchiveCoordinator.Archive(live, resolver, PeriodsAB));
        Assert.Equal(BothBusy, probeA.ShardLeaseBusyDuringWrite);
        Assert.Equal(BothBusy, probeB.ShardLeaseBusyDuringWrite);
        AssertLeasesReleased(live, probeA, probeB);
    }

    [Fact]
    public void ArchivePartialWriteRetryIsIdempotent()
    {
        var live = new FaultStore { Current = Ledger(Entry(1, periodKey: "period-a"), Entry(2, batchId: 2, periodKey: "period-b", taskId: 20)) };
        var resolver = new FaultResolver();
        var shardB = new FaultStore { ThrowOnWrite = new IOException("second shard") };
        resolver.Stores["period-b"] = shardB;
        Assert.Equal(CyclicNoteAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            CyclicNoteAttemptArchiveCoordinator.Archive(live, resolver, PeriodsAB));
        Assert.Equal(2, live.Current.Entries.Length); // live still has both entries
        Assert.Single(resolver.Stores["period-a"].Current.Entries);
        shardB.ThrowOnWrite = null;
        Assert.Equal(CyclicNoteAttemptArchiveCoordinator.ArchiveOutcome.Archived,
            CyclicNoteAttemptArchiveCoordinator.Archive(live, resolver, PeriodsAB));
        Assert.Empty(live.Current.Entries);
        Assert.Single(resolver.Stores["period-a"].Current.Entries);
        Assert.Single(resolver.Stores["period-b"].Current.Entries);
    }

    [Fact]
    public void ArchiveForPeriodThrowIsUnavailable()
    {
        var live = new FaultStore { Current = Ledger(Entry(1)) };
        var resolver = new FaultResolver { ThrowOnForPeriod = new InvalidOperationException("boom") };
        Assert.Equal(CyclicNoteAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            CyclicNoteAttemptArchiveCoordinator.Archive(live, resolver, P1));
        Assert.Equal(0, live.WriteCount);
        AssertLeasesReleased(live);
    }

    [Fact]
    public void ReserveNext_KnownPeriodKeysThrowIsUnavailable()
    {
        var live = new FaultStore();
        var resolver = new FaultResolver { ThrowOnKnown = new IOException("known") };
        var entry = new CyclicNoteAttemptLocalEntry(live, resolver);
        var result = entry.ReserveNext(1, "period-1", 10, out var attemptId);
        Assert.Equal(CyclicNoteAttemptCoordinatorStatus.Unavailable, result.Status);
        Assert.Equal(0, attemptId);
        Assert.Equal(0, live.WriteCount);
        Assert.False(live.LeaseHeld);
    }

    [Fact]
    public void ArchiveForPeriodNullStoreIsUnavailable()
    {
        var live = new FaultStore { Current = Ledger(Entry(1)) };
        var resolver = new FaultResolver();
        resolver.NullPeriods.Add("period-1");
        Assert.Equal(CyclicNoteAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            CyclicNoteAttemptArchiveCoordinator.Archive(live, resolver, P1));
        Assert.Equal(0, live.WriteCount);
    }
}
