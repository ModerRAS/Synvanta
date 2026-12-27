using System.Globalization;
using System.Text.Json.Nodes;
using MyGardenWorld.Rules.GardenWater;

namespace MyGardenWorld.Rules.Tests;

public sealed class WaterAuthorityTrustTests
{
    private static readonly long Now = 1_700_000_000_000L;
    private static WaterDropAuthorityReport Known(long count = 15) => new(true, count, "$usrTot.data.bag[7]", null);
    private static WaterAuthorityState Authoritative() => WaterAuthorityState.FromServerSnapshot(Known(), Now);

    [Fact]
    public void Only_known_server_snapshot_becomes_authoritative_and_unknown_is_invalidated()
    {
        var state = Authoritative();
        Assert.Equal(WaterAuthorityKind.ServerAuthoritative, state.Kind);
        Assert.Equal(15, state.Count);
        Assert.Equal("$usrTot.data.bag[7]", state.SourcePath);
        Assert.Equal(Now, state.ObservedAtUnixMs);
        Assert.True(state.CanAuthorizeSpend);
        Assert.True(state.CanConfirmReceipt);

        Assert.Same(WaterAuthorityState.Invalidated, WaterAuthorityState.FromServerSnapshot(new(false, null, null, "x"), Now));
        Assert.Same(WaterAuthorityState.Invalidated, WaterAuthorityState.FromServerSnapshot(Known(), 0));
    }

    [Fact]
    public void Client_arithmetic_on_server_baseline_is_never_authoritative_and_cannot_chain_or_underflow()
    {
        var computed = Authoritative().ComputeClientFromServerBaseline(5, Now + 1);
        Assert.Equal(WaterAuthorityKind.ClientComputedFromServerBaseline, computed.Kind);
        Assert.Equal(20, computed.Count);
        Assert.Equal(Now + 1, computed.ObservedAtUnixMs);
        Assert.False(computed.CanAuthorizeSpend);
        Assert.False(computed.CanConfirmReceipt);
        Assert.Same(WaterAuthorityState.Invalidated, computed.ComputeClientFromServerBaseline(1, Now + 2));
        Assert.Same(WaterAuthorityState.Invalidated, Authoritative().ComputeClientFromServerBaseline(-16, Now + 1));
        Assert.Equal(10, Authoritative().ComputeClientFromServerBaseline(-5, Now + 1).Count);
        Assert.Same(WaterAuthorityState.Invalidated, Authoritative().ComputeClientFromServerBaseline(1, 0));
        Assert.Same(WaterAuthorityState.Invalidated, WaterAuthorityState.Invalidated.ComputeClientFromServerBaseline(1, Now));
    }

    [Fact]
    public void Water_source_delta_invalidates_old_authority_immutably_and_only_authoritative_value_enters_free_water_gate()
    {
        var authority = Authoritative();
        var invalidated = authority.AfterWaterSourceDelta();
        Assert.Same(WaterAuthorityState.Invalidated, invalidated);
        Assert.Equal(15, authority.Count);
        Assert.True(authority.CanAuthorizeSpend);
        var computed = authority.ComputeClientFromServerBaseline(-1, Now + 1);

        var tz = TimeZoneInfo.CreateCustomTimeZone("test-utc8", TimeSpan.FromHours(8), "UTC+8", "UTC+8");
        var nowMs = DateTimeOffset.Parse("2026-12-28T04:00:00Z", CultureInfo.InvariantCulture).ToUnixTimeMilliseconds();
        var sync = new JsonObject { ["freeWater"] = new JsonObject { ["rTime"] = "2026-12-27T12:00:00+08:00", ["recvIdx"] = new JsonArray() } };
        var allowed = FreeWaterEligibilityPlanner.PlanWithAuthority(sync, null, true, authority, 16, nowMs, tz);
        Assert.Equal(FreeWaterEligibilityPlanner.PhaseReady, allowed.Phase);
        Assert.Equal(0, allowed.PlannedRequest!.Idx);
        Assert.Equal("free-water-authority-unknown", FreeWaterEligibilityPlanner.PlanWithAuthority(sync, null, true, computed, 16, nowMs, tz).Reason);
        Assert.Equal("free-water-authority-unknown", FreeWaterEligibilityPlanner.PlanWithAuthority(sync, null, true, invalidated, 16, nowMs, tz).Reason);
        Assert.Equal("free-water-authority-unknown", FreeWaterEligibilityPlanner.PlanWithAuthority(sync, null, true, null, 16, nowMs, tz).Reason);
    }
}
