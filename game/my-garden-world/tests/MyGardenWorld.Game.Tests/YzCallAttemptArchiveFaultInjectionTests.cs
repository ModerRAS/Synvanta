using System.Collections.Immutable;
using MyGardenWorld.Game.ActivityRewards;
using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.ActivityRewards;

namespace MyGardenWorld.Game.Tests;

public sealed class YzCallAttemptArchiveFaultInjectionTests
{
    private class FaultStore : IYzCallAttemptStore
    {
        public YzCallAttemptLedger Current = YzCallAttemptLedger.Empty;
        public int WriteCount;
        public bool LeaseHeld;
        public Exception? ThrowOnAcquire;
        public Exception? ThrowOnRead;
        public Exception? ThrowOnWrite;
        public bool ReturnInvalidRead;

        public YzCallAttemptFileRead Read()
        {
            if (ThrowOnRead is not null) throw ThrowOnRead;
            if (ReturnInvalidRead) return new(YzCallAttemptFileStatus.Invalid, null, "fault");
            return new(YzCallAttemptFileStatus.Valid, Current, null);
        }

        public virtual void Write(YzCallAttemptLedger ledger)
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

    /// <summary>Live store whose Write probes whether the given shard stores are still
    /// lease-held at write time (the ReserveNext single-try invariant).</summary>
    private sealed class WriteProbeStore : FaultStore
    {
        public Func<IReadOnlyList<bool>>? ProbeOnWrite;
        public IReadOnlyList<bool>? ShardLeaseBusyDuringWrite;
        public override void Write(YzCallAttemptLedger ledger)
        {
            if (ProbeOnWrite is not null) ShardLeaseBusyDuringWrite = ProbeOnWrite();
            base.Write(ledger);
        }
    }

    private sealed class FaultResolver : IYzCallAttemptArchiveResolver
    {
        public readonly Dictionary<string, FaultStore> Stores = new(StringComparer.Ordinal);
        public Exception? ThrowOnKnown;
        public Exception? ThrowOnForMonth;
        public readonly HashSet<string> NullMonths = new(StringComparer.Ordinal);

        public IYzCallAttemptStore ForMonth(string monthKey)
        {
            if (ThrowOnForMonth is not null) throw ThrowOnForMonth;
            if (NullMonths.Contains(monthKey)) return null!;
            return Stores.TryGetValue(monthKey, out var store) ? store : Stores[monthKey] = new FaultStore();
        }

        public IReadOnlyList<string> KnownMonthKeys()
        {
            if (ThrowOnKnown is not null) throw ThrowOnKnown;
            return Stores.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray();
        }

        public string PathForMonth(string monthKey) => "fault-" + monthKey + ".json";
    }

    private static YzCallAttemptEntry Entry(long id, long batchId, int year, int month, int day, YzCallAttemptPhase phase = YzCallAttemptPhase.Attempted)
        => new(id, new YzCallAttemptKey(batchId, new DateOnly(year, month, day)), phase);

    private static YzCallAttemptLedger Ledger(params YzCallAttemptEntry[] entries) => new(entries.ToImmutableArray());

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
        var live = new FaultStore { Current = Ledger(Entry(1, 1, 2026, 11, 30)), ThrowOnAcquire = new IOException("disk") };
        Assert.Equal(YzCallAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            YzCallAttemptArchiveCoordinator.Archive(live, new FaultResolver(), new DateOnly(2026, 12, 1)));
        Assert.Equal(0, live.WriteCount);
    }

    [Fact]
    public void ArchiveLiveReadThrowMapsToUnavailableWithoutWrites()
    {
        var live = new FaultStore { Current = Ledger(Entry(1, 1, 2026, 11, 30)), ThrowOnRead = new UnauthorizedAccessException("denied") };
        Assert.Equal(YzCallAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            YzCallAttemptArchiveCoordinator.Archive(live, new FaultResolver(), new DateOnly(2026, 12, 1)));
        Assert.Equal(0, live.WriteCount);
        Assert.False(live.LeaseHeld);
    }

    [Fact]
    public void ArchiveForMonthThrowMapsToUnavailableWithoutWrites()
    {
        var live = new FaultStore { Current = Ledger(Entry(1, 1, 2026, 11, 30)) };
        var resolver = new FaultResolver { ThrowOnForMonth = new ArgumentException("bad month") };
        Assert.Equal(YzCallAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            YzCallAttemptArchiveCoordinator.Archive(live, resolver, new DateOnly(2026, 12, 1)));
        Assert.Equal(0, live.WriteCount);
        Assert.False(live.LeaseHeld);
    }

