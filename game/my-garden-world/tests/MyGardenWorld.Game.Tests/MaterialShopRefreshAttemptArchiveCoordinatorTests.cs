using MyGardenWorld.Game.MaterialShop;
using MyGardenWorld.Rules.MaterialShop;
using Xunit;

namespace MyGardenWorld.Game.Tests;

public sealed class MaterialShopRefreshAttemptArchiveCoordinatorTests
{
    private static MaterialShopRefreshAttemptEntry E(string dayKey, int refreshNo, MaterialShopRefreshAttemptPhase phase, MaterialShopRefreshRejection? rejection = null, int cost = 0, long mrAfter = 1)
        => MaterialShopRefreshAttemptTestLedger.Entry(dayKey, refreshNo, phase, rejection, cost, mrAfter);

    [Fact]
    public void ArchiveMovesOnlyTerminalEntriesStrictlyBeforeCurrentDayAcrossMonths()
    {
        var live = new MaterialShopRefreshAttemptInMemoryStore(MaterialShopRefreshAttemptTestLedger.LedgerOf(
            E("2026-01-15", 1, MaterialShopRefreshAttemptPhase.Confirmed),
            E("2026-02-10", 1, MaterialShopRefreshAttemptPhase.Rejected, MaterialShopRefreshRejection.ServerRejected),
            E("2026-02-10", 2, MaterialShopRefreshAttemptPhase.Reserved),
            E("2026-03-01", 1, MaterialShopRefreshAttemptPhase.Confirmed)));
        var jan = new MaterialShopRefreshAttemptInMemoryStore();
        var feb = new MaterialShopRefreshAttemptInMemoryStore();
        var outcome = MaterialShopRefreshAttemptArchiveCoordinator.Archive(live, month => month switch { "2026-01" => jan, "2026-02" => feb, _ => throw new InvalidOperationException(month) }, "2026-03-01");
        Assert.Equal(MaterialShopRefreshAttemptArchiveCoordinator.ArchiveOutcome.Archived, outcome);
        Assert.True(jan.TryRead(out var janLedger) == MaterialShopRefreshAttemptFileStoreReadStatus.Ok);
        Assert.Equal(new[] { ("2026-01-15", 1) }, janLedger.Entries.Select(e => (e.DayKey, e.RefreshNo)).ToArray());
        Assert.True(feb.TryRead(out var febLedger) == MaterialShopRefreshAttemptFileStoreReadStatus.Ok);
        Assert.Equal(new[] { ("2026-02-10", 1) }, febLedger.Entries.Select(e => (e.DayKey, e.RefreshNo)).ToArray());
        Assert.True(live.TryRead(out var remaining) == MaterialShopRefreshAttemptFileStoreReadStatus.Ok);
        Assert.Equal(new[] { ("2026-02-10", 2), ("2026-03-01", 1) }, remaining.Entries.Select(e => (e.DayKey, e.RefreshNo)).ToArray());
    }

    [Fact]
    public void ArchiveReturnsNoArchivableEntriesWithoutWrites()
    {
        var live = new MaterialShopRefreshAttemptInMemoryStore(MaterialShopRefreshAttemptTestLedger.LedgerOf(
            E("2026-03-01", 1, MaterialShopRefreshAttemptPhase.Confirmed), E("2026-02-28", 1, MaterialShopRefreshAttemptPhase.Reserved)));
        var outcome = MaterialShopRefreshAttemptArchiveCoordinator.Archive(live, _ => new MaterialShopRefreshAttemptInMemoryStore(), "2026-03-01");
        Assert.Equal(MaterialShopRefreshAttemptArchiveCoordinator.ArchiveOutcome.NoArchivableEntries, outcome);
        Assert.False(live.Wrote);
    }

    [Fact]
    public void ArchiveRejectsInvalidCurrentDayKeyWithoutWrites()
    {
        var live = new MaterialShopRefreshAttemptInMemoryStore(MaterialShopRefreshAttemptTestLedger.LedgerOf(E("2026-01-01", 1, MaterialShopRefreshAttemptPhase.Confirmed)));
        Assert.Equal(MaterialShopRefreshAttemptArchiveCoordinator.ArchiveOutcome.Unavailable, MaterialShopRefreshAttemptArchiveCoordinator.Archive(live, _ => new MaterialShopRefreshAttemptInMemoryStore(), "2026-2-1"));
        Assert.False(live.Wrote);
    }

    [Fact]
    public void ArchivePreChecksConflictingShardWithoutAnyWrites()
    {
        var live = new MaterialShopRefreshAttemptInMemoryStore(MaterialShopRefreshAttemptTestLedger.LedgerOf(E("2026-01-01", 1, MaterialShopRefreshAttemptPhase.Confirmed, null, 0, 1)));
        var jan = new MaterialShopRefreshAttemptInMemoryStore(MaterialShopRefreshAttemptTestLedger.LedgerOf(E("2026-01-01", 1, MaterialShopRefreshAttemptPhase.Rejected, MaterialShopRefreshRejection.ServerRejected)));
        Assert.Equal(MaterialShopRefreshAttemptArchiveCoordinator.ArchiveOutcome.Unavailable, MaterialShopRefreshAttemptArchiveCoordinator.Archive(live, _ => jan, "2026-02-01"));
        Assert.False(live.Wrote);
        Assert.False(jan.Wrote);
    }

