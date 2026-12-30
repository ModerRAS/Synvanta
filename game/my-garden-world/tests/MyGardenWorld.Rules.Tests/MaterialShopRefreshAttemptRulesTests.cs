using System.Collections.Immutable;
using MyGardenWorld.Rules.MaterialShop;
using Xunit;

namespace MyGardenWorld.Rules.Tests;

public sealed class MaterialShopRefreshAttemptRulesTests
{
    private static MaterialShopRefreshAttemptLedger ReserveOk(string dayKey = "2026-12-28", int refreshNo = 1, int cost = 0, long mrAfter = 1)
    {
        Assert.True(MaterialShopRefreshAttemptRules.TryReserve(MaterialShopRefreshAttemptLedger.Empty, dayKey, refreshNo, cost, mrAfter, out var updated, out var reason));
        Assert.Equal("material-shop-refresh-attempt-reserved", reason);
        return updated;
    }

    [Fact]
    public void ReserveRejectsInvalidInputs()
    {
        Assert.False(MaterialShopRefreshAttemptRules.TryReserve(MaterialShopRefreshAttemptLedger.Empty, "bad", 1, 0, 1, out _, out var r1));
        Assert.Equal("material-shop-refresh-attempt-invalid", r1);
        Assert.False(MaterialShopRefreshAttemptRules.TryReserve(MaterialShopRefreshAttemptLedger.Empty, "2026-12-28", 0, 0, 1, out _, out _));
        Assert.False(MaterialShopRefreshAttemptRules.TryReserve(MaterialShopRefreshAttemptLedger.Empty, "2026-12-28", 1, -1, 1, out _, out _));
        Assert.False(MaterialShopRefreshAttemptRules.TryReserve(MaterialShopRefreshAttemptLedger.Empty, "2026-12-28", 1, 0, -1, out _, out _));
    }

    [Fact]
    public void DuplicateDayAndRefreshNoRejected()
    {
        var ledger = ReserveOk();
        Assert.False(MaterialShopRefreshAttemptRules.TryReserve(ledger, "2026-12-28", 1, 0, 2, out _, out var reason));
        Assert.Equal("material-shop-refresh-attempt-already-recorded", reason);
        Assert.True(MaterialShopRefreshAttemptRules.TryReserve(ledger, "2026-12-28", 2, 1, 2, out _, out _));
        Assert.True(MaterialShopRefreshAttemptRules.TryReserve(ledger, "2026-12-29", 1, 0, 1, out _, out _));
    }

    [Fact]
    public void FullLedgerFailsClosed()
    {
        var entries = ImmutableArray.CreateBuilder<MaterialShopRefreshAttemptEntry>();
        for (var i = 1; i <= MaterialShopRefreshAttemptRules.MaxKeptAttempts; i++)
            entries.Add(new MaterialShopRefreshAttemptEntry("2026-12-28", i, 0, i, MaterialShopRefreshAttemptPhase.Confirmed, null));
        var ledger = new MaterialShopRefreshAttemptLedger(entries.ToImmutable());
        Assert.False(MaterialShopRefreshAttemptRules.TryReserve(ledger, "2026-12-29", 1, 0, 1, out _, out var reason));
        Assert.Equal("material-shop-refresh-attempt-ledger-full", reason);
    }

    [Fact]
    public void PendingThenConfirmedFlow()
    {
        var ledger = ReserveOk(cost: 4, mrAfter: 7);
        Assert.True(MaterialShopRefreshAttemptRules.TryMarkPending(ledger, "2026-12-28", 1, out var pending, out _));
        Assert.Equal(MaterialShopRefreshAttemptPhase.Pending, pending.Entries[0].Phase);
        Assert.True(MaterialShopRefreshAttemptRules.TryMarkConfirmed(pending, "2026-12-28", 1, out var confirmed, out var reason));
        Assert.Equal("material-shop-refresh-attempt-confirmed", reason);
        Assert.Equal(MaterialShopRefreshAttemptPhase.Confirmed, confirmed.Entries[0].Phase);
        Assert.Equal(4, confirmed.Entries[0].ExpectedCostYuanbao);
        Assert.Equal(7L, confirmed.Entries[0].ExpectedMrCountAfter);
    }