    [Fact]
    public void ArchiveSecondShardLeaseThrowReleasesEarlierLeasesAndWritesNothing()
    {
        var live = new FaultStore { Current = Ledger(Entry(1, 1, 2026, 11, 30), Entry(2, 2, 2026, 10, 31)) };
        var resolver = new FaultResolver();
        var oct = new FaultStore();
        var nov = new FaultStore { ThrowOnAcquire = new InvalidOperationException("busy") };
        resolver.Stores["2026-10"] = oct;
        resolver.Stores["2026-11"] = nov;
        Assert.Equal(YzCallAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            YzCallAttemptArchiveCoordinator.Archive(live, resolver, new DateOnly(2026, 12, 1)));
        Assert.Equal(0, live.WriteCount);
        Assert.Equal(0, oct.WriteCount);
        AssertLeasesReleased(live, oct);
        Assert.False(nov.LeaseHeld);
    }

    [Fact]
    public void ArchiveShardWriteThrowLeavesLiveUntouched()
    {
        var live = new FaultStore { Current = Ledger(Entry(1, 1, 2026, 11, 30)) };
        var resolver = new FaultResolver();
        var nov = new FaultStore { ThrowOnWrite = new IOException("write") };
        resolver.Stores["2026-11"] = nov;
        Assert.Equal(YzCallAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            YzCallAttemptArchiveCoordinator.Archive(live, resolver, new DateOnly(2026, 12, 1)));
        Assert.Equal(0, live.WriteCount);
        Assert.Single(live.Current.Entries);
        AssertLeasesReleased(live, nov);
    }

    [Fact]
    public void ArchiveLiveWriteThrowMapsToUnavailable()
    {
        var live = new FaultStore { Current = Ledger(Entry(1, 1, 2026, 11, 30)), ThrowOnWrite = new IOException("write") };
        var resolver = new FaultResolver();
        Assert.Equal(YzCallAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            YzCallAttemptArchiveCoordinator.Archive(live, resolver, new DateOnly(2026, 12, 1)));
        AssertLeasesReleased(live, resolver.Stores["2026-11"]);
    }

    [Fact]
    public void ArchiveShardInvalidReadMapsToUnavailableWithoutWrites()
    {
        var live = new FaultStore { Current = Ledger(Entry(1, 1, 2026, 11, 30)) };
        var resolver = new FaultResolver();
        resolver.Stores["2026-11"] = new FaultStore { ReturnInvalidRead = true };
        Assert.Equal(YzCallAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            YzCallAttemptArchiveCoordinator.Archive(live, resolver, new DateOnly(2026, 12, 1)));
        Assert.Equal(0, live.WriteCount);
    }

    [Fact]
    public void ReserveNextHoldsShardLeasesDuringLiveWriteAndReadBack()
    {
        var live = new WriteProbeStore();
        var resolver = new FaultResolver();
        var nov = new FaultStore { Current = Ledger(Entry(1, 1, 2026, 11, 15)) };
        var dec = new FaultStore { Current = Ledger(Entry(2, 2, 2026, 12, 20)) };
        resolver.Stores["2026-11"] = nov;
        resolver.Stores["2026-12"] = dec;
        live.ProbeOnWrite = () => new[] { nov, dec }.Select(s => s.TryAcquireExclusiveLease(out _) is null).ToArray();
        var entry = new YzCallAttemptLocalEntry(live, resolver);
        Assert.Equal(YzCallAttemptCoordinator.CoordinatorOutcome.Reserved, entry.ReserveNext(9, new DateOnly(2027, 1, 1), out var attemptId));
        Assert.Equal(3, attemptId);
        Assert.NotNull(live.ShardLeaseBusyDuringWrite);
        Assert.All(live.ShardLeaseBusyDuringWrite!, busy => Assert.True(busy));
        AssertLeasesReleased(live, nov, dec);
    }

    [Fact]
    public void ReserveNextDuplicateKeyInArchiveIsAlreadyRecordedWithZeroWrites()
    {
        var live = new FaultStore();
        var resolver = new FaultResolver();
        var nov = new FaultStore { Current = Ledger(Entry(1, 5801, 2026, 11, 30)) };
        resolver.Stores["2026-11"] = nov;
        var entry = new YzCallAttemptLocalEntry(live, resolver);
        Assert.Equal(YzCallAttemptCoordinator.CoordinatorOutcome.AlreadyRecorded,
            entry.ReserveNext(5801, new DateOnly(2026, 11, 30), out var attemptId));
        Assert.Equal(0, attemptId);
        Assert.Equal(0, live.WriteCount);
        AssertLeasesReleased(live, nov);
    }

