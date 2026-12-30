using System.Collections.Immutable;
using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Game.WeeklyRewards;
using MyGardenWorld.Rules.WeeklyRewards;

namespace MyGardenWorld.Game.Tests;

public sealed class WeeklyRewardClaimAttemptArchiveFaultInjectionTests
{
    private class FaultStore : IWeeklyRewardClaimAttemptStore
    {
        public WeeklyRewardClaimAttemptLedger Current = WeeklyRewardClaimAttemptLedger.Empty;
        public int WriteCount;
        public bool LeaseHeld;
        public Exception? ThrowOnAcquire;
        public Exception? ThrowOnRead;
        public Exception? ThrowOnWrite;
        public bool ReturnInvalidRead;
        public bool ThrowOnWriteReadBack;

        public WeeklyRewardClaimAttemptFileRead Read()
        {
            if (ThrowOnRead is not null) throw ThrowOnRead;
            if (ThrowOnWriteReadBack && WriteCount > 0) throw new IOException("readback");
            if (ReturnInvalidRead) return new(WeeklyRewardClaimAttemptFileStatus.Invalid, null, "fault");
            return new(WeeklyRewardClaimAttemptFileStatus.Valid, Current, null);
        }

        public virtual void Write(WeeklyRewardClaimAttemptLedger ledger)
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
        public override void Write(WeeklyRewardClaimAttemptLedger ledger)
        {
            if (ProbeOnWrite is not null) ShardLeaseBusyDuringWrite = ProbeOnWrite();
            base.Write(ledger);
        }
    }

    private sealed class FaultResolver : IWeeklyRewardClaimAttemptArchiveResolver
    {
        public readonly Dictionary<string, FaultStore> Stores = new(StringComparer.Ordinal);
        public Exception? ThrowOnKnown;
        public Exception? ThrowOnForPeriod;
        public readonly HashSet<string> NullPeriods = new(StringComparer.Ordinal);

        public IWeeklyRewardClaimAttemptStore ForPeriod(string periodKey)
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

    private static readonly string[] Week1 = ["week-1"];
    private static readonly string[] WeeksAB = ["a", "b"];
    private static readonly bool[] BothBusy = [true, true];

    private static WeeklyRewardClaimAttemptEntry Entry(long id, string weekKey = "week-1", string claimKey = "claim", WeeklyRewardClaimAttemptPhase phase = WeeklyRewardClaimAttemptPhase.Confirmed)
        => new(id, weekKey, WeeklyRewardClaimFamily.WeeklyActivity, claimKey, 1000, phase, WeeklyRewardClaimAttemptRules.NoRejection);

    private static WeeklyRewardClaimAttemptLedger Ledger(params WeeklyRewardClaimAttemptEntry[] entries) => new(entries.ToImmutableArray());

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
        Assert.Equal(WeeklyRewardClaimAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            WeeklyRewardClaimAttemptArchiveCoordinator.Archive(live, new FaultResolver(), Week1));
        Assert.Equal(0, live.WriteCount);
    }

    [Fact]
    public void ArchiveLiveReadThrowMapsToUnavailableWithoutWrites()
    {
        var live = new FaultStore { Current = Ledger(Entry(1)), ThrowOnRead = new UnauthorizedAccessException("denied") };
        Assert.Equal(WeeklyRewardClaimAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            WeeklyRewardClaimAttemptArchiveCoordinator.Archive(live, new FaultResolver(), Week1));
        Assert.Equal(0, live.WriteCount);
        Assert.False(live.LeaseHeld);
    }

    [Fact]
    public void ArchiveShardLeaseThrowMapsToUnavailableAndReleasesLive()
    {
        var live = new FaultStore { Current = Ledger(Entry(1)) };
        var resolver = new FaultResolver();
        resolver.Stores["week-1"] = new FaultStore { ThrowOnAcquire = new ArgumentException("bad") };
        Assert.Equal(WeeklyRewardClaimAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            WeeklyRewardClaimAttemptArchiveCoordinator.Archive(live, resolver, Week1));
        Assert.Equal(0, live.WriteCount);
        Assert.False(live.LeaseHeld);
    }

