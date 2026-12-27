using MyGardenWorld.Rules.FlowerUpgrade;

namespace MyGardenWorld.Rules.Tests;

public sealed class FlowerUpgradeGuardLedgerRulesTests
{
    private static readonly TimeZoneInfo Utc8 = TimeZoneInfo.CreateCustomTimeZone("ledger-utc8", TimeSpan.FromHours(8), "UTC+8", "UTC+8");
    private static readonly long T0 = DateTimeOffset.Parse("2026-12-31T03:30:00Z", System.Globalization.CultureInfo.InvariantCulture).ToUnixTimeMilliseconds();
    private static readonly long NextLocalDay = DateTimeOffset.Parse("2026-12-31T16:00:01Z", System.Globalization.CultureInfo.InvariantCulture).ToUnixTimeMilliseconds();
    private static readonly FlowerUpgradeCostRow Cost = new(23001, 1, 80, 22001, 1);
    private static FlowerUpgradeGuardLedgerState Reserved() => Assert.IsType<FlowerUpgradeGuardLedgerState>(FlowerUpgradeGuardLedgerRules.Prepare(null, T0, Utc8, Cost).State);

    [Fact]
    public void Prepare_reserves_attempt_and_gold_once_before_dispatch_and_original_state_stays_immutable()
    {
        var empty = FlowerUpgradeGuardLedgerRules.ReadDay(null, T0, Utc8); Assert.True(empty.Accepted); Assert.Equal("2026-12-31", empty.State!.DayKey); Assert.Equal(0, empty.State.AttemptsToday);
        var reserved = FlowerUpgradeGuardLedgerRules.Prepare(empty.State, T0, Utc8, Cost);
        Assert.True(reserved.Accepted); Assert.Equal("flower-upgrade-ledger-attempt-reserved", reserved.Reason); Assert.Equal(1, reserved.State!.AttemptsToday); Assert.Equal(80, reserved.State.GoldSpentToday);
        Assert.Equal(new FlowerUpgradeLedgerPending(23001, 1, 80, 22001, 1, FlowerUpgradeLedgerPhase.Pending), reserved.State.Pending); Assert.Null(empty.State.Pending); Assert.Equal(0, empty.State.AttemptsToday);
        var flight = FlowerUpgradeGuardLedgerRules.MarkInFlight(reserved.State); Assert.True(flight.Accepted); Assert.Equal(FlowerUpgradeLedgerPhase.InFlight, flight.State!.Pending!.Phase); Assert.Equal(FlowerUpgradeLedgerPhase.Pending, reserved.State!.Pending!.Phase);
        Assert.False(FlowerUpgradeGuardLedgerRules.MarkInFlight(flight.State).Accepted);
    }

    [Fact]
    public void Pending_and_nonconfirmed_settled_attempts_block_new_reservations_without_changing_counters()
    {
        var flight = FlowerUpgradeGuardLedgerRules.MarkInFlight(Reserved()).State!;
        var pendingBlocked = FlowerUpgradeGuardLedgerRules.Prepare(Reserved(), T0, Utc8, Cost);
        Assert.False(pendingBlocked.Accepted); Assert.Equal("flower-upgrade-ledger-pending-blocks", pendingBlocked.Reason); Assert.Equal(1, pendingBlocked.State!.AttemptsToday);
        foreach (var outcome in new[] { FlowerUpgradeLedgerPhase.Failed, FlowerUpgradeLedgerPhase.Unknown })
        {
            var settled = FlowerUpgradeGuardLedgerRules.Settle(flight, outcome); Assert.True(settled.Accepted); Assert.Equal(outcome, settled.State!.Pending!.Phase);
            Assert.True(FlowerUpgradeGuardLedgerRules.IsBlocked(settled.State, T0, Utc8));
            var blocked = FlowerUpgradeGuardLedgerRules.Prepare(settled.State, T0 + 1, Utc8, Cost); Assert.False(blocked.Accepted); Assert.Equal("flower-upgrade-ledger-pending-blocks", blocked.Reason); Assert.Same(settled.State, blocked.State);
        }
        Assert.False(FlowerUpgradeGuardLedgerRules.Settle(Reserved(), FlowerUpgradeLedgerPhase.Confirmed).Accepted);
    }

