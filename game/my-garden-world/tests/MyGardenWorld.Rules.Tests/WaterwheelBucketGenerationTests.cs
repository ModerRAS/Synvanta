using System.Globalization;
using System.Text.Json.Nodes;
using MyGardenWorld.Rules.GardenWater;

namespace MyGardenWorld.Rules.Tests;

public sealed class WaterwheelBucketGenerationTests
{
    private static readonly TimeZoneInfo Utc8 = TimeZoneInfo.CreateCustomTimeZone("wheel-gen-utc8", TimeSpan.FromHours(8), "UTC+8", "UTC+8");
    private static long Unix(string iso) => DateTimeOffset.Parse(iso, CultureInfo.InvariantCulture).ToUnixTimeMilliseconds();
    private static readonly long T0 = Unix("2026-12-31T03:30:00Z");
    private static WaterwheelStaticConfig Config() => WaterwheelConfigReader.Create([JsonNode.Parse("""{"id":-1,"$bucketCreateCd":30,"$bucketExistMax":8,"$bucketGetMax":60,"$bucketWaterNum":[[7,3,2000],[7,7,2000]]}""")!.AsObject()]);
    private static WaterwheelBucketGenerationPlan Plan(WaterwheelBucketGenerationState? previous, long remaining, long now, WaterwheelStaticConfig? config = null) =>
        WaterwheelBucketGenerationRules.Plan(previous, remaining, config ?? Config(), now, Utc8);

    [Fact]
    public void Initial_plan_waits_full_cadence_and_advances_last_observation_without_claiming()
    {
        var initial = Plan(null, 60, T0);
        Assert.True(initial.Valid); Assert.True(initial.Changed); Assert.Null(initial.Reason); Assert.False(initial.ClockRolledBack);
        Assert.Equal(0, initial.GeneratedBucketCount); Assert.Equal(8, initial.StorageCapacity);
        Assert.Equal(new WaterwheelBucketGenerationState("2026-12-31", 0, T0 + 30000, T0), initial.State);
        var early = Plan(initial.State, 60, T0 + 29999);
        Assert.True(early.Valid); Assert.True(early.Changed); Assert.Equal(0, early.GeneratedBucketCount);
        Assert.Equal(0, early.State!.StoredBucketCount); Assert.Equal(T0 + 30000, early.State.NextGenerationAtUnixMs); Assert.Equal(T0 + 29999, early.State.LastObservedAtUnixMs);
    }

    [Fact]
    public void Due_boundary_generates_one_and_long_gap_accrues_without_double_counting_within_capacity()
    {
        var initial = Plan(null, 60, T0);
        var one = Plan(initial.State, 60, T0 + 30000);
        Assert.True(one.Valid); Assert.Equal(1, one.GeneratedBucketCount);
        Assert.Equal(new WaterwheelBucketGenerationState("2026-12-31", 1, T0 + 60000, T0 + 30000), one.State);
        var sameInstant = Plan(initial.State, 60, T0 + 30000);
        Assert.Equal(one.State, sameInstant.State); Assert.Equal(1, sameInstant.GeneratedBucketCount);
        var gap = Plan(initial.State, 60, T0 + 105000);
        Assert.True(gap.Valid); Assert.Equal(3, gap.GeneratedBucketCount);
        Assert.Equal(new WaterwheelBucketGenerationState("2026-12-31", 3, T0 + 120000, T0 + 105000), gap.State);
        var capped = Plan(initial.State, 2, T0 + 105000);
        Assert.True(capped.Valid); Assert.Equal(2, capped.StorageCapacity); Assert.Equal(2, capped.GeneratedBucketCount);
        Assert.Equal(2, capped.State!.StoredBucketCount); Assert.Null(capped.State.NextGenerationAtUnixMs);
        var full = Plan(capped.State, 2, T0 + 500000);
        Assert.True(full.Valid); Assert.Equal(0, full.GeneratedBucketCount); Assert.Equal(capped.State.StoredBucketCount, full.State!.StoredBucketCount); Assert.Null(full.State.NextGenerationAtUnixMs);
    }