    [Fact]
    public void ArchiveShardReadThrowMapsToUnavailableAndReleasesAll()
    {
        var live = new FaultStore { Current = Ledger(Entry(1)) };
        var shard = new FaultStore { ThrowOnRead = new InvalidOperationException("bad") };
        var resolver = new FaultResolver();
        resolver.Stores["week-1"] = shard;
        Assert.Equal(WeeklyRewardClaimAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            WeeklyRewardClaimAttemptArchiveCoordinator.Archive(live, resolver, Week1));
        Assert.False(live.LeaseHeld);
        Assert.False(shard.LeaseHeld);
    }

    [Fact]
    public void ArchiveShardWriteThrowKeepsLiveAndReleasesAll()
    {
        var live = new FaultStore { Current = Ledger(Entry(1)) };
        var shard = new FaultStore { ThrowOnWrite = new IOException("disk") };
        var resolver = new FaultResolver();
        resolver.Stores["week-1"] = shard;
        Assert.Equal(WeeklyRewardClaimAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            WeeklyRewardClaimAttemptArchiveCoordinator.Archive(live, resolver, Week1));
        Assert.Equal(0, live.WriteCount);
        Assert.Single(live.Current.Entries);
        AssertLeasesReleased(live, shard);
    }

    [Fact]
    public void ArchiveSecondShardWriteThrowKeepsLiveAndFirstShardWritten()
    {
        var live = new FaultStore { Current = Ledger(Entry(1, weekKey: "a"), Entry(2, weekKey: "b")) };
        var resolver = new FaultResolver();
        resolver.Stores["b"] = new FaultStore { ThrowOnWrite = new IOException("disk") };
        Assert.Equal(WeeklyRewardClaimAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            WeeklyRewardClaimAttemptArchiveCoordinator.Archive(live, resolver, WeeksAB));
        Assert.Equal(0, live.WriteCount);
        Assert.Single(resolver.Stores["a"].Current.Entries);
        AssertLeasesReleased(live, resolver.Stores["b"]);
    }

    [Fact]
    public void ArchiveRetryAfterPartialWriteIsIdempotent()
    {
        var live = new FaultStore { Current = Ledger(Entry(1, weekKey: "a"), Entry(2, weekKey: "b")) };
        var resolver = new FaultResolver();
        var shardB = new FaultStore { ThrowOnWrite = new IOException("disk") };
        resolver.Stores["b"] = shardB;
        Assert.Equal(WeeklyRewardClaimAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            WeeklyRewardClaimAttemptArchiveCoordinator.Archive(live, resolver, WeeksAB));
        shardB.ThrowOnWrite = null;
        Assert.Equal(WeeklyRewardClaimAttemptArchiveCoordinator.ArchiveOutcome.Archived,
            WeeklyRewardClaimAttemptArchiveCoordinator.Archive(live, resolver, WeeksAB));
        Assert.Single(resolver.Stores["a"].Current.Entries);
        Assert.Single(resolver.Stores["b"].Current.Entries);
        Assert.Empty(live.Current.Entries);
    }

    [Fact]
    public void ArchiveNullResolverStoreIsUnavailable()
    {
        var live = new FaultStore { Current = Ledger(Entry(1)) };
        var resolver = new FaultResolver();
        resolver.NullPeriods.Add("week-1");
        Assert.Equal(WeeklyRewardClaimAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            WeeklyRewardClaimAttemptArchiveCoordinator.Archive(live, resolver, Week1));
        Assert.Equal(0, live.WriteCount);
    }

    [Fact]
    public void ArchiveInvalidShardReadIsUnavailable()
    {
        var live = new FaultStore { Current = Ledger(Entry(1)) };
        var resolver = new FaultResolver();
        resolver.Stores["week-1"] = new FaultStore { ReturnInvalidRead = true };
        Assert.Equal(WeeklyRewardClaimAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            WeeklyRewardClaimAttemptArchiveCoordinator.Archive(live, resolver, Week1));
        Assert.Equal(0, live.WriteCount);
    }

    [Fact]
    public void ArchiveShardReadBackThrowIsUnavailable()
    {
        var live = new FaultStore { Current = Ledger(Entry(1)) };
        var resolver = new FaultResolver();
        resolver.Stores["week-1"] = new FaultStore { ThrowOnWriteReadBack = true };
        Assert.Equal(WeeklyRewardClaimAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            WeeklyRewardClaimAttemptArchiveCoordinator.Archive(live, resolver, Week1));
        Assert.Equal(0, live.WriteCount);
    }

