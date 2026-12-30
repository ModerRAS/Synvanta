using System.Collections.Immutable;
using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Game.WeeklyRewards;
using MyGardenWorld.Rules.WeeklyRewards;

namespace MyGardenWorld.Game.Tests;

public sealed class WeeklyRewardClaimAttemptArchiveCoordinatorTests
{
    private sealed class MemoryStore : IWeeklyRewardClaimAttemptStore
    {
        public WeeklyRewardClaimAttemptLedger Current = WeeklyRewardClaimAttemptLedger.Empty;
        public int WriteCount;
        public bool LeaseHeld;

        public WeeklyRewardClaimAttemptFileRead Read() => new(WeeklyRewardClaimAttemptFileStatus.Valid, Current, null);

        public void Write(WeeklyRewardClaimAttemptLedger ledger)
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

    private sealed class MemoryResolver : IWeeklyRewardClaimAttemptArchiveResolver
    {
        public readonly Dictionary<string, MemoryStore> Stores = new(StringComparer.Ordinal);

        public IWeeklyRewardClaimAttemptStore ForPeriod(string periodKey)
            => Stores.TryGetValue(periodKey, out var store) ? store : Stores[periodKey] = new MemoryStore();

        public IReadOnlyList<string> KnownPeriodKeys() => Stores.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray();

        public string PathForPeriod(string periodKey) => "memory-" + periodKey;
    }

    private static readonly string[] Week1 = ["week-1"];
    private static readonly string[] Week9 = ["week-9"];
    private static readonly string[] EmptyKey = [""];
    private static readonly string[] WeeksAB = ["a", "B"];

    private static WeeklyRewardClaimAttemptEntry Entry(long id, string weekKey = "week-1", string claimKey = "claim", WeeklyRewardClaimAttemptPhase phase = WeeklyRewardClaimAttemptPhase.Confirmed, int rejection = WeeklyRewardClaimAttemptRules.NoRejection)
        => new(id, weekKey, WeeklyRewardClaimFamily.WeeklyActivity, claimKey, 1000, phase, rejection);

    private static WeeklyRewardClaimAttemptLedger Ledger(params WeeklyRewardClaimAttemptEntry[] entries) => new(entries.ToImmutableArray());

    [Fact]
    public void Archive_MovesOnlyClosedWeekTerminalEntries()
    {
        var live = new MemoryStore { Current = Ledger(
            Entry(1),
            Entry(2, claimKey: "pending", phase: WeeklyRewardClaimAttemptPhase.Pending),
            Entry(3, weekKey: "week-2", claimKey: "open"),
            Entry(4, claimKey: "rejected", phase: WeeklyRewardClaimAttemptPhase.Rejected, rejection: (int)WeeklyRewardClaimRejectionCategory.NotReached)) };
        var resolver = new MemoryResolver();
        Assert.Equal(WeeklyRewardClaimAttemptArchiveCoordinator.ArchiveOutcome.Archived,
            WeeklyRewardClaimAttemptArchiveCoordinator.Archive(live, resolver, Week1));
        Assert.Equal(new long[] { 2, 3 }, live.Current.Entries.Select(e => e.AttemptId).ToArray());
        Assert.Equal(new long[] { 1, 4 }, resolver.Stores["week-1"].Current.Entries.Select(e => e.AttemptId).ToArray());
        Assert.False(live.LeaseHeld);
    }

    [Fact]
    public void Archive_EmptyClosedSetReportsNoArchivableEntriesWithoutWrites()
    {
        var live = new MemoryStore { Current = Ledger(Entry(1)) };
        var resolver = new MemoryResolver();
        Assert.Equal(WeeklyRewardClaimAttemptArchiveCoordinator.ArchiveOutcome.NoArchivableEntries,
            WeeklyRewardClaimAttemptArchiveCoordinator.Archive(live, resolver, Array.Empty<string>()));
        Assert.Equal(0, live.WriteCount);
        Assert.Empty(resolver.Stores);
    }

    [Fact]
    public void Archive_NullClosedSetIsUnavailableWithoutWrites()
    {
        var live = new MemoryStore { Current = Ledger(Entry(1)) };
        Assert.Equal(WeeklyRewardClaimAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            WeeklyRewardClaimAttemptArchiveCoordinator.Archive(live, new MemoryResolver(), null!));
        Assert.Equal(0, live.WriteCount);
    }

    [Fact]
    public void Archive_InvalidClosedKeyIsUnavailableWithoutWrites()
    {
        var live = new MemoryStore { Current = Ledger(Entry(1)) };
        Assert.Equal(WeeklyRewardClaimAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            WeeklyRewardClaimAttemptArchiveCoordinator.Archive(live, new MemoryResolver(), EmptyKey));
        Assert.Equal(0, live.WriteCount);
    }

    [Fact]
    public void Archive_NoMatchingEntriesReportsNoArchivableEntries()
    {
        var live = new MemoryStore { Current = Ledger(Entry(1)) };
        Assert.Equal(WeeklyRewardClaimAttemptArchiveCoordinator.ArchiveOutcome.NoArchivableEntries,
            WeeklyRewardClaimAttemptArchiveCoordinator.Archive(live, new MemoryResolver(), Week9));
        Assert.Equal(0, live.WriteCount);
    }

    [Fact]
    public void Archive_MergesIntoExistingShardAndKeepsLiveOnRetry()
    {
        var live = new MemoryStore { Current = Ledger(Entry(1)) };
        var resolver = new MemoryResolver();
        resolver.Stores["week-1"] = new MemoryStore { Current = Ledger(Entry(2, claimKey: "older")) };
        Assert.Equal(WeeklyRewardClaimAttemptArchiveCoordinator.ArchiveOutcome.Archived,
            WeeklyRewardClaimAttemptArchiveCoordinator.Archive(live, resolver, Week1));
        Assert.Equal(new long[] { 1, 2 }, resolver.Stores["week-1"].Current.Entries.Select(e => e.AttemptId).ToArray());
        Assert.Empty(live.Current.Entries);
    }

    [Fact]
    public void Archive_FullShardIsUnavailableAndLiveUnchanged()
    {
        var live = new MemoryStore { Current = Ledger(Entry(501)) };
        var resolver = new MemoryResolver();
        resolver.Stores["week-1"] = new MemoryStore
        {
            Current = Ledger(Enumerable.Range(1, 500).Select(i => Entry(i, claimKey: "c" + i)).ToArray())
        };
        Assert.Equal(WeeklyRewardClaimAttemptArchiveCoordinator.ArchiveOutcome.Unavailable,
            WeeklyRewardClaimAttemptArchiveCoordinator.Archive(live, resolver, Week1));
        Assert.Single(live.Current.Entries);
        Assert.Equal(0, live.WriteCount);
    }

    [Fact]
    public void Archive_MultipleWeeksArchivedInOrdinalOrder()
    {
        var live = new MemoryStore { Current = Ledger(Entry(1, weekKey: "B"), Entry(2, weekKey: "a")) };
        var resolver = new MemoryResolver();
        Assert.Equal(WeeklyRewardClaimAttemptArchiveCoordinator.ArchiveOutcome.Archived,
            WeeklyRewardClaimAttemptArchiveCoordinator.Archive(live, resolver, WeeksAB));
        Assert.Empty(live.Current.Entries);
        Assert.Single(resolver.Stores["B"].Current.Entries);
        Assert.Single(resolver.Stores["a"].Current.Entries);
    }
}