using System.Text.Json.Nodes;
using MyGardenWorld.Rules.GardenWater;

namespace MyGardenWorld.Rules.Tests;

public sealed class WaterwheelReceiveEvidenceTests
{
    private static WaterwheelStaticConfig Config() => WaterwheelConfigReader.Create([JsonNode.Parse("""{"id":-1,"$bucketCreateCd":30,"$bucketExistMax":8,"$bucketGetMax":60,"$bucketWaterNum":[[7,3,2000],[7,4,2000],[7,5,2000],[7,6,2000],[7,7,2000]]}""")!.AsObject()]);
    private static WaterwheelServerStateRead Server(long count, params int[] videos) => new(true, null, new(count, videos));
    private static WaterAuthorityState Authority(long count, WaterAuthorityKind kind = WaterAuthorityKind.ServerAuthoritative) => new(kind, count, "$usrTot.data.bag.7", 1000);
    private static WaterwheelReceiveEvidence Evaluate(WaterwheelServerStateRead before, WaterwheelServerStateRead after, WaterAuthorityState beforeWater, WaterAuthorityState afterWater) =>
        WaterwheelReceiveEvidenceEvaluator.Evaluate(before, after, beforeWater, afterWater, Config());

    [Fact]
    public void Confirms_only_exact_single_claim_advance_with_authoritative_positive_water_delta_within_configured_maximum()
    {
        var confirmed = Evaluate(Server(2, 3, 7), Server(3, 3, 7), Authority(10), Authority(13));
        Assert.True(confirmed.Confirmed); Assert.Equal(WaterwheelReceiveEvidenceKind.Confirmed, confirmed.Kind); Assert.Null(confirmed.Reason);
        Assert.True(confirmed.StateAdvancedExactlyOne); Assert.True(confirmed.BothAuthoritiesUsable); Assert.Equal(1, confirmed.ClaimedCountDelta); Assert.Equal(3, confirmed.WaterDelta); Assert.False(confirmed.IsAbnormalWaterDelta);
        Assert.True(Evaluate(Server(0), Server(1), Authority(0), Authority(7)).Confirmed);
    }

    [Fact]
    public void Claim_advance_without_authoritative_water_increase_remains_pending_and_never_uses_client_arithmetic()
    {
        var same = Evaluate(Server(2), Server(3), Authority(10), Authority(10));
        Assert.False(same.Confirmed); Assert.Equal(WaterwheelReceiveEvidenceKind.PendingWaterSync, same.Kind); Assert.Equal("waterwheel-authoritative-water-not-increased", same.Reason); Assert.Equal(0, same.WaterDelta);
        var client = Evaluate(Server(2), Server(3), Authority(10), Authority(11, WaterAuthorityKind.ClientComputedFromServerBaseline));
        Assert.False(client.Confirmed); Assert.Equal(WaterwheelReceiveEvidenceKind.PendingWaterSync, client.Kind); Assert.Equal("waterwheel-after-authority-unusable", client.Reason); Assert.False(client.BothAuthoritiesUsable); Assert.Null(client.WaterDelta);
        Assert.Equal(WaterwheelReceiveEvidenceKind.PendingWaterSync, Evaluate(Server(2), Server(3), Authority(10), WaterAuthorityState.Invalidated).Kind);
        var beforeBad = Evaluate(Server(2), Server(3), WaterAuthorityState.Invalidated, Authority(11));
        Assert.Equal("waterwheel-before-authority-unusable", beforeBad.Reason); Assert.False(beforeBad.Confirmed); Assert.Null(beforeBad.WaterDelta);
        var decreased = Evaluate(Server(2), Server(3), Authority(10), Authority(9));
        Assert.Equal(WaterwheelReceiveEvidenceKind.PendingWaterSync, decreased.Kind); Assert.Equal(-1, decreased.WaterDelta); Assert.False(decreased.Confirmed);
    }