    [Fact]
    public void Filling_existing_capacity_and_later_expanding_quota_restarts_a_future_schedule()
    {
        var initial = Plan(null, 2, T0);
        var one = Plan(initial.State, 2, T0 + 30000);
        var two = Plan(one.State, 2, T0 + 60000);
        Assert.Equal(2, two.State!.StoredBucketCount); Assert.Null(two.State.NextGenerationAtUnixMs);
        var expanded = Plan(two.State, 5, T0 + 90000);
        Assert.True(expanded.Valid); Assert.Equal(5, expanded.StorageCapacity); Assert.Equal(0, expanded.GeneratedBucketCount);
        Assert.Equal(2, expanded.State!.StoredBucketCount); Assert.Equal(T0 + 120000, expanded.State.NextGenerationAtUnixMs); Assert.Equal(T0 + 90000, expanded.State.LastObservedAtUnixMs);
        var trimmed = Plan(two.State, 1, T0 + 90000);
        Assert.True(trimmed.Valid); Assert.Equal(1, trimmed.StorageCapacity); Assert.Equal(1, trimmed.State!.StoredBucketCount); Assert.Null(trimmed.State.NextGenerationAtUnixMs);
    }

    [Fact]
    public void Day_rollover_uses_injected_timezone_and_resets_local_stored_and_claim_quota_schedule()
    {
        var lateLocal = Unix("2026-12-31T15:00:00Z");
        var nextLocal = Unix("2026-12-31T16:00:01Z");
        var initial = Plan(null, 60, lateLocal);
        Assert.Equal("2026-12-31", initial.State!.DayKey);
        var filled = Plan(initial.State, 60, lateLocal + 120000);
        Assert.Equal(4, filled.State!.StoredBucketCount);
        var nextDay = Plan(filled.State, 60, nextLocal);
        Assert.True(nextDay.Valid); Assert.True(nextDay.Changed); Assert.Equal(0, nextDay.GeneratedBucketCount);
        Assert.Equal(new WaterwheelBucketGenerationState("2027-01-01", 0, nextLocal + 30000, nextLocal), nextDay.State);
        Assert.True(WaterwheelBucketFailureRules.TryDayKey(lateLocal, TimeZoneInfo.Utc, out var utcStillOld));
        Assert.Equal("2026-12-31", utcStillOld);
        var sameInstantUtc = WaterwheelBucketGenerationRules.Plan(initial.State, 60, Config(), nextLocal, TimeZoneInfo.Utc);
        Assert.Equal("2026-12-31", sameInstantUtc.State!.DayKey);
    }

    [Fact]
    public void Rollback_never_regenerates_trims_or_rewrites_previous_state()
    {
        var initial = Plan(null, 60, T0);
        var grown = Plan(initial.State, 60, T0 + 105000);
        var rolled = Plan(grown.State, 1, T0 + 60000);
        Assert.True(rolled.Valid); Assert.False(rolled.Changed); Assert.Equal("waterwheel-clock-rollback", rolled.Reason);
        Assert.True(rolled.ClockRolledBack); Assert.Equal(0, rolled.GeneratedBucketCount); Assert.Same(grown.State, rolled.State);
        Assert.Equal(1, rolled.StorageCapacity);
    }

    [Fact]
    public void Invalid_config_remaining_clock_or_previous_state_fails_closed_without_state()
    {
        void Invalid(WaterwheelBucketGenerationPlan plan, string reason)
        {
            Assert.False(plan.Valid); Assert.False(plan.Changed); Assert.Equal(reason, plan.Reason); Assert.Null(plan.State); Assert.Equal(0, plan.GeneratedBucketCount);
        }
        Invalid(Plan(null, 60, T0, WaterwheelStaticConfig.Invalid("x")), "waterwheel-config-unavailable");
        Invalid(Plan(null, -1, T0), "waterwheel-remaining-invalid");
        Invalid(Plan(null, 61, T0), "waterwheel-remaining-invalid");
        Invalid(WaterwheelBucketGenerationRules.Plan(null, 60, Config(), 0, Utc8), "waterwheel-clock-invalid");
        Invalid(Plan(new WaterwheelBucketGenerationState("bad", 0, null, T0), 60, T0 + 1), "waterwheel-generation-state-invalid");
        Invalid(Plan(new WaterwheelBucketGenerationState("2026-12-31", -1, null, T0), 60, T0 + 1), "waterwheel-generation-state-invalid");
        Invalid(Plan(new WaterwheelBucketGenerationState("2026-12-31", 0, T0, T0), 60, T0 + 1), "waterwheel-generation-state-invalid");
    }
}