    [Fact]
    public void PendingThenLockedUnknownLocksRefreshNumber()
    {
        var ledger = ReserveOk();
        Assert.True(MaterialShopRefreshAttemptRules.TryMarkPending(ledger, "2026-12-28", 1, out var pending, out _));
        Assert.True(MaterialShopRefreshAttemptRules.TryMarkLockedUnknown(pending, "2026-12-28", 1, out var locked, out var reason));
        Assert.Equal("material-shop-refresh-attempt-locked-unknown", reason);
        Assert.False(MaterialShopRefreshAttemptRules.TryMarkPending(locked, "2026-12-28", 1, out _, out var phaseReason));
        Assert.Equal("material-shop-refresh-attempt-phase-mismatch", phaseReason);
    }

    [Fact]
    public void RejectedCarriesClassificationAndIsTerminal()
    {
        var ledger = ReserveOk();
        Assert.True(MaterialShopRefreshAttemptRules.TryMarkPending(ledger, "2026-12-28", 1, out var pending, out _));
        Assert.True(MaterialShopRefreshAttemptRules.TryMarkRejected(pending, "2026-12-28", 1, MaterialShopRefreshRejection.CostOverLimit, out var rejected, out _));
        Assert.Equal(MaterialShopRefreshAttemptPhase.Rejected, rejected.Entries[0].Phase);
        Assert.Equal(MaterialShopRefreshRejection.CostOverLimit, rejected.Entries[0].Rejection);
        Assert.False(MaterialShopRefreshAttemptRules.TryMarkConfirmed(rejected, "2026-12-28", 1, out _, out _));
    }

    [Fact]
    public void TransitionsRejectMissingOrWrongPhase()
    {
        var ledger = ReserveOk();
        Assert.False(MaterialShopRefreshAttemptRules.TryMarkPending(ledger, "2026-12-28", 99, out _, out var missing));
        Assert.Equal("material-shop-refresh-attempt-not-found", missing);
        Assert.False(MaterialShopRefreshAttemptRules.TryMarkConfirmed(ledger, "2026-12-28", 1, out _, out var wrong));
        Assert.Equal("material-shop-refresh-attempt-phase-mismatch", wrong);
        Assert.False(MaterialShopRefreshAttemptRules.TryMarkRejected(ledger, "2026-12-28", 1, (MaterialShopRefreshRejection)999, out _, out _));
    }

    [Fact]
    public void IsValidRejectsDefaultNullEntriesDuplicatesPairingAndUndefinedPhase()
    {
        Assert.False(MaterialShopRefreshAttemptRules.IsValid(null));
        Assert.False(MaterialShopRefreshAttemptRules.IsValid(new MaterialShopRefreshAttemptLedger(default)));
        Assert.True(MaterialShopRefreshAttemptRules.IsValid(MaterialShopRefreshAttemptLedger.Empty));
        var withNullEntry = ImmutableArray.CreateBuilder<MaterialShopRefreshAttemptEntry>();
        withNullEntry.Add(null!);
        Assert.False(MaterialShopRefreshAttemptRules.IsValid(new MaterialShopRefreshAttemptLedger(withNullEntry.ToImmutable())));
        var duplicate = new MaterialShopRefreshAttemptLedger(ImmutableArray.Create(
            new MaterialShopRefreshAttemptEntry("2026-12-28", 1, 0, 1, MaterialShopRefreshAttemptPhase.Confirmed, null),
            new MaterialShopRefreshAttemptEntry("2026-12-28", 1, 0, 2, MaterialShopRefreshAttemptPhase.Confirmed, null)));
        Assert.False(MaterialShopRefreshAttemptRules.IsValid(duplicate));
        var mispaired = new MaterialShopRefreshAttemptLedger(ImmutableArray.Create(
            new MaterialShopRefreshAttemptEntry("2026-12-28", 1, 0, 1, MaterialShopRefreshAttemptPhase.Reserved, MaterialShopRefreshRejection.ServerRejected)));
        Assert.False(MaterialShopRefreshAttemptRules.IsValid(mispaired));
        var undefined = new MaterialShopRefreshAttemptLedger(ImmutableArray.Create(
            new MaterialShopRefreshAttemptEntry("2026-12-28", 1, 0, 1, (MaterialShopRefreshAttemptPhase)999, null)));
        Assert.False(MaterialShopRefreshAttemptRules.IsValid(undefined));
    }