    [Fact]
    public void Water_increase_without_exact_claim_advance_does_not_confirm()
    {
        var unchanged = Evaluate(Server(2), Server(2), Authority(10), Authority(11));
        Assert.False(unchanged.Confirmed); Assert.Equal(WaterwheelReceiveEvidenceKind.WaterIncreasedWithoutClaimApplication, unchanged.Kind); Assert.False(unchanged.StateAdvancedExactlyOne); Assert.Equal(1, unchanged.WaterDelta);
        var jumped = Evaluate(Server(2), Server(4), Authority(10), Authority(13));
        Assert.False(jumped.Confirmed); Assert.Equal(WaterwheelReceiveEvidenceKind.WaterIncreasedWithoutClaimApplication, jumped.Kind); Assert.Equal(2, jumped.ClaimedCountDelta); Assert.Equal(3, jumped.WaterDelta);
        var appliedButJumpedNoWater = Evaluate(Server(2), Server(4), Authority(10), Authority(10));
        Assert.Equal(WaterwheelReceiveEvidenceKind.NotObserved, appliedButJumpedNoWater.Kind); Assert.Equal("waterwheel-claimed-count-jumped", appliedButJumpedNoWater.Reason);
        var regressed = Evaluate(Server(60), Server(0), Authority(10), Authority(10));
        Assert.Equal(WaterwheelReceiveEvidenceKind.NotObserved, regressed.Kind); Assert.Equal("waterwheel-claimed-count-regressed-or-reset", regressed.Reason); Assert.Equal(-60, regressed.ClaimedCountDelta);
        var nothing = Evaluate(Server(2), Server(2), Authority(10), Authority(10));
        Assert.Equal(WaterwheelReceiveEvidenceKind.NotObserved, nothing.Kind); Assert.Equal("waterwheel-state-unchanged", nothing.Reason);
    }

    [Fact]
    public void Authoritative_water_delta_above_configured_maximum_is_abnormal_collateral_even_if_claim_advanced()
    {
        var tooMuch = Evaluate(Server(2), Server(3), Authority(10), Authority(18));
        Assert.False(tooMuch.Confirmed); Assert.Equal(WaterwheelReceiveEvidenceKind.OutOfRangeWaterDelta, tooMuch.Kind);
        Assert.True(tooMuch.IsAbnormalWaterDelta); Assert.Equal(8, tooMuch.WaterDelta); Assert.True(tooMuch.StateAdvancedExactlyOne); Assert.Equal(1, tooMuch.ClaimedCountDelta);
        var withoutState = Evaluate(Server(2), Server(2), Authority(10), Authority(18));
        Assert.Equal(WaterwheelReceiveEvidenceKind.OutOfRangeWaterDelta, withoutState.Kind); Assert.False(withoutState.StateAdvancedExactlyOne); Assert.True(withoutState.IsAbnormalWaterDelta);
        Assert.False(Evaluate(Server(2), Server(3), Authority(10), Authority(18, WaterAuthorityKind.ClientComputedFromServerBaseline)).IsAbnormalWaterDelta);
    }

    [Fact]
    public void Invalid_config_or_unavailable_server_state_returns_unavailable_without_claiming_evidence()
    {
        var badConfig = WaterwheelReceiveEvidenceEvaluator.Evaluate(Server(2), Server(3), Authority(10), Authority(13), WaterwheelStaticConfig.Invalid("x"));
        Assert.Equal(WaterwheelReceiveEvidenceKind.Unavailable, badConfig.Kind); Assert.Equal("waterwheel-config-unavailable", badConfig.Reason); Assert.False(badConfig.Confirmed);
        var badBefore = WaterwheelReceiveEvidenceEvaluator.Evaluate(null, Server(3), Authority(10), Authority(13), Config());
        Assert.Equal(WaterwheelReceiveEvidenceKind.Unavailable, badBefore.Kind); Assert.Equal("waterwheel-server-state-unavailable", badBefore.Reason); Assert.Null(badBefore.WaterDelta);
        var unknownAfter = WaterwheelReceiveEvidenceEvaluator.Evaluate(Server(2), WaterwheelServerStateRead.Unknown("x"), Authority(10), Authority(13), Config());
        Assert.Equal(WaterwheelReceiveEvidenceKind.Unavailable, unknownAfter.Kind); Assert.False(unknownAfter.Confirmed);
    }
}
