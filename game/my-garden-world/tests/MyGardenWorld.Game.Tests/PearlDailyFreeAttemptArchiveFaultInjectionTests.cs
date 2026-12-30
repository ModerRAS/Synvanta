using System.Collections.Immutable;
using MyGardenWorld.Game.Pearl;
using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.Pearl;
using Xunit;

namespace MyGardenWorld.Game.Tests;

/// <summary>Fault-injection coverage for the Pearl archive boundaries: any expected storage
/// resolver or lease exception must map to Unavailable, never escape, never write past
/// the failure point, and every lease already taken must be released.</summary>
public sealed class PearlDailyFreeAttemptArchiveFaultInjectionTests
{
    private static PearlDailyFreeAttemptEntry Entry(long id, string day, PearlDailyFreeAttemptPhase phase = PearlDailyFreeAttemptPhase.Confirmed, int rejection = -1)
        => new(id, day, 1000, phase, rejection);

    private static PearlDailyFreeAttemptLedger Ledger(params PearlDailyFreeAttemptEntry[] entries) => new(entries.ToImmutableArray());

    private class FaultStore : IPearlDailyFreeAttemptStore
    {
        public PearlDailyFreeAttemptLedger? Current;
        public Exception? ThrowOnAcquire;
        public Exception? ThrowOnRead;
        public Exception? ThrowOnWrite;
        public int WriteCount;
        public bool LeaseHeld { get; private set; }

        public PearlDailyFreeAttemptFileRead Read()
        {
            if (ThrowOnRead is not null) throw ThrowOnRead;
            return Current is null
                ? new(PearlDailyFreeAttemptFileStatus.Missing, null, null)
                : new(PearlDailyFreeAttemptFileStatus.Valid, Current, null);
        }

        public virtual bool Write(PearlDailyFreeAttemptLedger ledger)
        {
            WriteCount++;
            if (ThrowOnWrite is not null) throw ThrowOnWrite;
            Current = ledger;
            return true;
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
        public override bool Write(PearlDailyFreeAttemptLedger ledger)
        {
            if (ProbeOnWrite is not null) ShardLeaseBusyDuringWrite = ProbeOnWrite();
            return base.Write(ledger);
        }
    }

    private sealed class FaultResolver : IPearlDailyFreeAttemptArchiveResolver
    {
        public readonly Dictionary<string, FaultStore> Stores = new(StringComparer.Ordinal);
        public Exception? ThrowOnKnown;
        public Exception? ThrowOnForMonth;
        public readonly HashSet<string> NullMonths = new(StringComparer.Ordinal);

        public IPearlDailyFreeAttemptStore ForMonth(string monthKey)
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
        var live = new FaultStore { Current = Ledger(Entry(1, "2026-01-15")), ThrowOnAcquire = new IOException("disk") };
        var outcome = PearlDailyFreeAttemptArchiveCoordinator.Archive(live, new FaultResolver(), "2026-02-01");
        Assert.Equal(PearlDailyFreeAttemptArchiveCoordinator.ArchiveOutcome.Unavailable, outcome);
        Assert.Equal(0, live.WriteCount);
    }

    [Fact]
    public void ArchiveLiveReadThrowMapsToUnavailableWithoutWrites()
    {
        var live = new FaultStore { Current = Ledger(Entry(1, "2026-01-15")), ThrowOnRead = new UnauthorizedAccessException("denied") };
        var outcome = PearlDailyFreeAttemptArchiveCoordinator.Archive(live, new FaultResolver(), "2026-02-01");
        Assert.Equal(PearlDailyFreeAttemptArchiveCoordinator.ArchiveOutcome.Unavailable, outcome);
        Assert.Equal(0, live.WriteCount);
    }

    [Fact]
    public void ArchiveForMonthThrowMapsToUnavailableWithoutWrites()
    {
        var live = new FaultStore { Current = Ledger(Entry(1, "2026-01-15")) };
        var resolver = new FaultResolver { ThrowOnForMonth = new ArgumentException("bad month") };
        var outcome = PearlDailyFreeAttemptArchiveCoordinator.Archive(live, resolver, "2026-02-01");
        Assert.Equal(PearlDailyFreeAttemptArchiveCoordinator.ArchiveOutcome.Unavailable, outcome);
        Assert.Equal(0, live.WriteCount);
        Assert.False(live.LeaseHeld);
    }

    [Fact]
    public void ArchiveForMonthNullMapsToUnavailableWithoutWrites()
    {
        var live = new FaultStore { Current = Ledger(Entry(1, "2026-01-15")) };
        var resolver = new FaultResolver();
        resolver.NullMonths.Add("2026-01");
        var outcome = PearlDailyFreeAttemptArchiveCoordinator.Archive(live, resolver, "2026-02-01");
        Assert.Equal(PearlDailyFreeAttemptArchiveCoordinator.ArchiveOutcome.Unavailable, outcome);
        Assert.Equal(0, live.WriteCount);
        Assert.False(live.LeaseHeld);
    }

