using System.Globalization;
using System.Text.Json.Nodes;
using MyGardenWorld.Rules.GardenWater;

namespace MyGardenWorld.Rules.Tests;

public sealed class WaterwheelPreflightTests
{
    private static readonly TimeZoneInfo Utc8 = TimeZoneInfo.CreateCustomTimeZone("wheel-pre-utc8", TimeSpan.FromHours(8), "UTC+8", "UTC+8");
    private static readonly long T0 = DateTimeOffset.Parse("2026-12-31T03:30:00Z", CultureInfo.InvariantCulture).ToUnixTimeMilliseconds();
    private static WaterwheelStaticConfig Config() => WaterwheelConfigReader.Create([JsonNode.Parse("""{"id":-1,"$bucketCreateCd":30,"$bucketExistMax":8,"$bucketGetMax":60,"$bucketWaterNum":[[7,3,2000],[7,7,2000]]}""")!.AsObject()]);
    private static JsonObject Sync(long count = 2, params int[] videos) => new JsonObject { ["waterwheel"] = new JsonObject { ["count"] = count, ["advList"] = new JsonArray(videos.Select(static i => (JsonNode?)JsonValue.Create(i)).ToArray()) } };
    private static WaterwheelBucketGenerationState InitialLocal() => WaterwheelBucketGenerationRules.Plan(null, 60, Config(), T0, Utc8).State!;
    private static WaterAuthorityState LowWater(long count = 10) => new(WaterAuthorityKind.ServerAuthoritative, count, "$usrTot.data.bag.7", 1000);
    private static readonly WaterwheelPreflightPolicy OptIn = new(true, 16, true);
    private static WaterwheelPreflightReport Plan(JsonNode? sync = null, WaterwheelPreflightPolicy? policy = null, WaterAuthorityState? authority = null,
        WaterwheelBucketGenerationState? local = null, WaterwheelBucketFailureState? failure = null, long? now = null, WaterwheelStaticConfig? config = null, int attempts = 0) =>
        WaterwheelPreflightPlanner.Plan(sync ?? Sync(), local ?? InitialLocal(), config ?? Config(), authority ?? LowWater(), failure, policy ?? OptIn, now ?? T0 + 30000, Utc8, attempts);

    [Fact]
    public void Disabled_is_first_and_produces_no_server_projection_or_request()
    {
        var report = Plan(policy: new WaterwheelPreflightPolicy());
        Assert.False(report.Ready); Assert.Equal(WaterwheelPreflightReport.PhaseBlocked, report.Phase); Assert.Equal("waterwheel-disabled", report.Reason);
        Assert.True(report.PreflightOnly); Assert.False(report.WritesSupported); Assert.Null(report.ServerState); Assert.Null(report.NextLocalState); Assert.Null(report.PlannedRequest);
    }

    [Fact]
    public void Ready_requires_opt_in_local_estimate_low_authoritative_water_and_yields_only_one_recv_hint()
    {
        var report = Plan();
        Assert.True(report.Ready); Assert.Null(report.Reason); Assert.Equal(WaterwheelPreflightReport.PhaseReady, report.Phase);
        Assert.True(report.PreflightOnly); Assert.False(report.WritesSupported);
        Assert.Equal(3, report.CandidateBucketNo); Assert.False(report.CandidateIsVideo);
        Assert.Equal(new WaterwheelPlannedRequest("gs.waterwheel.recv", 3), report.PlannedRequest);
        Assert.Equal(1, report.NextLocalState!.StoredBucketCount); Assert.Equal(T0 + 60000, report.NextLocalState.NextGenerationAtUnixMs);
        var lowerBoundary = Plan(authority: LowWater(15));
        Assert.True(lowerBoundary.Ready);
        var sufficient = Plan(authority: LowWater(16));
        Assert.Equal("waterwheel-water-sufficient", sufficient.Reason); Assert.Null(sufficient.PlannedRequest);
    }

    [Fact]
    public void Missing_authority_or_client_computed_authority_blocks_and_threshold_is_strict_less_than()
    {
        var noAuthority = WaterwheelPreflightPlanner.Plan(Sync(), InitialLocal(), Config(), null, null, OptIn, T0 + 30000, Utc8);
        Assert.Equal("waterwheel-authority-unavailable", noAuthority.Reason); Assert.Null(noAuthority.PlannedRequest);
        var client = Plan(authority: new WaterAuthorityState(WaterAuthorityKind.ClientComputedFromServerBaseline, 1, "$usrTot", 1000));
        Assert.Equal("waterwheel-authority-unavailable", client.Reason); Assert.False(client.Ready);
        var disabledOrdinary = Plan(policy: new WaterwheelPreflightPolicy(true, 16, false));
        Assert.Equal("waterwheel-ordinary-receive-not-enabled", disabledOrdinary.Reason); Assert.Null(disabledOrdinary.PlannedRequest);
        var badThreshold = Plan(policy: new WaterwheelPreflightPolicy(true, -1, true));
        Assert.Equal("waterwheel-policy-threshold-invalid", badThreshold.Reason); Assert.Null(badThreshold.ServerState);
    }

