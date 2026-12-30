using System.Collections.Immutable;
using MyGardenWorld.Game.Persistence;
using MyGardenWorld.Game.WeeklyRewards;
using MyGardenWorld.Rules.WeeklyRewards;

namespace MyGardenWorld.Game.Tests;

public sealed class WeeklyRewardClaimAttemptLocalEntryTests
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

    private static WeeklyRewardClaimAttemptEntry Entry(long id, string weekKey = "week-1", string claimKey = "claim", WeeklyRewardClaimAttemptPhase phase = WeeklyRewardClaimAttemptPhase.Confirmed)
        => new(id, weekKey, WeeklyRewardClaimFamily.WeeklyActivity, claimKey, 1000, phase, WeeklyRewardClaimAttemptRules.NoRejection);

    private static WeeklyRewardClaimAttemptLedger Ledger(params WeeklyRewardClaimAttemptEntry[] entries) => new(entries.ToImmutableArray());

    [Fact]
    public void ReserveNext_ReservesWithNextId()
    {
        var live = new MemoryStore();
        var entry = new WeeklyRewardClaimAttemptLocalEntry(live, new MemoryResolver());
        Assert.Equal(WeeklyRewardClaimAttemptCoordinator.CoordinatorOutcome.Reserved,
            entry.ReserveNext("week-1", WeeklyRewardClaimFamily.WeeklyActivity, "claim", 1000, out var attemptId));
        Assert.Equal(1, attemptId);
        Assert.Single(live.Current.Entries);
        Assert.Equal(WeeklyRewardClaimAttemptPhase.Reserved, live.Current.Entries[0].Phase);
    }

    [Fact]
    public void ReserveNext_RejectsDuplicateLiveKey()
    {
        var live = new MemoryStore { Current = Ledger(Entry(1, phase: WeeklyRewardClaimAttemptPhase.Pending)) };
        var entry = new WeeklyRewardClaimAttemptLocalEntry(live, new MemoryResolver());
        Assert.Equal(WeeklyRewardClaimAttemptCoordinator.CoordinatorOutcome.ClaimWeekAlreadyAttempted,
            entry.ReserveNext("week-1", WeeklyRewardClaimFamily.WeeklyActivity, "claim", 1000, out var attemptId));
        Assert.Equal(0, attemptId);
        Assert.Equal(0, live.WriteCount);
    }

    [Fact]
    public void ReserveNext_RejectsArchivedKeyEvenAfterLiveTrimmed()
    {
        var live = new MemoryStore();
        var resolver = new MemoryResolver();
        resolver.Stores["week-1"] = new MemoryStore { Current = Ledger(Entry(5)) };
        var entry = new WeeklyRewardClaimAttemptLocalEntry(live, resolver);
        Assert.Equal(WeeklyRewardClaimAttemptCoordinator.CoordinatorOutcome.ClaimWeekAlreadyAttempted,
            entry.ReserveNext("week-1", WeeklyRewardClaimFamily.WeeklyActivity, "claim", 1000, out _));
    }

    [Fact]
    public void Archive_DelegatesToCoordinator()
    {
        var live = new MemoryStore { Current = Ledger(Entry(1)) };
        var resolver = new MemoryResolver();
        var entry = new WeeklyRewardClaimAttemptLocalEntry(live, resolver);
        Assert.Equal(WeeklyRewardClaimAttemptArchiveCoordinator.ArchiveOutcome.Archived, entry.Archive(Week1));
        Assert.Empty(live.Current.Entries);
        Assert.Single(resolver.Stores["week-1"].Current.Entries);
    }

    [Fact]
    public void ReserveNext_InvalidInputIsUnavailable()
    {
        var live = new MemoryStore();
        var entry = new WeeklyRewardClaimAttemptLocalEntry(live, new MemoryResolver());
        Assert.Equal(WeeklyRewardClaimAttemptCoordinator.CoordinatorOutcome.Unavailable,
            entry.ReserveNext("", WeeklyRewardClaimFamily.WeeklyActivity, "claim", 1000, out _));
    }
}