    private static MaterialShopRefreshAttemptEntry E(string dayKey, int refreshNo, MaterialShopRefreshAttemptPhase phase, MaterialShopRefreshRejection? rejection = null, int cost = 0, long mrAfter = 1)
        => new(dayKey, refreshNo, cost, mrAfter, phase, rejection);

    private static MaterialShopRefreshAttemptLedger LedgerOf(params MaterialShopRefreshAttemptEntry[] entries) => new(entries.ToImmutableArray());

    [Theory]
    [InlineData("2026-2-3")]
    [InlineData("2026-02-30")]
    [InlineData("2026-13-01")]
    [InlineData(" 2026-02-03")]
    [InlineData("2026-02-03 ")]
    [InlineData("2026/02/03")]
    [InlineData("2026-02-03x")]
    [InlineData("")]
    [InlineData("   ")]
    public void IsValidDayKeyRejectsNonCanonical(string dayKey)
    {
        Assert.False(MaterialShopRefreshAttemptRules.IsValidDayKey(dayKey));
        Assert.False(MaterialShopRefreshAttemptRules.IsValid(LedgerOf(E(dayKey, 1, MaterialShopRefreshAttemptPhase.Confirmed))));
    }

    [Theory]
    [InlineData("2026-02", true)]
    [InlineData("2026-13", false)]
    [InlineData("2026-2", false)]
    [InlineData(" 2026-02", false)]
    [InlineData("2026-02 ", false)]
    public void IsValidMonthKeyIsStrict(string monthKey, bool expected) => Assert.Equal(expected, MaterialShopRefreshAttemptRules.IsValidMonthKey(monthKey));

    [Theory]
    [InlineData("2026-01-15", MaterialShopRefreshAttemptPhase.Confirmed, true)]
    [InlineData("2026-01-15", MaterialShopRefreshAttemptPhase.Rejected, true)]
    [InlineData("2026-01-15", MaterialShopRefreshAttemptPhase.Reserved, false)]
    [InlineData("2026-01-15", MaterialShopRefreshAttemptPhase.Pending, false)]
    [InlineData("2026-01-15", MaterialShopRefreshAttemptPhase.LockedUnknown, false)]
    [InlineData("2026-02-01", MaterialShopRefreshAttemptPhase.Confirmed, false)]
    [InlineData("2026-02-02", MaterialShopRefreshAttemptPhase.Confirmed, false)]
    public void TryPartitionOnlyTerminalStrictlyBeforeCurrentDay(string dayKey, MaterialShopRefreshAttemptPhase phase, bool archivable)
    {
        var entry = E(dayKey, 1, phase, phase == MaterialShopRefreshAttemptPhase.Rejected ? MaterialShopRefreshRejection.ServerRejected : null);
        Assert.True(MaterialShopRefreshAttemptRules.TryPartition(LedgerOf(entry), "2026-02-01", out var kept, out var moved));
        Assert.Equal(archivable ? 1 : 0, moved!.Entries.Length);
        Assert.Equal(archivable ? 0 : 1, kept!.Entries.Length);
    }