    [Fact]
    public void ArchiveSecondShardLeaseThrowReleasesEarlierLeasesAndWritesNothing()
    {
        var live = new FaultStore { Current = Ledger(Entry(1, "2026-01-15"), Entry(2, "2026-02-10")) };
        var resolver = new FaultResolver();
        var jan = new FaultStore();
        var feb = new FaultStore { ThrowOnAcquire = new InvalidOperationException("busy") };
        resolver.Stores["2026-01"] = jan;
        resolver.Stores["2026-02"] = feb;
        var outcome = PearlDailyFreeAttemptArchiveCoordinator.Archive(live, resolver, "2026-03-01");
        Assert.Equal(PearlDailyFreeAttemptArchiveCoordinator.ArchiveOutcome.Unavailable, outcome);
        Assert.Equal(0, live.WriteCount);
        Assert.Equal(0, jan.WriteCount);
        AssertLeasesReleased(live, jan, feb);
    }

    [Fact]
    public void ArchiveShardReadThrowMapsToUnavailableAndReleasesLeases()
    {
        var live = new FaultStore { Current = Ledger(Entry(1, "2026-01-15")) };
        var resolver = new FaultResolver();
        var jan = new FaultStore { ThrowOnRead = new IOException("corrupt") };
        resolver.Stores["2026-01"] = jan;
        var outcome = PearlDailyFreeAttemptArchiveCoordinator.Archive(live, resolver, "2026-02-01");
        Assert.Equal(PearlDailyFreeAttemptArchiveCoordinator.ArchiveOutcome.Unavailable, outcome);
        Assert.Equal(0, live.WriteCount);
        AssertLeasesReleased(live, jan);
    }

    [Fact]
    public void ArchiveShardWriteThrowMapsToUnavailableAndLiveUntouched()
    {
        var live = new FaultStore { Current = Ledger(Entry(1, "2026-01-15")) };
        var resolver = new FaultResolver();
        var jan = new FaultStore { ThrowOnWrite = new IOException("write") };
        resolver.Stores["2026-01"] = jan;
        var outcome = PearlDailyFreeAttemptArchiveCoordinator.Archive(live, resolver, "2026-02-01");
        Assert.Equal(PearlDailyFreeAttemptArchiveCoordinator.ArchiveOutcome.Unavailable, outcome);
        Assert.Equal(0, live.WriteCount);
        AssertLeasesReleased(live, jan);
    }

    [Fact]
    public void ArchiveLiveWriteThrowMapsToUnavailableAndReleasesLeases()
    {
        var live = new FaultStore { Current = Ledger(Entry(1, "2026-01-15")), ThrowOnWrite = new UnauthorizedAccessException("denied") };
        var resolver = new FaultResolver();
        var jan = new FaultStore();
        resolver.Stores["2026-01"] = jan;
        var outcome = PearlDailyFreeAttemptArchiveCoordinator.Archive(live, resolver, "2026-02-01");
        Assert.Equal(PearlDailyFreeAttemptArchiveCoordinator.ArchiveOutcome.Unavailable, outcome);
        AssertLeasesReleased(live, jan);
    }

    [Fact]
    public void ReserveNextLiveLeaseThrowReturnsUnavailableWithZeroId()
    {
        var live = new FaultStore { ThrowOnAcquire = new IOException("disk") };
        var entry = new PearlDailyFreeAttemptLocalEntry(live, new FaultResolver());
        Assert.Equal(PearlDailyFreeAttemptCoordinator.CoordinatorOutcome.Unavailable, entry.ReserveNext("2026-02-01", 2000, out var attemptId));
        Assert.Equal(0, attemptId);
    }

    [Fact]
    public void ReserveNextLiveReadThrowReturnsUnavailableWithZeroId()
    {
        var live = new FaultStore { Current = Ledger(), ThrowOnRead = new InvalidOperationException("read") };
        var entry = new PearlDailyFreeAttemptLocalEntry(live, new FaultResolver());
        Assert.Equal(PearlDailyFreeAttemptCoordinator.CoordinatorOutcome.Unavailable, entry.ReserveNext("2026-02-01", 2000, out var attemptId));
        Assert.Equal(0, attemptId);
        Assert.False(live.LeaseHeld);
    }

    [Fact]
    public void ReserveNextKnownMonthKeysThrowReturnsUnavailableWithZeroId()
    {
        var live = new FaultStore { Current = Ledger() };
        var entry = new PearlDailyFreeAttemptLocalEntry(live, new FaultResolver { ThrowOnKnown = new IOException("scan") });
        Assert.Equal(PearlDailyFreeAttemptCoordinator.CoordinatorOutcome.Unavailable, entry.ReserveNext("2026-02-01", 2000, out var attemptId));
        Assert.Equal(0, attemptId);
        Assert.False(live.LeaseHeld);
    }