    [Fact]
    public void ArchiveSkipsIdenticalShardEntryIdempotently()
    {
        var entry = E("2026-01-01", 1, MaterialShopRefreshAttemptPhase.Confirmed, null, 0, 1);
        var live = new MaterialShopRefreshAttemptInMemoryStore(MaterialShopRefreshAttemptTestLedger.LedgerOf(entry));
        var jan = new MaterialShopRefreshAttemptInMemoryStore(MaterialShopRefreshAttemptTestLedger.LedgerOf(entry));
        Assert.Equal(MaterialShopRefreshAttemptArchiveCoordinator.ArchiveOutcome.Archived, MaterialShopRefreshAttemptArchiveCoordinator.Archive(live, _ => jan, "2026-02-01"));
        Assert.True(jan.TryRead(out var janLedger) == MaterialShopRefreshAttemptFileStoreReadStatus.Ok);
        Assert.Single(janLedger.Entries);
        Assert.True(live.TryRead(out var remaining) == MaterialShopRefreshAttemptFileStoreReadStatus.Ok);
        Assert.Empty(remaining.Entries);
    }

    [Fact]
    public void ArchiveRejectsFullShardWithoutWrites()
    {
        var full = System.Collections.Immutable.ImmutableArray.CreateBuilder<MaterialShopRefreshAttemptEntry>();
        for (var i = 1; i <= MaterialShopRefreshAttemptRules.MaxArchivedAttemptsPerMonth; i++) full.Add(E("2026-01-01", i, MaterialShopRefreshAttemptPhase.Confirmed));
        var jan = new MaterialShopRefreshAttemptInMemoryStore(new MaterialShopRefreshAttemptLedger(full.ToImmutable()));
        var live = new MaterialShopRefreshAttemptInMemoryStore(MaterialShopRefreshAttemptTestLedger.LedgerOf(E("2026-01-02", 1, MaterialShopRefreshAttemptPhase.Confirmed)));
        Assert.Equal(MaterialShopRefreshAttemptArchiveCoordinator.ArchiveOutcome.Unavailable, MaterialShopRefreshAttemptArchiveCoordinator.Archive(live, _ => jan, "2026-02-01"));
        Assert.False(live.Wrote);
        Assert.False(jan.Wrote);
    }

    [Fact]
    public void ArchiveFillsShardToExactly500()
    {
        var builder = System.Collections.Immutable.ImmutableArray.CreateBuilder<MaterialShopRefreshAttemptEntry>();
        for (var i = 1; i < MaterialShopRefreshAttemptRules.MaxArchivedAttemptsPerMonth; i++) builder.Add(E("2026-01-01", i, MaterialShopRefreshAttemptPhase.Confirmed));
        var jan = new MaterialShopRefreshAttemptInMemoryStore(new MaterialShopRefreshAttemptLedger(builder.ToImmutable()));
        var live = new MaterialShopRefreshAttemptInMemoryStore(MaterialShopRefreshAttemptTestLedger.LedgerOf(E("2026-01-02", 1, MaterialShopRefreshAttemptPhase.Confirmed)));
        Assert.Equal(MaterialShopRefreshAttemptArchiveCoordinator.ArchiveOutcome.Archived, MaterialShopRefreshAttemptArchiveCoordinator.Archive(live, _ => jan, "2026-02-01"));
        Assert.True(jan.TryRead(out var janLedger) == MaterialShopRefreshAttemptFileStoreReadStatus.Ok);
        Assert.Equal(MaterialShopRefreshAttemptRules.MaxArchivedAttemptsPerMonth, janLedger.Entries.Length);
    }

    [Fact]
    public void ArchiveReturnsUnavailableForInvalidOrBusyShard()
    {
        var live = new MaterialShopRefreshAttemptInMemoryStore(MaterialShopRefreshAttemptTestLedger.LedgerOf(E("2026-01-01", 1, MaterialShopRefreshAttemptPhase.Confirmed)));
        var corrupt = new MaterialShopRefreshAttemptInMemoryStore { InvalidRead = true };
        Assert.Equal(MaterialShopRefreshAttemptArchiveCoordinator.ArchiveOutcome.Unavailable, MaterialShopRefreshAttemptArchiveCoordinator.Archive(live, _ => corrupt, "2026-02-01"));
        Assert.False(live.Wrote);
        var busy = new MaterialShopRefreshAttemptInMemoryStore();
        Assert.True(busy.TryAcquireExclusiveLease(out var held));
        try
        {
            Assert.Equal(MaterialShopRefreshAttemptArchiveCoordinator.ArchiveOutcome.Unavailable, MaterialShopRefreshAttemptArchiveCoordinator.Archive(live, _ => busy, "2026-02-01"));
            Assert.False(live.Wrote);
        }
        finally { held.Dispose(); }
    }
}

