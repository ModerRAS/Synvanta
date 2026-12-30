using System.Collections.Immutable;
using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Game.ResidentOrders;
using MyGardenWorld.Rules.ResidentOrders;
using Xunit;

namespace MyGardenWorld.Game.Tests;

public sealed class ResidentMilestoneAttemptArchiveFaultInjectionTests
{
    private static ResidentMilestoneAttemptEntry Entry(long id, string day, int target = 1, ResidentMilestoneAttemptPhase phase = ResidentMilestoneAttemptPhase.Confirmed, int rejection = ResidentMilestoneAttemptRules.NoRejection)
        => new(id, day, target, 1000, phase, rejection);

    private static ResidentMilestoneAttemptLedger Ledger(params ResidentMilestoneAttemptEntry[] entries) => new(entries.ToImmutableArray());

    private class FaultStore : IResidentMilestoneAttemptStore
    {
        public ResidentMilestoneAttemptLedger? Current;
        public bool LeaseHeld;
        public int WriteCount;
        public Exception? ThrowOnAcquire;
        public Exception? ThrowOnRead;
        public Exception? ThrowOnWrite;

        public ResidentMilestoneAttemptFileRead Read()
        {
            if (ThrowOnRead is not null) throw ThrowOnRead;
            return Current is null
                ? new ResidentMilestoneAttemptFileRead(ResidentMilestoneAttemptFileStatus.Missing, null, null)
                : new ResidentMilestoneAttemptFileRead(ResidentMilestoneAttemptFileStatus.Valid, Current, null);
        }

        public ILedgerLease? TryAcquireExclusiveLease(out string? errorMessage)
        {
            if (ThrowOnAcquire is not null) throw ThrowOnAcquire;
            if (LeaseHeld) { errorMessage = "busy"; return null; }
            LeaseHeld = true; errorMessage = null;
            return new FaultLease(() => LeaseHeld = false);
        }

        public virtual void Write(ResidentMilestoneAttemptLedger ledger)
        {
            if (ThrowOnWrite is not null) throw ThrowOnWrite;
            WriteCount++; Current = ledger;
        }
    }

    private sealed class FaultLease(Action onDispose) : ILedgerLease { public void Dispose() => onDispose(); }

    private sealed class WriteProbeStore : FaultStore
    {
        public Func<bool[]>? ProbeOnWrite;
        public bool[]? ShardLeaseBusyDuringWrite;
        public override void Write(ResidentMilestoneAttemptLedger ledger)
        {
            if (ProbeOnWrite is not null) ShardLeaseBusyDuringWrite = ProbeOnWrite();
            base.Write(ledger);
        }
    }

    private sealed class FaultResolver : IResidentMilestoneAttemptArchiveResolver
    {
        public Dictionary<string, IResidentMilestoneAttemptStore> Stores { get; } = new(StringComparer.Ordinal);
        public HashSet<string> NullMonths { get; } = new(StringComparer.Ordinal);
        public Exception? ThrowOnKnown;
        public Exception? ThrowOnForMonth;
        public IResidentMilestoneAttemptStore ForMonth(string monthKey)
        {
            if (ThrowOnForMonth is not null) throw ThrowOnForMonth;
            if (NullMonths.Contains(monthKey)) return null!;
            if (!Stores.TryGetValue(monthKey, out var store)) { store = new FaultStore(); Stores[monthKey] = store; }
            return store;
        }
        public IReadOnlyList<string> KnownMonthKeys()
        {
            if (ThrowOnKnown is not null) throw ThrowOnKnown;
            return Stores.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray();
        }
        public string PathForMonth(string monthKey) => "archive-" + monthKey + ".json";
    }

    private static void AssertLeasesReleased(params FaultStore[] stores) => Assert.All(stores, s => Assert.False(s.LeaseHeld));