    [Fact]
    public void ReserveNextHighWaterAcrossMonthsBeyondFiveHundred()
    {
        var live = new FaultStore();
        var resolver = new FaultResolver();
        var decBuilder = ImmutableArray.CreateBuilder<YzCallAttemptEntry>();
        for (var i = 1; i <= 300; i++) decBuilder.Add(Entry(i, 1000 + i, 2025, 12, 1 + (i % 28)));
        var janBuilder = ImmutableArray.CreateBuilder<YzCallAttemptEntry>();
        for (var i = 301; i <= 600; i++) janBuilder.Add(Entry(i, 1000 + i, 2026, 1, 1 + (i % 28)));
        resolver.Stores["2025-12"] = new FaultStore { Current = new YzCallAttemptLedger(decBuilder.ToImmutable()) };
        resolver.Stores["2026-01"] = new FaultStore { Current = new YzCallAttemptLedger(janBuilder.ToImmutable()) };
        var entry = new YzCallAttemptLocalEntry(live, resolver);
        Assert.Equal(YzCallAttemptCoordinator.CoordinatorOutcome.Reserved,
            entry.ReserveNext(9999, new DateOnly(2026, 2, 1), out var attemptId));
        Assert.Equal(601, attemptId);
    }

    [Fact]
    public void ReserveNextMaxValueHighWaterMapsToUnavailable()
    {
        var live = new FaultStore();
        var resolver = new FaultResolver();
        resolver.Stores["2026-11"] = new FaultStore { Current = Ledger(Entry(long.MaxValue, 1, 2026, 11, 1)) };
        var entry = new YzCallAttemptLocalEntry(live, resolver);
        Assert.Equal(YzCallAttemptCoordinator.CoordinatorOutcome.Unavailable,
            entry.ReserveNext(9, new DateOnly(2027, 1, 1), out var attemptId));
        Assert.Equal(0, attemptId);
        Assert.Equal(0, live.WriteCount);
    }

    [Fact]
    public void ReserveNextInvalidBatchIdMapsToUnavailableWithZeroId()
    {
        var entry = new YzCallAttemptLocalEntry(new FaultStore(), new FaultResolver());
        Assert.Equal(YzCallAttemptCoordinator.CoordinatorOutcome.Unavailable,
            entry.ReserveNext(0, new DateOnly(2027, 1, 1), out var attemptId));
        Assert.Equal(0, attemptId);
    }

    [Fact]
    public void ReserveNextShardWithReservedEntryMapsToUnavailable()
    {
        var live = new FaultStore();
        var resolver = new FaultResolver();
        resolver.Stores["2026-11"] = new FaultStore { Current = Ledger(Entry(1, 1, 2026, 11, 1, YzCallAttemptPhase.Reserved)) };
        var entry = new YzCallAttemptLocalEntry(live, resolver);
        Assert.Equal(YzCallAttemptCoordinator.CoordinatorOutcome.Unavailable,
            entry.ReserveNext(9, new DateOnly(2027, 1, 1), out var attemptId));
        Assert.Equal(0, attemptId);
        Assert.Equal(0, live.WriteCount);
    }

    [Fact]
    public void ReserveNextKnownMonthKeysThrowMapsToUnavailable()
    {
        var entry = new YzCallAttemptLocalEntry(new FaultStore(), new FaultResolver { ThrowOnKnown = new IOException("disk") });
        Assert.Equal(YzCallAttemptCoordinator.CoordinatorOutcome.Unavailable,
            entry.ReserveNext(9, new DateOnly(2027, 1, 1), out var attemptId));
        Assert.Equal(0, attemptId);
    }

    [Fact]
    public void ReserveNextLiveWriteThrowReturnsUnavailableWithZeroId()
    {
        var live = new FaultStore { ThrowOnWrite = new IOException("write") };
        var entry = new YzCallAttemptLocalEntry(live, new FaultResolver());
        Assert.Equal(YzCallAttemptCoordinator.CoordinatorOutcome.Unavailable,
            entry.ReserveNext(9, new DateOnly(2027, 1, 1), out var attemptId));
        Assert.Equal(0, attemptId);
        Assert.False(live.LeaseHeld);
    }
}