public sealed class MaterialShopRefreshAttemptLocalEntryTests
{
    private sealed class FakeResolver : IMaterialShopRefreshAttemptArchiveResolver
    {
        private readonly Dictionary<string, MaterialShopRefreshAttemptInMemoryStore> _shards = new(StringComparer.Ordinal);
        public void Seed(string monthKey, MaterialShopRefreshAttemptLedger ledger) => _shards[monthKey] = new MaterialShopRefreshAttemptInMemoryStore(ledger);
        public string PathForMonth(string monthKey) => "memory://" + monthKey;
        public IReadOnlyList<string> KnownMonthKeys() => _shards.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray();
        public IMaterialShopRefreshAttemptStore ForMonth(string monthKey)
        {
            if (!_shards.TryGetValue(monthKey, out var store))
            {
                store = new MaterialShopRefreshAttemptInMemoryStore();
                _shards[monthKey] = store;
            }
            return store;
        }
    }

    private static MaterialShopRefreshAttemptEntry E(string dayKey, int refreshNo, MaterialShopRefreshAttemptPhase phase, MaterialShopRefreshRejection? rejection = null)
        => MaterialShopRefreshAttemptTestLedger.Entry(dayKey, refreshNo, phase, rejection);

    [Fact]
    public void TryReserveCheckedWritesLiveWhenKeyIsNew()
    {
        var live = new MaterialShopRefreshAttemptInMemoryStore();
        var entry = new MaterialShopRefreshAttemptLocalEntry(live, new FakeResolver());
        Assert.True(entry.TryReserveChecked("2026-03-01", 1, 4, 7, out var reason));
        Assert.Null(reason);
        Assert.True(live.TryRead(out var ledger) == MaterialShopRefreshAttemptFileStoreReadStatus.Ok);
        Assert.Single(ledger.Entries);
        Assert.Equal(MaterialShopRefreshAttemptPhase.Reserved, ledger.Entries[0].Phase);
    }

    [Fact]
    public void TryReserveCheckedRejectsDuplicateInLiveWithoutWrite()
    {
        var live = new MaterialShopRefreshAttemptInMemoryStore(MaterialShopRefreshAttemptTestLedger.LedgerOf(E("2026-03-01", 1, MaterialShopRefreshAttemptPhase.Reserved)));
        var entry = new MaterialShopRefreshAttemptLocalEntry(live, new FakeResolver());
        Assert.False(entry.TryReserveChecked("2026-03-01", 1, 0, 1, out var reason));
        Assert.Equal("material-shop-refresh-attempt-duplicate-refresh-day", reason);
        Assert.False(live.Wrote);
    }

    [Fact]
    public void TryReserveCheckedRejectsArchivedKeyAndNonTerminalShard()
    {
        var resolver = new FakeResolver();
        resolver.Seed("2026-01", MaterialShopRefreshAttemptTestLedger.LedgerOf(E("2026-01-15", 1, MaterialShopRefreshAttemptPhase.Confirmed)));
        var live = new MaterialShopRefreshAttemptInMemoryStore();
        var entry = new MaterialShopRefreshAttemptLocalEntry(live, resolver);
        Assert.False(entry.TryReserveChecked("2026-01-15", 1, 0, 1, out var reason));
        Assert.Equal("material-shop-refresh-attempt-duplicate-refresh-day", reason);
        Assert.False(live.Wrote);
        resolver.Seed("2026-02", MaterialShopRefreshAttemptTestLedger.LedgerOf(E("2026-02-01", 1, MaterialShopRefreshAttemptPhase.Reserved)));
        Assert.False(entry.TryReserveChecked("2026-03-01", 1, 0, 1, out _));
        Assert.False(live.Wrote);
    }

    [Fact]
    public void TryReserveCheckedRejectsInvalidDayKeyAndBusyLive()
    {
        var live = new MaterialShopRefreshAttemptInMemoryStore();
        var entry = new MaterialShopRefreshAttemptLocalEntry(live, new FakeResolver());
        Assert.False(entry.TryReserveChecked("2026-2-1", 1, 0, 1, out var reason));
        Assert.Equal("material-shop-refresh-attempt-daykey-invalid", reason);
        Assert.True(live.TryAcquireExclusiveLease(out var held));
        try { Assert.False(entry.TryReserveChecked("2026-03-01", 1, 0, 1, out _)); }
        finally { held.Dispose(); }
        Assert.False(live.Wrote);
    }

    [Fact]
    public void ArchiveDelegatesToCoordinatorWithResolverMonths()
    {
        var live = new MaterialShopRefreshAttemptInMemoryStore(MaterialShopRefreshAttemptTestLedger.LedgerOf(E("2026-01-01", 1, MaterialShopRefreshAttemptPhase.Confirmed)));
        var entry = new MaterialShopRefreshAttemptLocalEntry(live, new FakeResolver());
        Assert.Equal(MaterialShopRefreshAttemptArchiveCoordinator.ArchiveOutcome.Archived, entry.Archive("2026-02-01"));
        Assert.True(live.TryRead(out var ledger) == MaterialShopRefreshAttemptFileStoreReadStatus.Ok);
        Assert.Empty(ledger.Entries);
    }
}