    [Fact]
    public void ArchiveLiveLeaseThrowMapsToUnavailableWithoutWrites()
    {
        var live = new FaultStore { Current = Ledger(Entry(1, "2026-01-15")), ThrowOnAcquire = new IOException("disk") };
        var outcome = ResidentMilestoneAttemptArchiveCoordinator.Archive(live, new FaultResolver(), "2026-02-01");
        Assert.Equal(ResidentMilestoneAttemptArchiveCoordinator.ArchiveOutcome.Unavailable, outcome);
        Assert.Equal(0, live.WriteCount);
    }

    [Fact]
    public void ArchiveLiveReadThrowMapsToUnavailableWithoutWrites()
    {
        var live = new FaultStore { Current = Ledger(Entry(1, "2026-01-15")), ThrowOnRead = new InvalidOperationException("read") };
        var outcome = ResidentMilestoneAttemptArchiveCoordinator.Archive(live, new FaultResolver(), "2026-02-01");
        Assert.Equal(ResidentMilestoneAttemptArchiveCoordinator.ArchiveOutcome.Unavailable, outcome);
        Assert.Equal(0, live.WriteCount);
        Assert.False(live.LeaseHeld);
    }

    [Fact]
    public void ArchiveForMonthThrowMapsToUnavailableWithoutWrites()
    {
        var live = new FaultStore { Current = Ledger(Entry(1, "2026-01-15")) };
        var resolver = new FaultResolver { ThrowOnForMonth = new ArgumentException("bad month") };
        var outcome = ResidentMilestoneAttemptArchiveCoordinator.Archive(live, resolver, "2026-02-01");
        Assert.Equal(ResidentMilestoneAttemptArchiveCoordinator.ArchiveOutcome.Unavailable, outcome);
        Assert.Equal(0, live.WriteCount);
        Assert.False(live.LeaseHeld);
    }

    [Fact]
    public void ArchiveForMonthNullMapsToUnavailableWithoutWrites()
    {
        var live = new FaultStore { Current = Ledger(Entry(1, "2026-01-15")) };
        var resolver = new FaultResolver();
        resolver.NullMonths.Add("2026-01");
        var outcome = ResidentMilestoneAttemptArchiveCoordinator.Archive(live, resolver, "2026-02-01");
        Assert.Equal(ResidentMilestoneAttemptArchiveCoordinator.ArchiveOutcome.Unavailable, outcome);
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
        var outcome = ResidentMilestoneAttemptArchiveCoordinator.Archive(live, resolver, "2026-03-01");
        Assert.Equal(ResidentMilestoneAttemptArchiveCoordinator.ArchiveOutcome.Unavailable, outcome);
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
        var outcome = ResidentMilestoneAttemptArchiveCoordinator.Archive(live, resolver, "2026-02-01");
        Assert.Equal(ResidentMilestoneAttemptArchiveCoordinator.ArchiveOutcome.Unavailable, outcome);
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
        var outcome = ResidentMilestoneAttemptArchiveCoordinator.Archive(live, resolver, "2026-02-01");
        Assert.Equal(ResidentMilestoneAttemptArchiveCoordinator.ArchiveOutcome.Unavailable, outcome);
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
        var outcome = ResidentMilestoneAttemptArchiveCoordinator.Archive(live, resolver, "2026-02-01");
        Assert.Equal(ResidentMilestoneAttemptArchiveCoordinator.ArchiveOutcome.Unavailable, outcome);
        AssertLeasesReleased(live, jan);
    }

    [Fact]
    public void ReserveNextLiveLeaseThrowReturnsUnavailableWithZeroId()
    {
        var live = new FaultStore { ThrowOnAcquire = new IOException("disk") };
        var entry = new ResidentMilestoneAttemptLocalEntry(live, new FaultResolver());
        Assert.Equal(ResidentMilestoneAttemptCoordinator.CoordinatorOutcome.Unavailable, entry.ReserveNext("2026-02-01", 1, 2000, out var attemptId));
        Assert.Equal(0, attemptId);
    }

    [Fact]
    public void ReserveNextLiveReadThrowReturnsUnavailableWithZeroId()
    {
        var live = new FaultStore { Current = Ledger(), ThrowOnRead = new InvalidOperationException("read") };
        var entry = new ResidentMilestoneAttemptLocalEntry(live, new FaultResolver());
        Assert.Equal(ResidentMilestoneAttemptCoordinator.CoordinatorOutcome.Unavailable, entry.ReserveNext("2026-02-01", 1, 2000, out var attemptId));
        Assert.Equal(0, attemptId);
        Assert.False(live.LeaseHeld);
    }

