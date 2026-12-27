using System.Globalization;
using System.Text.Json.Nodes;
using MyGardenWorld.Rules.GardenWater;

namespace MyGardenWorld.Rules.Tests;

public sealed class FreeWaterReceiptVerifierTests
{
    private static readonly TimeZoneInfo Utc8 = TimeZoneInfo.CreateCustomTimeZone("test-utc8", TimeSpan.FromHours(8), "UTC+8", "UTC+8");
    private static readonly long Noon = DateTimeOffset.Parse("2026-12-28T04:00:00Z", CultureInfo.InvariantCulture).ToUnixTimeMilliseconds();
    private static JsonObject Sync(string rTime, params int[] idx) => new()
    {
        ["freeWater"] = new JsonObject { ["rTime"] = rTime, ["recvIdx"] = new JsonArray(idx.Select(static i => JsonValue.Create(i)).ToArray()) },
    };
    private static FreeWaterEligibilityReport Baseline() => FreeWaterEligibilityPlanner.PlanWithAuthority(
        Sync("2026-12-27T12:00:00+08:00"), null, true,
        WaterAuthorityState.FromServerSnapshot(new(true, 15, "source", null), Noon), 16, Noon, Utc8);
    private static WaterAuthorityState Server(long count) => WaterAuthorityState.FromServerSnapshot(new(true, count, "source", null), Noon + 1);
    private static FreeWaterReceiptReport Verify(JsonNode? afterSync, WaterAuthorityState? afterAuthority, long? before = 15) =>
        FreeWaterReceiptVerifier.Verify(Baseline(), before ?? 15, afterSync, afterAuthority, Noon + 1000, Utc8);

    [Fact]
    public void Confirms_only_with_server_balance_increase_or_server_recv_idx_for_planned_slot()
    {
        var balanceOnly = Verify(Sync("2026-12-27T12:00:00+08:00"), Server(16));
        Assert.True(balanceOnly.Confirmed);
        Assert.Equal(FreeWaterReceiptVerifier.ReasonBalanceIncrease, balanceOnly.Reason);
        Assert.True(balanceOnly.ServerBalanceIncreaseObserved);
        Assert.False(balanceOnly.ReceivedIndexObserved);
        Assert.Equal(16, balanceOnly.AfterServerBalance);

        var indexOnly = Verify(Sync("2026-12-28T00:00:00+08:00", 0), null);
        Assert.True(indexOnly.Confirmed);
        Assert.Equal(FreeWaterReceiptVerifier.ReasonReceivedIndex, indexOnly.Reason);
        Assert.False(indexOnly.ServerBalanceIncreaseObserved);
        Assert.True(indexOnly.ReceivedIndexObserved);

        var both = Verify(Sync("2026-12-28T00:00:00+08:00", 0, 1), Server(20));
        Assert.True(both.Confirmed);
        Assert.Equal(FreeWaterReceiptVerifier.ReasonBoth, both.Reason);
        Assert.Equal(20, both.AfterServerBalance);
    }

    [Fact]
    public void Client_computed_water_and_same_balance_or_other_day_or_slot_never_confirm()
    {
        var baseline = WaterAuthorityState.FromServerSnapshot(new(true, 15, "source", null), Noon);
        var clientComputed = baseline.ComputeClientFromServerBaseline(1, Noon + 1);
        var computedOnly = Verify(Sync("2026-12-27T12:00:00+08:00"), clientComputed);
        Assert.False(computedOnly.Confirmed);
        Assert.Equal(FreeWaterReceiptVerifier.ReasonMissing, computedOnly.Reason);
        Assert.Null(computedOnly.AfterServerBalance);

        Assert.False(Verify(Sync("2026-12-27T12:00:00+08:00"), Server(15)).Confirmed);
        Assert.False(Verify(Sync("2026-12-28T00:00:00+08:00", 1), Server(15)).Confirmed);
        Assert.False(Verify(Sync("2026-12-27T23:59:59+08:00", 0), Server(15)).Confirmed);
        Assert.False(Verify(Sync("2026-12-28T00:00:00+08:00", -1), null).Confirmed);
        Assert.False(Verify(null, null).Confirmed);
    }

    [Fact]
    public void Invalid_baseline_or_negative_before_count_is_rejected_and_acknowledgement_is_not_even_an_input()
    {
        var disabled = FreeWaterEligibilityPlanner.Plan(Sync("2026-12-27T12:00:00+08:00"), null, false, 15, 16, Noon, Utc8);
        Assert.Equal(FreeWaterReceiptVerifier.ReasonInvalidBaseline,
            FreeWaterReceiptVerifier.Verify(disabled, 15, Sync("2026-12-28T00:00:00+08:00", 0), null, Noon, Utc8).Reason);
        Assert.Equal(FreeWaterReceiptVerifier.ReasonInvalidBaseline, Verify(Sync("2026-12-28T00:00:00+08:00", 0), null, -1).Reason);
        var unchanged = Verify(Sync("2026-12-27T12:00:00+08:00"), Server(15));
        Assert.False(unchanged.Confirmed);
        Assert.Equal(FreeWaterReceiptVerifier.ReasonMissing, unchanged.Reason);
    }
}
