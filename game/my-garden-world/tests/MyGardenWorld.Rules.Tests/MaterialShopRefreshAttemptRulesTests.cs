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
