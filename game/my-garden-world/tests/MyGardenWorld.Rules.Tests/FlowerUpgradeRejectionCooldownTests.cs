using MyGardenWorld.Rules.FlowerUpgrade;

namespace MyGardenWorld.Rules.Tests;

public sealed class FlowerUpgradeRejectionCooldownTests
{
    private const long Now = 1_700_000_000_000L;

    [Fact]
    public void Default_business_rejection_blocks_for_five_minutes_without_mutating_empty()
    {
        var empty = FlowerUpgradeRejectionCooldown.Empty;
        var blocked = empty.RecordBusinessRejection(Now, FlowerUpgradeGuardSettings.Default.RejectionCooldownMilliseconds);
        Assert.Equal(Now + 300_000, blocked.BlockedUntilUnixMs);
        Assert.False(empty.IsBlocked(Now));
        Assert.True(blocked.IsBlocked(Now));
        Assert.True(blocked.IsBlocked(Now + 1));
        Assert.True(blocked.IsBlocked(Now + 299_999));
        Assert.False(blocked.IsBlocked(Now + 300_000));
    }

    [Fact]
    public void Zero_override_disables_new_window_and_success_clears_but_unknown_never_creates_or_clears()
    {
        var empty = FlowerUpgradeRejectionCooldown.Empty;
        Assert.Same(empty, empty.RecordBusinessRejection(Now, 0));
        var blocked = empty.RecordBusinessRejection(Now, 300_000);
        Assert.Same(blocked, blocked.RecordUnknownOrPending());
        Assert.Same(blocked, blocked.RecordBusinessRejection(Now + 1000, 0));
        Assert.Equal(Now + 300_000, blocked.BlockedUntilUnixMs);
        Assert.Equal(Now + 301_000, blocked.RecordBusinessRejection(Now + 1000, 300_000).BlockedUntilUnixMs);
        Assert.Equal(FlowerUpgradeRejectionCooldown.Empty, blocked.RecordAuthoritativeSuccess());
    }

    [Fact]
    public void Invalid_clock_or_negative_window_does_not_change_state_and_gate_checks_cooldown_explicitly()
    {
        var blocked = FlowerUpgradeRejectionCooldown.Empty.RecordBusinessRejection(Now, 300_000);
        Assert.Same(blocked, blocked.RecordBusinessRejection(0, 300_000));
        Assert.Same(blocked, blocked.RecordBusinessRejection(-1, 300_000));
        Assert.Same(blocked, blocked.RecordBusinessRejection(Now, -1));
        Assert.False(blocked.IsBlocked(0));
        Assert.False(blocked.IsBlocked(-1));
        Assert.Equal(long.MaxValue, FlowerUpgradeRejectionCooldown.Empty.RecordBusinessRejection(long.MaxValue, 1).BlockedUntilUnixMs);

        var blockedGate = FlowerUpgradeSpendingGate.EvaluateWithCooldown("guard", null,
            20_000, 20, 5_000, 5, 0, 0, 0, blocked, Now + 1);
        Assert.False(blockedGate.Allowed);
        Assert.Equal("flower-upgrade-rejection-cooldown", blockedGate.Reason);
        Assert.Null(blockedGate.ProjectedGold);
        var allowedGate = FlowerUpgradeSpendingGate.EvaluateWithCooldown("guard", null,
            20_000, 20, 5_000, 5, 0, 0, 0, blocked, Now + 300_000);
        Assert.True(allowedGate.Allowed);
        Assert.Equal(15_000, allowedGate.ProjectedGold);
    }
}