    [Fact]
    public void Video_candidate_is_always_blocked_because_skip_is_not_implemented_and_never_falls_back_to_recv()
    {
        var report = Plan(sync: Sync(2, 3));
        Assert.False(report.Ready); Assert.Equal("waterwheel-video-bucket-skip-not-implemented", report.Reason);
        Assert.Equal(3, report.CandidateBucketNo); Assert.True(report.CandidateIsVideo); Assert.Null(report.PlannedRequest);
        Assert.Equal(1, report.NextLocalState!.StoredBucketCount);
        var nextNormal = Plan(sync: Sync(2, 7), now: T0 + 30000);
        Assert.True(nextNormal.Ready); Assert.Equal(3, nextNormal.PlannedRequest!.BucketNo);
    }

    [Fact]
    public void Failure_backoff_and_quota_or_local_absence_block_without_creating_a_request()
    {
        var pending = new WaterwheelBucketFailureState("2026-12-31", 3, 1, T0 + 60000);
        var blocked = Plan(failure: pending, now: T0 + 30000);
        Assert.Equal("waterwheel-receive-backoff-active", blocked.Reason); Assert.Null(blocked.PlannedRequest); Assert.Equal(1, blocked.NextLocalState!.StoredBucketCount);
        var expired = Plan(failure: pending, now: T0 + 60000);
        Assert.True(expired.Ready); Assert.Equal(2, expired.NextLocalState!.StoredBucketCount);
        var exhausted = new WaterwheelBucketFailureState("2026-12-31", 3, 3, null);
        Assert.Equal("waterwheel-receive-backoff-active", Plan(failure: exhausted, now: T0 + 90000).Reason);
        var malformed = Plan(failure: new WaterwheelBucketFailureState("bad", 3, 1, T0 + 60000));
        Assert.Equal("waterwheel-failure-state-invalid", malformed.Reason); Assert.Null(malformed.PlannedRequest);
        var noLocal = Plan(local: null, now: T0);
        Assert.Equal("waterwheel-no-locally-estimated-bucket", noLocal.Reason); Assert.Null(noLocal.PlannedRequest); Assert.Equal(0, noLocal.NextLocalState!.StoredBucketCount);
        var quota = Plan(sync: Sync(60));
        Assert.Equal("waterwheel-daily-claim-quota-exhausted", quota.Reason); Assert.Null(quota.PlannedRequest); Assert.Equal(0, quota.Quota!.RemainingClaimCount);
    }

    [Fact]
    public void Opt_in_midnight_flush_bypasses_only_water_sufficiency_for_ordinary_authoritative_candidate()
    {
        var late = T0 + 41_400_000;
        var policy = new WaterwheelPreflightPolicy(true, 16, true, AllowOrdinaryMidnightFlush: true);
        var ready = Plan(policy: policy, authority: LowWater(100), now: late);
        Assert.True(ready.Ready); Assert.Equal("gs.waterwheel.recv", ready.PlannedRequest!.Interface); Assert.False(ready.WritesSupported);
        Assert.True(ready.FlushWindow!.Valid); Assert.True(ready.FlushWindow.Active); Assert.Equal(3_600_000, ready.FlushWindow.MillisecondsUntilReset);
        var earlier = Plan(policy: policy, authority: LowWater(100), now: T0 + 37_800_000);
        Assert.False(earlier.Ready); Assert.Equal("waterwheel-water-sufficient", earlier.Reason); Assert.False(earlier.FlushWindow!.Active); Assert.Null(earlier.PlannedRequest);
        var lowOutside = Plan(policy: policy, authority: LowWater(10), now: T0 + 37_800_000);
        Assert.True(lowOutside.Ready); Assert.False(lowOutside.FlushWindow!.Active); Assert.NotNull(lowOutside.PlannedRequest);
        var beforeWindow = Plan(policy: policy, authority: LowWater(100), now: T0 + 39_600_000 - 1);
        Assert.Equal("waterwheel-water-sufficient", beforeWindow.Reason); Assert.False(beforeWindow.FlushWindow!.Active);
        var atWindow = Plan(policy: policy, authority: LowWater(100), now: T0 + 39_600_000);
        Assert.True(atWindow.Ready); Assert.True(atWindow.FlushWindow!.Active); Assert.Equal(5_400_000, atWindow.FlushWindow.MillisecondsUntilReset);
    }

