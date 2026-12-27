using System.Text.Json.Nodes;
using MyGardenWorld.Rules.DailyTasks;

namespace MyGardenWorld.Rules.Tests;

public sealed class DailyTaskClaimTests
{
    private static readonly DateOnly Day = new(2026, 12, 27);
    private static readonly long NoonMs = new DateTimeOffset(2026, 12, 27, 12, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
    private static readonly DailyTaskClaimPolicy Enabled = new(AllowTaskClaim: true);

    private static JsonArray Rewards(long item = 2, double count = 10) =>
        new(new JsonArray(JsonValue.Create(item), JsonValue.Create(count)));

    private static DailyTaskStaticConfig Config() => DailyTaskStaticConfigReader.Create([
        new JsonObject
        {
            ["id"] = -1,
            ["$refreshTime"] = new JsonArray(JsonValue.Create(0)),
            ["$boxes"] = new JsonArray(new JsonArray(JsonValue.Create(30), JsonValue.Create(951))),
        },
        new JsonObject { ["id"] = 40001, ["type"] = 4, ["score"] = 15, ["rewards"] = Rewards() },
        new JsonObject { ["id"] = 30060001, ["type"] = 3006, ["score"] = 20, ["rewards"] = Rewards(11, 10) },
        new JsonObject { ["id"] = 30140001, ["type"] = 3014, ["score"] = 25, ["rewards"] = Rewards() },
    ]);

    private static JsonObject Sync(JsonObject? recvMap = null, double score = 50, double progress4 = 500, double progress3006 = 30, long? uTime = null)
    {
        var taskMap = new JsonObject
        {
            ["40001"] = new JsonObject { ["targetCnt"] = 500, ["taskId"] = 40001, ["status"] = 1 },
            ["30060001"] = new JsonObject { ["targetCnt"] = 30, ["status"] = 1 },
            ["30140001"] = new JsonObject { ["targetCnt"] = 200, ["status"] = 2 },
        };
        return new JsonObject
        {
            ["taskTot"] = new JsonObject
            {
                ["dly"] = new JsonObject
                {
                    ["taskMap"] = taskMap,
                    ["progress"] = new JsonObject { ["4"] = progress4, ["3006"] = progress3006, ["3014"] = 50 },
                    ["recvMap"] = recvMap ?? new JsonObject(),
                    ["score"] = score,
                    ["uTime"] = uTime ?? NoonMs,
                },
            },
        };
    }

    [Fact]
    public void Planner_is_default_disabled_and_exposes_only_one_task_recv_without_enter_or_box_actions()
    {
        var sync = Sync();
        foreach (var policy in new DailyTaskClaimPolicy?[] { null, DailyTaskClaimPolicy.Disabled, new(false) })
        {
            var decision = DailyTaskClaimPlanner.Plan(sync, Config(), Day, TimeZoneInfo.Utc, policy);
            Assert.Equal("disabled", decision.Phase);
            Assert.Equal("none", decision.Action);
            Assert.True(decision.ScanKnown);
            Assert.Empty(decision.Requests);
            Assert.False(decision.CanDispatchSingleClaim);
        }

        var eligible = DailyTaskClaimPlanner.Plan(sync, Config(), Day, TimeZoneInfo.Utc, Enabled);
        Assert.Equal("eligible", eligible.Phase);
        Assert.True(eligible.CanDispatchSingleClaim);
        Assert.Equal("recv", eligible.Action);
        Assert.Equal("gs.taskDly.recv", DailyTaskClaimPlanner.Interface);
        Assert.Equal(1, DailyTaskClaimPlanner.MaxRequestsPerPlanningCall);
        Assert.Equal([40001L, 30060001L], eligible.CandidateTaskIds);
        Assert.Equal(40001, eligible.SelectedTaskId);
        Assert.Equal(4, eligible.SelectedType);
        Assert.Equal(500d, eligible.TargetCount);
        Assert.Equal(500d, eligible.Progress);
        Assert.Equal(15d, eligible.TaskScore);
        var request = Assert.Single(eligible.Requests);
        Assert.Equal(40001, request.Id);
        Assert.Equal(typeof(DailyTaskPlannedRequest), request.GetType());
        Assert.DoesNotContain(eligible.Reasons, static reason => reason.Contains("box", StringComparison.OrdinalIgnoreCase) || reason.Contains("enter", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Planner_blocks_unknown_scan_and_reports_no_eligible_without_reusing_a_previous_task()
    {
        var blocked = DailyTaskClaimPlanner.Plan(new JsonObject(), Config(), Day, TimeZoneInfo.Utc, Enabled);
        Assert.Equal("preflight-blocked", blocked.Phase);
        Assert.False(blocked.CanDispatchSingleClaim);
        Assert.Empty(blocked.Requests);
        Assert.Contains("daily-task-ledger-incomplete", blocked.Reasons);

        var stale = DailyTaskClaimPlanner.Plan(Sync(), Config(), Day.AddDays(1), TimeZoneInfo.Utc, Enabled);
        Assert.Equal("preflight-blocked", stale.Phase);
        Assert.Contains("daily-task-ledger-stale-or-unknown-day", stale.Reasons);

        var noCandidate = Sync(new JsonObject { ["4"] = true, ["3006"] = true });
        var plan = DailyTaskClaimPlanner.Plan(noCandidate, Config(), Day, TimeZoneInfo.Utc, Enabled);
        Assert.Equal("no-eligible", plan.Phase);
        Assert.False(plan.CanDispatchSingleClaim);
        Assert.Empty(plan.CandidateTaskIds);
        Assert.Empty(plan.Requests);
        Assert.Equal("daily-task-no-eligible", Assert.Single(plan.Reasons));
    }

    [Fact]
    public void Response_evidence_confirms_only_new_recvmap_key_for_the_existing_task_ledger()
    {
        var byId = Sync(new JsonObject { ["40001"] = 1 });
        var confirmed = DailyTaskClaimPlanner.SummarizeResponse(null, byId, 40001, 4, 500, wasReceivedBefore: false);
        Assert.True(confirmed.LedgerKnown);
        Assert.True(confirmed.TaskKnown);
        Assert.True(confirmed.AfterReceived);
        Assert.True(confirmed.Confirmed);
        Assert.False(confirmed.Rejected);
        Assert.Equal(40001, confirmed.TaskId);
        Assert.Equal(4, confirmed.Type);

        var byType = Sync(new JsonObject { ["4"] = true });
        Assert.True(DailyTaskClaimPlanner.SummarizeResponse(null, byType, 40001, 4, 500, wasReceivedBefore: false).Confirmed);

        var scoreOnly = Sync(new JsonObject(), score: 999);
        var noLedgerMark = DailyTaskClaimPlanner.SummarizeResponse(null, scoreOnly, 40001, 4, 500, wasReceivedBefore: false);
        Assert.True(noLedgerMark.LedgerKnown);
        Assert.True(noLedgerMark.TaskKnown);
        Assert.False(noLedgerMark.AfterReceived);
        Assert.False(noLedgerMark.Confirmed);

        var unrelatedKey = Sync(new JsonObject { ["3006"] = true });
        var unrelated = DailyTaskClaimPlanner.SummarizeResponse(null, unrelatedKey, 40001, 4, 500, wasReceivedBefore: false);
        Assert.False(unrelated.Confirmed);

        var already = DailyTaskClaimPlanner.SummarizeResponse(null, byId, 40001, 4, 500, wasReceivedBefore: true);
        Assert.True(already.AfterReceived);
        Assert.False(already.Confirmed);
    }

    [Fact]
    public void Response_evidence_never_confirms_error_malformed_changed_target_or_contradictory_status()
    {
        var marked = Sync(new JsonObject { ["40001"] = 1 });
        var rejected = DailyTaskClaimPlanner.SummarizeResponse("busy", marked, 40001, 4, 500, false);
        Assert.True(rejected.Rejected);
        Assert.False(rejected.LedgerKnown);
        Assert.False(rejected.Confirmed);

        var malformed = Sync(new JsonObject { ["40001"] = 1 });
        ((JsonObject)((JsonObject)((JsonObject)malformed["taskTot"]!)["dly"]!)["progress"]!)["4"] = "500";
        var unknown = DailyTaskClaimPlanner.SummarizeResponse(null, malformed, 40001, 4, 500, false);
        Assert.False(unknown.LedgerKnown);
        Assert.False(unknown.Confirmed);

        var changedTarget = DailyTaskClaimPlanner.SummarizeResponse(null, marked, 40001, 4, 499, false);
        Assert.True(changedTarget.LedgerKnown);
        Assert.False(changedTarget.TaskKnown);
        Assert.True(changedTarget.AfterReceived);
        Assert.False(changedTarget.Confirmed);

        var status = Sync(new JsonObject { ["40001"] = 1 });
        var task = (JsonObject)((JsonObject)((JsonObject)status["taskTot"]!)["dly"]!)["taskMap"]!;
        ((JsonObject)task["40001"]!)["status"] = 2;
        var contradictory = DailyTaskClaimPlanner.SummarizeResponse(null, status, 40001, 4, 500, false);
        Assert.True(contradictory.AfterReceived);
        Assert.False(contradictory.TaskKnown);
        Assert.False(contradictory.Confirmed);

        var removedTask = Sync(new JsonObject { ["40001"] = 1 });
        var removedTaskMap = (JsonObject)((JsonObject)((JsonObject)removedTask["taskTot"]!)["dly"]!)["taskMap"]!;
        removedTaskMap.Remove("40001");
        Assert.False(DailyTaskClaimPlanner.SummarizeResponse(null, removedTask, 40001, 4, 500, false).Confirmed);
    }
}