    [Fact]
    public void ReserveNextHoldsShardLeasesDuringLiveWrite()
    {
        var live = new WriteProbeStore();
        var resolver = new FaultResolver();
        var shardA = new FaultStore();
        var shardB = new FaultStore();
        resolver.Stores["a"] = shardA;
        resolver.Stores["b"] = shardB;
        live.ProbeOnWrite = () => new List<bool> { shardA.LeaseHeld, shardB.LeaseHeld };
        Assert.Equal(WeeklyRewardClaimAttemptCoordinator.CoordinatorOutcome.Reserved,
            new WeeklyRewardClaimAttemptLocalEntry(live, resolver).ReserveNext("a", WeeklyRewardClaimFamily.WeeklyActivity, "new-claim", 1000, out var attemptId));
        Assert.Equal(1, attemptId);
        Assert.Equal(BothBusy, live.ShardLeaseBusyDuringWrite);
        AssertLeasesReleased(live, shardA, shardB);
    }

    [Fact]
    public void ReserveNextKnownPeriodsThrowMapsToUnavailable()
    {
        var live = new FaultStore();
        var resolver = new FaultResolver { ThrowOnKnown = new IOException("dir") };
        Assert.Equal(WeeklyRewardClaimAttemptCoordinator.CoordinatorOutcome.Unavailable,
            new WeeklyRewardClaimAttemptLocalEntry(live, resolver).ReserveNext("week-1", WeeklyRewardClaimFamily.WeeklyActivity, "claim", 1000, out var attemptId));
        Assert.Equal(0, attemptId);
        Assert.Equal(0, live.WriteCount);
    }

    [Fact]
    public void ReserveNextShardLeaseThrowReleasesLive()
    {
        var live = new FaultStore();
        var resolver = new FaultResolver();
        resolver.Stores["week-1"] = new FaultStore { ThrowOnAcquire = new IOException("disk") };
        Assert.Equal(WeeklyRewardClaimAttemptCoordinator.CoordinatorOutcome.Unavailable,
            new WeeklyRewardClaimAttemptLocalEntry(live, resolver).ReserveNext("week-1", WeeklyRewardClaimFamily.WeeklyActivity, "claim", 1000, out _));
        Assert.False(live.LeaseHeld);
    }

    [Fact]
    public void ReserveNextRejectsArchivedBusinessKeyPermanently()
    {
        var live = new FaultStore();
        var resolver = new FaultResolver();
        resolver.Stores["week-1"] = new FaultStore { Current = Ledger(Entry(7)) };
        Assert.Equal(WeeklyRewardClaimAttemptCoordinator.CoordinatorOutcome.ClaimWeekAlreadyAttempted,
            new WeeklyRewardClaimAttemptLocalEntry(live, resolver).ReserveNext("week-1", WeeklyRewardClaimFamily.WeeklyActivity, "claim", 1000, out var attemptId));
        Assert.Equal(0, attemptId);
        Assert.Equal(0, live.WriteCount);
    }

    [Fact]
    public void ArchiveForPeriodThrowMapsToUnavailableWithoutWrites()
    {
        var live = new FaultStore { Current = Ledger(Entry(1)) };
        var resolver = new FaultResolver { ThrowOnForPeriod = new UnauthorizedAccessException("denied") };
        Assert.Equal(WeeklyRewardClaimAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            WeeklyRewardClaimAttemptArchiveCoordinator.Archive(live, resolver, Week1));
        Assert.Equal(0, live.WriteCount);
        Assert.False(live.LeaseHeld);
    }

    [Fact]
    public void ReserveNextUsesGlobalHighWaterAcrossShards()
    {
        var live = new FaultStore { Current = Ledger(Entry(3, weekKey: "week-2", claimKey: "other", phase: WeeklyRewardClaimAttemptPhase.Pending)) };
        var resolver = new FaultResolver();
        resolver.Stores["week-1"] = new FaultStore { Current = Ledger(Entry(10)) };
        Assert.Equal(WeeklyRewardClaimAttemptCoordinator.CoordinatorOutcome.Reserved,
            new WeeklyRewardClaimAttemptLocalEntry(live, resolver).ReserveNext("week-2", WeeklyRewardClaimFamily.ScoreBox, "fresh", 1000, out var attemptId));
        Assert.Equal(11, attemptId);
    }
}