    [Fact]
    public void Confirmed_releases_block_and_allows_later_reservation_while_counters_accumulate_for_same_day()
    {
        var flight = FlowerUpgradeGuardLedgerRules.MarkInFlight(Reserved()).State!;
        var done = FlowerUpgradeGuardLedgerRules.Settle(flight, FlowerUpgradeLedgerPhase.Confirmed); Assert.True(done.Accepted); Assert.Equal(FlowerUpgradeLedgerPhase.Confirmed, done.State!.Pending!.Phase); Assert.False(FlowerUpgradeGuardLedgerRules.IsBlocked(done.State, T0, Utc8));
        Assert.False(FlowerUpgradeGuardLedgerRules.Settle(done.State, FlowerUpgradeLedgerPhase.Failed).Accepted);
        var next = FlowerUpgradeGuardLedgerRules.Prepare(done.State, T0 + 100, Utc8, Cost); Assert.True(next.Accepted); Assert.Equal(2, next.State!.AttemptsToday); Assert.Equal(160, next.State.GoldSpentToday); Assert.Equal(FlowerUpgradeLedgerPhase.Pending, next.State.Pending!.Phase);
    }

    [Fact]
    public void Rollover_uses_explicit_timezone_clears_block_and_counters_but_utc_same_instant_stays_blocked()
    {
        var unknown = FlowerUpgradeGuardLedgerRules.Settle(FlowerUpgradeGuardLedgerRules.MarkInFlight(Reserved()).State!, FlowerUpgradeLedgerPhase.Unknown).State!;
        var stillOldInUtc = FlowerUpgradeGuardLedgerRules.ReadDay(unknown, NextLocalDay, TimeZoneInfo.Utc); Assert.True(stillOldInUtc.Accepted); Assert.Equal("flower-upgrade-ledger-same-day", stillOldInUtc.Reason); Assert.Same(unknown, stillOldInUtc.State); Assert.True(FlowerUpgradeGuardLedgerRules.IsBlocked(stillOldInUtc.State, NextLocalDay, TimeZoneInfo.Utc));
        var rolled = FlowerUpgradeGuardLedgerRules.ReadDay(unknown, NextLocalDay, Utc8); Assert.True(rolled.Accepted); Assert.Equal("flower-upgrade-ledger-day-rolled", rolled.Reason); Assert.Equal("2027-01-01", rolled.State!.DayKey); Assert.Equal(0, rolled.State.AttemptsToday); Assert.Equal(0, rolled.State.GoldSpentToday); Assert.Null(rolled.State.Pending); Assert.False(FlowerUpgradeGuardLedgerRules.IsBlocked(rolled.State, NextLocalDay, Utc8));
        Assert.True(FlowerUpgradeGuardLedgerRules.Prepare(rolled.State, NextLocalDay, Utc8, Cost).Accepted);
        Assert.False(FlowerUpgradeGuardLedgerRules.ReadDay(new FlowerUpgradeGuardLedgerState("2026-12-31", -1, 0, null), T0, Utc8).Accepted);
        Assert.Equal("flower-upgrade-ledger-clock-invalid", FlowerUpgradeGuardLedgerRules.ReadDay(unknown, 0, Utc8).Reason);
        Assert.Equal("flower-upgrade-ledger-cost-invalid", FlowerUpgradeGuardLedgerRules.Prepare(unknown, T0, Utc8, null).Reason);
        Assert.Equal("flower-upgrade-ledger-arithmetic-overflow", FlowerUpgradeGuardLedgerRules.Prepare(new FlowerUpgradeGuardLedgerState("2026-12-31", 0, long.MaxValue, null), T0, Utc8, Cost).Reason);
    }
}