    [Fact]
    public void ReserveNextKnownMonthKeysThrowReturnsUnavailableWithZeroId()
    {
        var live = new FaultStore { Current = Ledger() };
        var entry = new ResidentMilestoneAttemptLocalEntry(live, new FaultResolver { ThrowOnKnown = new IOException("scan") });
        Assert.Equal(ResidentMilestoneAttemptCoordinator.CoordinatorOutcome.Unavailable, entry.ReserveNext("2026-02-01", 1, 2000, out var attemptId));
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
        var entry = new ResidentMilestoneAttemptLocalEntry(live, resolver);
        Assert.Equal(ResidentMilestoneAttemptCoordinator.CoordinatorOutcome.Unavailable, entry.ReserveNext("2026-02-01", 1, 2000, out var attemptId));
        Assert.Equal(0, attemptId);
        Assert.False(live.LeaseHeld);
    }

    [Fact]
    public void ReserveNextShardLeaseThrowReturnsUnavailableAndReleasesLiveLease()
    {
        var live = new FaultStore { Current = Ledger() };
        var resolver = new FaultResolver();
        resolver.Stores["2026-01"] = new FaultStore { ThrowOnAcquire = new UnauthorizedAccessException("busy") };
        var entry = new ResidentMilestoneAttemptLocalEntry(live, resolver);
        Assert.Equal(ResidentMilestoneAttemptCoordinator.CoordinatorOutcome.Unavailable, entry.ReserveNext("2026-02-01", 1, 2000, out var attemptId));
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
        var entry = new ResidentMilestoneAttemptLocalEntry(live, resolver);
        Assert.Equal(ResidentMilestoneAttemptCoordinator.CoordinatorOutcome.Unavailable, entry.ReserveNext("2026-02-01", 1, 2000, out var attemptId));
        Assert.Equal(0, attemptId);
        AssertLeasesReleased(live, jan);
    }

    [Fact]
    public void ReserveNextLiveWriteThrowReturnsUnavailableWithZeroId()
    {
        var live = new FaultStore { Current = Ledger(), ThrowOnWrite = new IOException("write") };
        var entry = new ResidentMilestoneAttemptLocalEntry(live, new FaultResolver());
        Assert.Equal(ResidentMilestoneAttemptCoordinator.CoordinatorOutcome.Unavailable, entry.ReserveNext("2026-02-01", 1, 2000, out var attemptId));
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
        var entry = new ResidentMilestoneAttemptLocalEntry(live, resolver);
        Assert.Equal(ResidentMilestoneAttemptCoordinator.CoordinatorOutcome.Reserved, entry.ReserveNext("2026-02-01", 1, 2000, out var attemptId));
        Assert.Equal(3, attemptId);
        Assert.NotNull(live.ShardLeaseBusyDuringWrite);
        Assert.All(live.ShardLeaseBusyDuringWrite!, busy => Assert.True(busy));
        AssertLeasesReleased(live, jan, dec);
    }

    [Fact]
    public void ReserveNextDuplicateConfirmedReleasesAllShardLeases()
    {
        var live = new FaultStore { Current = Ledger() };
        var resolver = new FaultResolver();
        var jan = new FaultStore { Current = Ledger(Entry(1, "2026-02-01", 1, ResidentMilestoneAttemptPhase.Confirmed)) };
        resolver.Stores["2026-01"] = jan;
        var entry = new ResidentMilestoneAttemptLocalEntry(live, resolver);
        Assert.Equal(ResidentMilestoneAttemptCoordinator.CoordinatorOutcome.TierAlreadyAttempted, entry.ReserveNext("2026-02-01", 1, 2000, out var attemptId));
        Assert.Equal(0, attemptId);
        Assert.Equal(0, live.WriteCount);
        AssertLeasesReleased(live, jan);
    }
}