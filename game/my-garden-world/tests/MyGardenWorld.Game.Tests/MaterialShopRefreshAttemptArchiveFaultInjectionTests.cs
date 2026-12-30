using System.Collections.Immutable;
using MyGardenWorld.Game.MaterialShop;
using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Rules.MaterialShop;
using Xunit;

namespace MyGardenWorld.Game.Tests;

/// <summary>Fault-injection coverage for the Refresh archive boundaries: any expected storage
/// resolver or lease exception must map to Unavailable/false, never escape, never write past
/// the failure point, and every lease already taken must be released.</summary>
public sealed class MaterialShopRefreshAttemptArchiveFaultInjectionTests
{
    private static MaterialShopRefreshAttemptEntry E(string dayKey, int refreshNo, MaterialShopRefreshAttemptPhase phase, MaterialShopRefreshRejection? rejection = null, int cost = 0, long mrAfter = 1)
        => MaterialShopRefreshAttemptTestLedger.Entry(dayKey, refreshNo, phase, rejection, cost, mrAfter);

    private static MaterialShopRefreshAttemptLedger Ledger(params MaterialShopRefreshAttemptEntry[] entries) => new(entries.ToImmutableArray());

    private sealed class FaultStore : IMaterialShopRefreshAttemptStore
    {
        public MaterialShopRefreshAttemptLedger? Current;
        public Exception? ThrowOnAcquire;
        public Exception? ThrowOnRead;
        public Exception? ThrowOnWrite;
        public int WriteCount;
        public bool LeaseHeld { get; private set; }

        public MaterialShopRefreshAttemptFileStoreReadStatus TryRead(out MaterialShopRefreshAttemptLedger ledger)
        {
            if (ThrowOnRead is not null) throw ThrowOnRead;
            if (Current is null) { ledger = MaterialShopRefreshAttemptLedger.Empty; return MaterialShopRefreshAttemptFileStoreReadStatus.Missing; }
            ledger = Current;
            return MaterialShopRefreshAttemptFileStoreReadStatus.Ok;
        }

        public bool TryWrite(MaterialShopRefreshAttemptLedger ledger)
        {
            WriteCount++;
            if (ThrowOnWrite is not null) throw ThrowOnWrite;
            Current = ledger;
            return true;
        }

        public bool TryAcquireExclusiveLease(out ILedgerLease lease)
        {
            if (ThrowOnAcquire is not null) throw ThrowOnAcquire;
            if (LeaseHeld) { lease = null!; return false; }
            LeaseHeld = true;
            lease = new Release(() => LeaseHeld = false);
            return true;
        }

        private sealed class Release(Action release) : ILedgerLease
        {
            private Action? _release = release;
            public void Dispose() => Interlocked.Exchange(ref _release, null)?.Invoke();
        }
    }

    private sealed class FaultResolver : IMaterialShopRefreshAttemptArchiveResolver
    {
        public readonly Dictionary<string, FaultStore> Stores = new(StringComparer.Ordinal);
        public Exception? ThrowOnKnown;
        public Exception? ThrowOnForMonth;
        public readonly HashSet<string> NullMonths = new(StringComparer.Ordinal);