    [Fact]
    public void Midnight_flush_never_enables_video_ordinary_switch_missing_authority_or_invalid_window()
    {
        var late = T0 + 41_400_000;
        var flush = new WaterwheelPreflightPolicy(true, 16, true, AllowOrdinaryMidnightFlush: true);
        var video = Plan(sync: Sync(2, 3), policy: flush, authority: LowWater(100), now: late);
        Assert.Equal("waterwheel-video-bucket-skip-not-implemented", video.Reason); Assert.Null(video.PlannedRequest); Assert.Null(video.FlushWindow);
        var noOrdinary = Plan(policy: new WaterwheelPreflightPolicy(true, 16, false, true), authority: LowWater(10), now: late);
        Assert.Equal("waterwheel-ordinary-receive-not-enabled", noOrdinary.Reason); Assert.Null(noOrdinary.PlannedRequest);
        var noAuthority = WaterwheelPreflightPlanner.Plan(Sync(), InitialLocal(), Config(), null, null, flush, late, Utc8);
        Assert.Equal("waterwheel-authority-unavailable", noAuthority.Reason); Assert.Null(noAuthority.PlannedRequest); Assert.Null(noAuthority.FlushWindow);
        var badWindow = Plan(policy: new WaterwheelPreflightPolicy(true, 16, true, true, -1), now: late);
        Assert.Equal("waterwheel-flush-window-invalid", badWindow.Reason); Assert.False(badWindow.FlushWindow!.Valid); Assert.Null(badWindow.PlannedRequest);
        var ignoredWhenOff = Plan(policy: new WaterwheelPreflightPolicy(true, 16, true, false, -1));
        Assert.True(ignoredWhenOff.Ready); Assert.Null(ignoredWhenOff.FlushWindow);
        var disabledFlush = Plan(policy: new WaterwheelPreflightPolicy(true, 16, true, true, 0), authority: LowWater(100), now: late);
        Assert.Equal("waterwheel-water-sufficient", disabledFlush.Reason); Assert.False(disabledFlush.FlushWindow!.Active); Assert.Equal("waterwheel-flush-disabled", disabledFlush.FlushWindow.Reason);
    }

    [Fact]
    public void Per_cycle_attempt_budget_counts_conservatively_and_midnight_opt_in_raises_it_to_configured_minimum()
    {
        var normal = new WaterwheelPreflightPolicy(true, 16, true);
        Assert.True(Plan(policy: normal, attempts: 7).Ready);
        var full = Plan(policy: normal, attempts: 8);
        Assert.False(full.Ready); Assert.Equal("waterwheel-cycle-receive-limit-reached", full.Reason); Assert.Null(full.PlannedRequest);
        var late = T0 + 41_400_000;
        var flush = new WaterwheelPreflightPolicy(true, 16, true, true);
        Assert.True(Plan(policy: flush, authority: LowWater(100), now: late, attempts: 8).Ready);
        Assert.True(Plan(policy: flush, authority: LowWater(100), now: late, attempts: 59).Ready);
        Assert.Equal("waterwheel-cycle-receive-limit-reached", Plan(policy: flush, authority: LowWater(100), now: late, attempts: 60).Reason);
        Assert.Equal("waterwheel-cycle-receive-limit-reached", Plan(policy: flush, now: late - 3_600_000, attempts: 8).Reason);
        var outsideFlush = Plan(policy: flush, authority: LowWater(100), now: T0 + 37_800_000, attempts: 59);
        Assert.Equal("waterwheel-water-sufficient", outsideFlush.Reason);
        var custom = new WaterwheelPreflightPolicy(true, 16, true, true, 90, 3, 5);
        Assert.True(Plan(policy: custom, authority: LowWater(100), now: late, attempts: 4).Ready);
        Assert.Equal("waterwheel-cycle-receive-limit-reached", Plan(policy: custom, authority: LowWater(100), now: late, attempts: 5).Reason);
        Assert.True(Plan(policy: custom, attempts: 2).Ready);
        Assert.Equal("waterwheel-cycle-receive-limit-reached", Plan(policy: custom, attempts: 3).Reason);
        Assert.Equal("waterwheel-policy-cycle-budget-invalid", Plan(policy: normal, attempts: -1).Reason);
        Assert.Equal("waterwheel-policy-cycle-budget-invalid", Plan(policy: new WaterwheelPreflightPolicy(true, 16, true, false, 90, 0, 60)).Reason);
        Assert.Equal("waterwheel-policy-cycle-budget-invalid", Plan(policy: new WaterwheelPreflightPolicy(true, 16, true, false, 90, 8, 0)).Reason);
    }

    [Fact]
    public void Invalid_config_or_unavailable_server_state_blocks_before_generation_and_never_fabricates_request()
    {
        var badConfig = Plan(config: WaterwheelStaticConfig.Invalid("x"));
        Assert.Equal("waterwheel-config-unavailable", badConfig.Reason); Assert.Null(badConfig.ServerState); Assert.Null(badConfig.NextLocalState);
        var missing = Plan(sync: new JsonObject());
        Assert.Equal("waterwheel-server-state-unavailable", missing.Reason); Assert.Null(missing.Quota); Assert.Null(missing.NextLocalState); Assert.Null(missing.PlannedRequest);
        var conflict = Plan(sync: JsonNode.Parse("""{"waterwheel":{"count":2,"advList":[]},"waterwheelTot":{"waterwheel":{"count":3,"advList":[]}}}"""));
        Assert.Equal("waterwheel-server-state-unavailable", conflict.Reason); Assert.False(conflict.ServerState!.Known);
        var badClock = Plan(now: 0);
        Assert.Equal("waterwheel-clock-invalid", badClock.Reason); Assert.Null(badClock.NextLocalState); Assert.False(badClock.Ready);
    }
}
