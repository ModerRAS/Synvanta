using MyGardenWorld.Rules.Cultivation;

namespace MyGardenWorld.Rules.Tests;

public sealed class CultivationFailureCooldownRulesTests
{
    [Fact]
    public void Empty_null_or_positive_until_and_only_valid_trusted_time_can_establish_unblocked_state()
    {
        Assert.Equal(1_800_000L, CultivationFailureCooldownRules.FailureCooldownMs); Assert.Null(CultivationFailureCooldownRules.Empty.BlockedUntilUnixMs); Assert.True(CultivationFailureCooldownRules.IsValid(CultivationFailureCooldownRules.Empty)); Assert.True(CultivationFailureCooldownRules.IsValid(new(1))); Assert.False(CultivationFailureCooldownRules.IsBlocked(CultivationFailureCooldownRules.Empty, 1));
        foreach (var cooldown in new CultivationFailureCooldown?[] { null, new(0), new(-1), new(long.MinValue) }) { Assert.False(CultivationFailureCooldownRules.IsValid(cooldown)); Assert.True(CultivationFailureCooldownRules.IsBlocked(cooldown, 100)); }
        Assert.True(CultivationFailureCooldownRules.IsBlocked(CultivationFailureCooldownRules.Empty, 0)); Assert.True(CultivationFailureCooldownRules.IsBlocked(CultivationFailureCooldownRules.Empty, -1));
        Assert.True(CultivationFailureCooldownRules.IsBlocked(new(101), 100)); Assert.False(CultivationFailureCooldownRules.IsBlocked(new(100), 100)); Assert.False(CultivationFailureCooldownRules.IsBlocked(new(99), 100)); Assert.False(CultivationFailureCooldownRules.IsBlocked(new(1), 100));
    }

    [Fact]
    public void Only_business_rejection_records_thirty_minutes_extends_never_shortens_and_saturates_clock_addition()
    {
        var at100 = CultivationFailureCooldownRules.RecordBusinessRejection(CultivationFailureCooldownRules.Empty, 100); Assert.True(at100.Accepted); Assert.Equal("cultivation-business-rejection-recorded", at100.Reason); Assert.Equal(100 + 1_800_000L, at100.State.BlockedUntilUnixMs);
        var later = CultivationFailureCooldownRules.RecordBusinessRejection(at100.State, 100 + 1000); Assert.True(later.Accepted); Assert.Equal(100 + 1000 + 1_800_000L, later.State.BlockedUntilUnixMs);
        var older = CultivationFailureCooldownRules.RecordBusinessRejection(later.State, 50); Assert.True(older.Accepted); Assert.Equal(later.State, older.State);
        var saturated = CultivationFailureCooldownRules.RecordBusinessRejection(CultivationFailureCooldownRules.Empty, long.MaxValue); Assert.True(saturated.Accepted); Assert.Equal(long.MaxValue, saturated.State.BlockedUntilUnixMs); Assert.True(CultivationFailureCooldownRules.IsBlocked(saturated.State, long.MaxValue - 1)); Assert.False(CultivationFailureCooldownRules.IsBlocked(saturated.State, long.MaxValue));
        var rejected = new CultivationFailureCooldown(500); var result = CultivationFailureCooldownRules.RecordBusinessRejection(rejected, 0); Assert.False(result.Accepted); Assert.Equal("cultivation-cooldown-clock-invalid", result.Reason); Assert.Equal(rejected, result.State);
        Assert.False(CultivationFailureCooldownRules.RecordBusinessRejection(rejected, -1).Accepted);
        var invalid = CultivationFailureCooldownRules.RecordBusinessRejection(new(0), 100); Assert.False(invalid.Accepted); Assert.Equal("cultivation-cooldown-state-invalid", invalid.Reason); Assert.Equal(CultivationFailureCooldownRules.Empty, invalid.State);
    }

    [Fact]
    public void Expiry_does_not_mutate_state_authoritative_success_clears_and_chains_have_independent_values()
    {
        var rejected = CultivationFailureCooldownRules.RecordBusinessRejection(CultivationFailureCooldownRules.Empty, 1000).State; var invalidClock = new CultivationFailureCooldown(500); Assert.Equal(invalidClock, CultivationFailureCooldownRules.RecordBusinessRejection(invalidClock, 0).State);
        Assert.False(CultivationFailureCooldownRules.IsBlocked(rejected, 1000 + 1_800_000L)); Assert.Equal(1000 + 1_800_000L, rejected.BlockedUntilUnixMs); Assert.True(CultivationFailureCooldownRules.IsBlocked(rejected, 1000 + 1_800_000L - 1));
        var success = CultivationFailureCooldownRules.RecordAuthoritativeSuccess(rejected); Assert.True(success.Accepted); Assert.Equal("cultivation-cooldown-cleared", success.Reason); Assert.Equal(CultivationFailureCooldownRules.Empty, success.State); Assert.Null(success.State.BlockedUntilUnixMs);
        foreach (var invalid in new CultivationFailureCooldown?[] { null, new(0), new(-1) }) { var r = CultivationFailureCooldownRules.RecordAuthoritativeSuccess(invalid); Assert.False(r.Accepted); Assert.Null(r.State.BlockedUntilUnixMs); }
        var start = CultivationFailureCooldownRules.RecordBusinessRejection(CultivationFailureCooldownRules.Empty, 1234).State; var recv = CultivationFailureCooldownRules.RecordBusinessRejection(CultivationFailureCooldownRules.Empty, 10).State; Assert.True(CultivationFailureCooldownRules.IsBlocked(start, 1234 + 1_799_999)); Assert.False(CultivationFailureCooldownRules.IsBlocked(recv, 1234 + 1_799_999)); Assert.Equal(CultivationChainKind.Start, (CultivationChainKind)0); Assert.Equal(CultivationChainKind.Recv, (CultivationChainKind)1);
    }
}