        public IMaterialShopRefreshAttemptStore ForMonth(string monthKey)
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
            Assert.True(store.TryAcquireExclusiveLease(out var lease));
            lease.Dispose();
        }
    }

    [Fact]
    public void ArchiveLiveLeaseThrowMapsToUnavailableWithoutWrites()
    {
        var live = new FaultStore { Current = Ledger(E("2026-01-15", 1, MaterialShopRefreshAttemptPhase.Confirmed)), ThrowOnAcquire = new IOException("disk") };
        var outcome = MaterialShopRefreshAttemptArchiveCoordinator.Archive(live, _ => new FaultStore(), "2026-02-01");
        Assert.Equal(MaterialShopRefreshAttemptArchiveCoordinator.ArchiveOutcome.Unavailable, outcome);
        Assert.Equal(0, live.WriteCount);
    }

    [Fact]
    public void ArchiveLiveReadThrowMapsToUnavailableWithoutWrites()
    {
        var live = new FaultStore { Current = Ledger(E("2026-01-15", 1, MaterialShopRefreshAttemptPhase.Confirmed)), ThrowOnRead = new UnauthorizedAccessException("denied") };
        var outcome = MaterialShopRefreshAttemptArchiveCoordinator.Archive(live, _ => new FaultStore(), "2026-02-01");
        Assert.Equal(MaterialShopRefreshAttemptArchiveCoordinator.ArchiveOutcome.Unavailable, outcome);
        Assert.Equal(0, live.WriteCount);
    }

    [Fact]
    public void ArchiveSecondShardLeaseThrowReleasesEarlierLeasesAndWritesNothing()
    {
        var live = new FaultStore { Current = Ledger(E("2026-01-15", 1, MaterialShopRefreshAttemptPhase.Confirmed), E("2026-02-10", 1, MaterialShopRefreshAttemptPhase.Confirmed)) };
        var jan = new FaultStore();
        var feb = new FaultStore { ThrowOnAcquire = new InvalidOperationException("busy") };
        var outcome = MaterialShopRefreshAttemptArchiveCoordinator.Archive(live, month => month switch { "2026-01" => jan, "2026-02" => feb, _ => throw new ArgumentException(month) }, "2026-03-01");
        Assert.Equal(MaterialShopRefreshAttemptArchiveCoordinator.ArchiveOutcome.Unavailable, outcome);
        Assert.Equal(0, live.WriteCount);
        Assert.Equal(0, jan.WriteCount);
        AssertLeasesReleased(live, jan, feb);
    }

    [Fact]
    public void ArchiveShardReadThrowMapsToUnavailableAndReleasesLeases()
    {
        var live = new FaultStore { Current = Ledger(E("2026-01-15", 1, MaterialShopRefreshAttemptPhase.Confirmed)) };
        var jan = new FaultStore { ThrowOnRead = new IOException("corrupt") };
        var outcome = MaterialShopRefreshAttemptArchiveCoordinator.Archive(live, _ => jan, "2026-02-01");
        Assert.Equal(MaterialShopRefreshAttemptArchiveCoordinator.ArchiveOutcome.Unavailable, outcome);
        Assert.Equal(0, live.WriteCount);
        AssertLeasesReleased(live, jan);
    }

    [Fact]
    public void ArchiveShardWriteThrowMapsToUnavailableAndLiveUntouched()
    {
        var live = new FaultStore { Current = Ledger(E("2026-01-15", 1, MaterialShopRefreshAttemptPhase.Confirmed)) };
        var jan = new FaultStore { ThrowOnWrite = new IOException("write") };
        var outcome = MaterialShopRefreshAttemptArchiveCoordinator.Archive(live, _ => jan, "2026-02-01");
        Assert.Equal(MaterialShopRefreshAttemptArchiveCoordinator.ArchiveOutcome.Unavailable, outcome);
        Assert.Equal(0, live.WriteCount);
        AssertLeasesReleased(live, jan);
    }

    [Fact]
    public void ArchiveLiveWriteThrowMapsToUnavailableAndReleasesLeases()
    {
        var live = new FaultStore { Current = Ledger(E("2026-01-15", 1, MaterialShopRefreshAttemptPhase.Confirmed)), ThrowOnWrite = new UnauthorizedAccessException("denied") };
        var jan = new FaultStore();
        var outcome = MaterialShopRefreshAttemptArchiveCoordinator.Archive(live, _ => jan, "2026-02-01");
        Assert.Equal(MaterialShopRefreshAttemptArchiveCoordinator.ArchiveOutcome.Unavailable, outcome);
        AssertLeasesReleased(live, jan);
    }

    [Fact]
    public void ArchiveResolverThrowMapsToUnavailableWithoutWrites()
    {
        var live = new FaultStore { Current = Ledger(E("2026-01-15", 1, MaterialShopRefreshAttemptPhase.Confirmed)) };
        var resolver = new MaterialShopRefreshAttemptLocalEntry(live, new FaultResolver { ThrowOnForMonth = new ArgumentException("bad month") });
        Assert.Equal(MaterialShopRefreshAttemptArchiveCoordinator.ArchiveOutcome.Unavailable, resolver.Archive("2026-02-01"));
        Assert.Equal(0, live.WriteCount);
        Assert.False(live.LeaseHeld);
    }

    [Fact]
    public void TryReserveCheckedLiveLeaseThrowReturnsFalseWithoutWrite()
    {
        var live = new FaultStore { ThrowOnAcquire = new IOException("disk") };
        var entry = new MaterialShopRefreshAttemptLocalEntry(live, new FaultResolver());
        Assert.False(entry.TryReserveChecked("2026-02-01", 1, 0, 1, out _));
        Assert.Equal(0, live.WriteCount);
    }

    [Fact]
    public void TryReserveCheckedLiveReadThrowReturnsFalseWithoutWrite()
    {
        var live = new FaultStore { Current = Ledger(), ThrowOnRead = new InvalidOperationException("read") };
        var entry = new MaterialShopRefreshAttemptLocalEntry(live, new FaultResolver());
        Assert.False(entry.TryReserveChecked("2026-02-01", 1, 0, 1, out _));
        Assert.Equal(0, live.WriteCount);
        Assert.False(live.LeaseHeld);
    }

    [Fact]
    public void TryReserveCheckedKnownMonthKeysThrowReturnsFalse()
    {
        var live = new FaultStore { Current = Ledger() };
        var entry = new MaterialShopRefreshAttemptLocalEntry(live, new FaultResolver { ThrowOnKnown = new IOException("scan") });
        Assert.False(entry.TryReserveChecked("2026-02-01", 1, 0, 1, out _));
        Assert.Equal(0, live.WriteCount);
        Assert.False(live.LeaseHeld);
    }

    [Fact]
    public void TryReserveCheckedForMonthNullReturnsFalseAndReleasesLiveLease()
    {
        var live = new FaultStore { Current = Ledger() };
        var resolver = new FaultResolver();
        resolver.Stores["2026-01"] = new FaultStore();
        resolver.NullMonths.Add("2026-01");
        var entry = new MaterialShopRefreshAttemptLocalEntry(live, resolver);
        Assert.False(entry.TryReserveChecked("2026-02-01", 1, 0, 1, out _));
        Assert.Equal(0, live.WriteCount);
        Assert.False(live.LeaseHeld);
    }

    [Fact]
    public void TryReserveCheckedShardLeaseThrowReturnsFalseAndReleasesLiveLease()
    {
        var live = new FaultStore { Current = Ledger() };
        var resolver = new FaultResolver();
        resolver.Stores["2026-01"] = new FaultStore { ThrowOnAcquire = new UnauthorizedAccessException("busy") };
        var entry = new MaterialShopRefreshAttemptLocalEntry(live, resolver);
        Assert.False(entry.TryReserveChecked("2026-02-01", 1, 0, 1, out _));
        Assert.Equal(0, live.WriteCount);
        Assert.False(live.LeaseHeld);
    }

    [Fact]
    public void TryReserveCheckedShardReadThrowReturnsFalseAndReleasesLeases()
    {
        var live = new FaultStore { Current = Ledger() };
        var resolver = new FaultResolver();
        var jan = new FaultStore { ThrowOnRead = new IOException("corrupt") };
        resolver.Stores["2026-01"] = jan;
        var entry = new MaterialShopRefreshAttemptLocalEntry(live, resolver);
        Assert.False(entry.TryReserveChecked("2026-02-01", 1, 0, 1, out _));
        Assert.Equal(0, live.WriteCount);
        AssertLeasesReleased(live, jan);
    }

    [Fact]
    public void TryReserveCheckedLiveWriteThrowReturnsFalseAndReleasesLeases()
    {
        var live = new FaultStore { Current = Ledger(), ThrowOnWrite = new IOException("write") };
        var entry = new MaterialShopRefreshAttemptLocalEntry(live, new FaultResolver());
        Assert.False(entry.TryReserveChecked("2026-02-01", 1, 0, 1, out _));
        Assert.False(live.LeaseHeld);
    }
}