    [Fact]
    public void ReserveNextForMonthNullReturnsUnavailableAndReleasesLiveLease()
    {
        var live = new FaultStore { Current = Ledger() };
        var resolver = new FaultResolver();
        resolver.Stores["2026-01"] = new FaultStore();
        resolver.NullMonths.Add("2026-01");
        var entry = new PearlDailyFreeAttemptLocalEntry(live, resolver);
        Assert.Equal(PearlDailyFreeAttemptCoordinator.CoordinatorOutcome.Unavailable, entry.ReserveNext("2026-02-01", 2000, out var attemptId));
        Assert.Equal(0, attemptId);
        Assert.False(live.LeaseHeld);
    }

    [Fact]
    public void ReserveNextShardLeaseThrowReturnsUnavailableAndReleasesLiveLease()
    {
        var live = new FaultStore { Current = Ledger() };
        var resolver = new FaultResolver();
        resolver.Stores["2026-01"] = new FaultStore { ThrowOnAcquire = new UnauthorizedAccessException("busy") };
        var entry = new PearlDailyFreeAttemptLocalEntry(live, resolver);
        Assert.Equal(PearlDailyFreeAttemptCoordinator.CoordinatorOutcome.Unavailable, entry.ReserveNext("2026-02-01", 2000, out var attemptId));
        Assert.Equal(0, attemptId);
        Assert.False(live.LeaseHeld);
    }

    [Fact]
    public void ReserveNextShardReadThrowReturnsUnavailableAndReleasesLeases()
    {
        var live = new FaultStore { Current = Ledger() };
        var resolver = new FaultResolver();
        var jan = new FaultStore { ThrowOnRead = new IOException("corrupt") };
        resolver.Stores["2026-01"] = jan;
        var entry = new PearlDailyFreeAttemptLocalEntry(live, resolver);
        Assert.Equal(PearlDailyFreeAttemptCoordinator.CoordinatorOutcome.Unavailable, entry.ReserveNext("2026-02-01", 2000, out var attemptId));
        Assert.Equal(0, attemptId);
        AssertLeasesReleased(live, jan);
    }

    [Fact]
    public void ReserveNextLiveWriteThrowReturnsUnavailableWithZeroId()
    {
        var live = new FaultStore { Current = Ledger(), ThrowOnWrite = new IOException("write") };
        var entry = new PearlDailyFreeAttemptLocalEntry(live, new FaultResolver());
        Assert.Equal(PearlDailyFreeAttemptCoordinator.CoordinatorOutcome.Unavailable, entry.ReserveNext("2026-02-01", 2000, out var attemptId));
        Assert.Equal(0, attemptId);
        Assert.False(live.LeaseHeld);
    }

    [Fact]
    public void ReserveNextHoldsShardLeasesDuringLiveWriteAndReadBack()
    {
        var live = new WriteProbeStore { Current = Ledger() };
        var resolver = new FaultResolver();
        var jan = new FaultStore { Current = Ledger(Entry(1, "2026-01-15")) };
        var dec = new FaultStore { Current = Ledger(Entry(2, "2025-12-20")) };
        resolver.Stores["2026-01"] = jan;
        resolver.Stores["2025-12"] = dec;
        live.ProbeOnWrite = () => new[] { jan, dec }.Select(s => s.TryAcquireExclusiveLease(out _) is null).ToArray();
        var entry = new PearlDailyFreeAttemptLocalEntry(live, resolver);
        Assert.Equal(PearlDailyFreeAttemptCoordinator.CoordinatorOutcome.Reserved, entry.ReserveNext("2026-02-01", 2000, out var attemptId));
        Assert.Equal(3, attemptId);
        Assert.NotNull(live.ShardLeaseBusyDuringWrite);
        Assert.All(live.ShardLeaseBusyDuringWrite!, busy => Assert.True(busy));
        AssertLeasesReleased(live, jan, dec);
    }

    [Fact]
    public void ReserveNextDuplicateDayReleasesAllShardLeases()
    {
        var live = new FaultStore { Current = Ledger() };
        var resolver = new FaultResolver();
        var jan = new FaultStore { Current = Ledger(Entry(1, "2026-02-01")) };
        resolver.Stores["2026-01"] = jan;
        var entry = new PearlDailyFreeAttemptLocalEntry(live, resolver);
        Assert.Equal(PearlDailyFreeAttemptCoordinator.CoordinatorOutcome.DayAlreadyAttempted, entry.ReserveNext("2026-02-01", 2000, out var attemptId));
        Assert.Equal(0, attemptId);
        Assert.Equal(0, live.WriteCount);
        AssertLeasesReleased(live, jan);
    }
}
