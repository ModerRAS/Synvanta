using System.Text.Json.Nodes;
using MyGardenWorld.Rules.ActivityRewards;

namespace MyGardenWorld.Rules.Tests;

public sealed class YzCallDailyRulesTests
{
    private static readonly DateOnly Period = new(2026, 12, 27);
    private static readonly long NowMs = new DateTimeOffset(2026, 12, 27, 12, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
    private static readonly YzCallDailyPolicy Enabled = new(true);

    private static JsonObject Row(long tmpType, double bms, double ems, long? batchId = null)
    {
        var row = new JsonObject { ["tmpType"] = tmpType, ["bms"] = bms, ["ems"] = ems };
        if (batchId is { } id)
        {
            row["batchId"] = id;
        }

        return row;
    }

    private static JsonObject Sync(JsonObject map) => new() { ["actTot"] = new JsonObject { ["map"] = map } };

    private static JsonObject OneActive(long batchId = 11001) => Sync(new JsonObject
    {
        ["unrelated-batch-key"] = Row(5801, NowMs - 1000, NowMs + 1000, batchId),
        ["2"] = Row(9999, NowMs - 1000, NowMs + 1000, 2),
        ["3"] = Row(5801, NowMs - 2000, NowMs - 1, 3),
        ["4"] = Row(5801, NowMs + 1, NowMs + 2000, 4),
    });

    [Fact]
    public void Scan_finds_only_registered_5801_active_instances_and_uses_explicit_batchid_or_numeric_key()
    {
        var sync = Sync(new JsonObject
        {
            ["key-fallback"] = Row(5801, NowMs - 1000, NowMs + 1000, 11001),
            ["22002"] = Row(5801, NowMs, NowMs + 1000),
            ["3"] = Row(5801, NowMs - 500, NowMs - 1, 3),
            ["4"] = Row(5801, NowMs + 1, NowMs + 1000, 4),
            ["5"] = Row(1234, NowMs - 1000, NowMs + 1000, 5),
        });
        var scan = YzCallDailyPlanner.Scan(sync, NowMs);
        Assert.True(scan.MapKnown);
        Assert.Empty(scan.Reasons);
        Assert.Equal([11001L, 22002L], scan.Active.Select(static item => item.BatchId));

        Assert.False(YzCallDailyPlanner.Scan(new JsonObject(), NowMs).MapKnown);
        Assert.True(YzCallDailyPlanner.Scan(Sync(new JsonObject()), NowMs).MapKnown);
        Assert.Empty(YzCallDailyPlanner.Scan(Sync(new JsonObject()), NowMs).Active);

        var invalid = Sync(new JsonObject
        {
            ["bad-period"] = Row(5801, NowMs, NowMs - 1, 5),
            ["bad-id"] = Row(5801, NowMs - 100, NowMs + 100),
            ["string-id"] = new JsonObject { ["tmpType"] = "5801", ["bms"] = NowMs - 100, ["ems"] = NowMs + 100 },
        });
        var bad = YzCallDailyPlanner.Scan(invalid, NowMs);
        Assert.True(bad.MapKnown);
        Assert.Equal(["yzcall-instance-period-invalid", "yzcall-instance-batchid-invalid"], bad.Reasons);
        Assert.Empty(bad.Active);
    }

    [Fact]
    public void Planner_is_disabled_by_default_and_requires_trusted_period_and_time()
    {
        var sync = OneActive();
        foreach (var policy in new YzCallDailyPolicy?[] { null, YzCallDailyPolicy.Disabled, new(false) })
        {
            var decision = YzCallDailyPlanner.Plan(sync, NowMs, Period, YzCallAttemptState.NotAttempted, policy);
            Assert.Equal("disabled", decision.Phase);
            Assert.Equal("none", decision.Action);
            Assert.False(decision.CanPlanSingleRequest);
            Assert.Empty(decision.Requests);
        }

        Assert.Equal("preflight-blocked", YzCallDailyPlanner.Plan(sync, NowMs, trustedPeriod: null, YzCallAttemptState.NotAttempted, Enabled).Phase);
        Assert.Equal("yzcall-trusted-period-unknown", Assert.Single(YzCallDailyPlanner.Plan(sync, NowMs, null, YzCallAttemptState.NotAttempted, Enabled).Reasons));
        Assert.Equal("yzcall-trusted-time-invalid", Assert.Single(YzCallDailyPlanner.Plan(sync, 0, Period, YzCallAttemptState.NotAttempted, Enabled).Reasons));
    }

    [Fact]
    public void Planner_requires_unique_active_instance_clean_scan_and_definite_fresh_attempt_state()
    {
        var unknown = YzCallDailyPlanner.Plan(OneActive(), NowMs, Period, YzCallAttemptState.Unknown, Enabled);
        Assert.Equal("preflight-blocked", unknown.Phase);
        Assert.Equal("yzcall-attempt-state-unknown", Assert.Single(unknown.Reasons));
        Assert.Empty(unknown.Requests);

        var attempted = YzCallDailyPlanner.Plan(OneActive(), NowMs, Period, YzCallAttemptState.Attempted, Enabled);
        Assert.Equal("already-attempted", attempted.Phase);
        Assert.Equal("yzcall-already-attempted-today", Assert.Single(attempted.Reasons));
        Assert.Empty(attempted.Requests);

        var none = YzCallDailyPlanner.Plan(Sync(new JsonObject { ["a"] = Row(5801, NowMs - 2000, NowMs - 1, 8) }), NowMs, Period, YzCallAttemptState.NotAttempted, Enabled);
        Assert.Equal("no-active", none.Phase);
        Assert.Equal("yzcall-no-active-instance", Assert.Single(none.Reasons));

        var ambiguous = YzCallDailyPlanner.Plan(Sync(new JsonObject
        {
            ["1"] = Row(5801, NowMs - 100, NowMs + 100, 1),
            ["2"] = Row(5801, NowMs - 100, NowMs + 100, 2),
        }), NowMs, Period, YzCallAttemptState.NotAttempted, Enabled);
        Assert.Equal("ambiguous-active", ambiguous.Phase);
        Assert.Equal("yzcall-ambiguous-active", Assert.Single(ambiguous.Reasons));
        Assert.Empty(ambiguous.Requests);

        var invalidRow = YzCallDailyPlanner.Plan(Sync(new JsonObject
        {
            ["valid"] = Row(5801, NowMs - 100, NowMs + 100, 1),
            ["bad"] = Row(5801, NowMs, NowMs - 1, 2),
        }), NowMs, Period, YzCallAttemptState.NotAttempted, Enabled);
        Assert.Equal("preflight-blocked", invalidRow.Phase);
        Assert.Equal("yzcall-instance-period-invalid", Assert.Single(invalidRow.Reasons));

        var mapMissing = YzCallDailyPlanner.Plan(new JsonObject(), NowMs, Period, YzCallAttemptState.NotAttempted, Enabled);
        Assert.Equal("preflight-blocked", mapMissing.Phase);
        Assert.Equal("yzcall-activity-map-missing", Assert.Single(mapMissing.Reasons));
    }

    [Fact]
    public void Eligible_preflight_plans_only_one_daily_recv_batch_id_request()
    {
        var decision = YzCallDailyPlanner.Plan(OneActive(11001), NowMs, Period, YzCallAttemptState.NotAttempted, Enabled);
        Assert.True(decision.CanPlanSingleRequest);
        Assert.Equal("eligible", decision.Phase);
        Assert.Equal("dailyRecv", decision.Action);
        Assert.Equal("gs.actYzCall.dailyRecv", YzCallDailyPlanner.Interface);
        Assert.Equal(5801, YzCallDailyPlanner.TmpType);
        Assert.Equal(1, YzCallDailyPlanner.MaxRequestsPerPlanningCall);
        Assert.Equal(11001, decision.SelectedBatchId);
        Assert.Equal(NowMs - 1000d, decision.StartsAtUnixMs);
        Assert.Equal(NowMs + 1000d, decision.EndsAtUnixMs);
        Assert.Equal(Period, decision.TrustedPeriod);
        var request = Assert.Single(decision.Requests);
        Assert.Equal(11001, request.BatchId);
        Assert.Equal(typeof(YzCallDailyPlannedRequest), request.GetType());
    }
}