    [Fact]
    public void TryPartitionRejectsInvalidCurrentDayAndInvalidState()
    {
        Assert.False(MaterialShopRefreshAttemptRules.TryPartition(LedgerOf(E("2026-01-01", 1, MaterialShopRefreshAttemptPhase.Confirmed)), "2026-2-1", out _, out _));
        Assert.False(MaterialShopRefreshAttemptRules.TryPartition(new MaterialShopRefreshAttemptLedger(default), "2026-02-01", out _, out _));
    }

    [Fact]
    public void TryMergeArchiveSkipsIdenticalAndRejectsConflictAndDuplicates()
    {
        var existing = E("2026-01-01", 1, MaterialShopRefreshAttemptPhase.Confirmed, null, 0, 1);
        Assert.True(MaterialShopRefreshAttemptRules.TryMergeArchive(LedgerOf(existing), new[] { existing }, out var same));
        Assert.Single(same!.Entries);
        Assert.False(MaterialShopRefreshAttemptRules.TryMergeArchive(LedgerOf(existing), new[] { E("2026-01-01", 1, MaterialShopRefreshAttemptPhase.Rejected, MaterialShopRefreshRejection.ServerRejected) }, out _));
        Assert.False(MaterialShopRefreshAttemptRules.TryMergeArchive(MaterialShopRefreshAttemptLedger.Empty, new[] { E("2026-01-01", 1, MaterialShopRefreshAttemptPhase.Confirmed), E("2026-01-01", 1, MaterialShopRefreshAttemptPhase.Confirmed, null, 0, 2) }, out _));
        Assert.False(MaterialShopRefreshAttemptRules.TryMergeArchive(MaterialShopRefreshAttemptLedger.Empty, new[] { E("2026-01-01", 1, MaterialShopRefreshAttemptPhase.Reserved) }, out _));
    }

    [Fact]
    public void TryMergeArchiveSortsByDayKeyThenRefreshNoAndEnforcesCap()
    {
        Assert.True(MaterialShopRefreshAttemptRules.TryMergeArchive(MaterialShopRefreshAttemptLedger.Empty, new[] { E("2026-01-02", 1, MaterialShopRefreshAttemptPhase.Confirmed), E("2026-01-01", 2, MaterialShopRefreshAttemptPhase.Confirmed), E("2026-01-01", 1, MaterialShopRefreshAttemptPhase.Confirmed) }, out var merged));
        Assert.Equal(new[] { ("2026-01-01", 1), ("2026-01-01", 2), ("2026-01-02", 1) }, merged!.Entries.Select(e => (e.DayKey, e.RefreshNo)).ToArray());
        var full = ImmutableArray.CreateBuilder<MaterialShopRefreshAttemptEntry>();
        for (var i = 1; i <= MaterialShopRefreshAttemptRules.MaxArchivedAttemptsPerMonth; i++) full.Add(E("2026-01-01", i, MaterialShopRefreshAttemptPhase.Confirmed));
        Assert.True(MaterialShopRefreshAttemptRules.TryMergeArchive(new MaterialShopRefreshAttemptLedger(full.ToImmutable()), Array.Empty<MaterialShopRefreshAttemptEntry>(), out _));
        Assert.False(MaterialShopRefreshAttemptRules.TryMergeArchive(new MaterialShopRefreshAttemptLedger(full.ToImmutable()), new[] { E("2026-01-02", 1, MaterialShopRefreshAttemptPhase.Confirmed) }, out _));
    }

    [Fact]
    public void ReserveAndTransitionFailClosedOnInvalidState()
    {
        var invalid = new MaterialShopRefreshAttemptLedger(default);
        Assert.False(MaterialShopRefreshAttemptRules.TryReserve(invalid, "2026-12-28", 1, 0, 1, out _, out var reason));
        Assert.Equal("material-shop-refresh-attempt-state-invalid", reason);
        Assert.False(MaterialShopRefreshAttemptRules.TryMarkPending(invalid, "2026-12-28", 1, out _, out var transitionReason));
        Assert.Equal("material-shop-refresh-attempt-state-invalid", transitionReason);
    }
}
