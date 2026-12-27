using System.Text.Json.Nodes;
using MyGardenWorld.Rules.DailyTasks;

namespace MyGardenWorld.Rules.Tests;

public sealed class DailyTaskRulesTests
{
    private static readonly TimeSpan Utc8 = TimeSpan.FromHours(8);
    private static readonly TimeZoneInfo Utc8Zone = TimeZoneInfo.CreateCustomTimeZone("test-utc8", Utc8, "test-utc8", "test-utc8");
    private static readonly DateOnly Day = new(2026, 12, 27);
    private static readonly long NoonMs = new DateTimeOffset(2026, 12, 27, 12, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();

    private static JsonArray Rewards(params (long Item, double Count)[] items) =>
        new(items.Select(static item => (JsonNode)new JsonArray(JsonValue.Create(item.Item), JsonValue.Create(item.Count))).ToArray());

    private static JsonObject TaskRow(long id, long type, double score, params (long Item, double Count)[] rewards) => new()
    {
        ["id"] = id,
        ["type"] = type,
        ["score"] = score,
        ["rewards"] = Rewards(rewards),
        ["desc"] = "not used as evidence",
    };

    private static JsonObject Meta(params (double Target, long GiftId)[] boxes) => new()
    {
        ["id"] = -1,
        ["$refreshTime"] = new JsonArray(JsonValue.Create(0)),
        ["$boxes"] = new JsonArray(boxes.Select(static box =>
            (JsonNode)new JsonArray(JsonValue.Create(box.Target), JsonValue.Create(box.GiftId))).ToArray()),
    };

    private static DailyTaskStaticConfig Config() => DailyTaskStaticConfigReader.Create([
        Meta((60, 952), (30, 951), (100, 953)),
        TaskRow(40001, 4, 15, (2, 10), (11, 10)),
        TaskRow(30060001, 3006, 20, (2, 120), (11, 96)),
        TaskRow(30140001, 3014, 25, (2, 48)),
        TaskRow(30150001, 3015, 15, (2, 50)),
        TaskRow(30160001, 3016, 20, (2, 288)),
    ]);

    [Fact]
    public void Config_parses_tasks_and_boxes_strictly_and_sorts_by_identity_not_desc()
    {
        var config = Config();
        Assert.True(config.Available);
        Assert.Null(config.Error);
        Assert.Equal([40001L, 30060001L, 30140001L, 30150001L, 30160001L], config.Tasks.Select(static task => task.Id));
        Assert.Equal(15d, config.FindTask(40001)!.Score);
        Assert.Equal([2L, 11L], config.FindTask(40001)!.Rewards.Select(static reward => reward.ItemId));
        Assert.Equal([30d, 60d, 100d], config.Boxes.Select(static box => box.Target));
        Assert.Equal([1, 0, 2], config.Boxes.Select(static box => box.Index));
        Assert.Equal([0d], config.RefreshOffsets);

        Assert.Equal("config-table-missing", DailyTaskStaticConfigReader.Load(null).Error);
        Assert.False(DailyTaskStaticConfigReader.Create([Meta((30, 951))]).Available);
        Assert.False(DailyTaskStaticConfigReader.Create([TaskRow(40001, 4, 15, (2, 10)), TaskRow(40001, 4, 20, (2, 10))]).Available);
        Assert.False(DailyTaskStaticConfigReader.Create([TaskRow(40001, 4, -1, (2, 10))]).Available);
        Assert.False(DailyTaskStaticConfigReader.Create([TaskRow(40001, 4, 15)]).Available);
        Assert.False(DailyTaskStaticConfigReader.Create([TaskRow(40001, 4, 15, (0, 10))]).Available);
        Assert.False(DailyTaskStaticConfigReader.Create([TaskRow(40001, 4, 15, (2, 0))]).Available);
        Assert.False(DailyTaskStaticConfigReader.Create([new JsonObject { ["id"] = 40001, ["type"] = "4", ["score"] = 15, ["rewards"] = Rewards((2, 10)) }]).Available);
        Assert.False(DailyTaskStaticConfigReader.Create([Meta((0, 951)), TaskRow(40001, 4, 15, (2, 10))]).Available);
    }

    private static JsonObject Sync(long? uTime = null, JsonNode? score = null)
    {
        var taskMap = new JsonObject
        {
            ["40001"] = new JsonObject { ["targetCnt"] = 500, ["taskId"] = 40001, ["status"] = 1 },
            ["30060001"] = new JsonObject { ["targetCnt"] = 30 },
            ["30140001"] = new JsonObject { ["targetCnt"] = 200, ["status"] = 1 },
            ["30150001"] = new JsonObject { ["targetCnt"] = 40, ["status"] = 2 },
            ["30160001"] = new JsonObject { ["targetCnt"] = 5, ["status"] = 3 },
            ["90001"] = new JsonObject { ["targetCnt"] = 1 },
        };
        var progress = new JsonObject { ["4"] = 500, ["3006"] = 50, ["3014"] = 50, ["3015"] = 100, ["3016"] = 5 };
        var recvMap = new JsonObject { ["3006"] = true };
        return new JsonObject
        {
            ["taskTot"] = new JsonObject
            {
                ["dly"] = new JsonObject
                {
                    ["taskMap"] = taskMap,
                    ["progress"] = progress,
                    ["recvMap"] = recvMap,
                    ["score"] = score ?? JsonValue.Create(35),
                    ["uTime"] = uTime ?? NoonMs,
                },
            },
        };
    }

    [Fact]
    public void Scan_reports_only_complete_unclaimed_daily_tasks_that_pass_all_strict_checks()
    {
        var report = DailyTaskScanPlanner.Scan(Sync(), Config(), Day, TimeZoneInfo.Utc);

        Assert.Equal("dailyTaskOnlyScan", report.StepName);
        Assert.True(report.ScanOnly);
        Assert.False(report.RequestAttempted);
        Assert.False(report.WritesSupported);
        Assert.Equal("scan-observed", report.Phase);
        Assert.True(report.SameBusinessDay);
        Assert.True(report.LedgerKnown);
        Assert.True(report.ConfigAvailable);
        Assert.Equal(35d, report.StateScore);
        Assert.Equal([40001L], report.CandidateTaskIds);
        Assert.Equal(1, report.CandidateCount);
        Assert.Empty(report.Reasons);

        var candidate = report.Tasks.Single(static task => task.Id == 40001);
        Assert.True(candidate.CanReceive);
        Assert.True(candidate.Complete);
        Assert.False(candidate.Received);
        Assert.Equal(500d, candidate.TargetCount);
        Assert.Equal(500d, candidate.Progress);
        Assert.Equal(1, candidate.RawStatus);
        Assert.Empty(candidate.Reasons);

        var receivedByType = report.Tasks.Single(static task => task.Id == 30060001);
        Assert.True(receivedByType.Received);
        Assert.Contains("daily-task-already-received", receivedByType.Reasons);
        Assert.False(receivedByType.CanReceive);
        var notComplete = report.Tasks.Single(static task => task.Id == 30140001);
        Assert.Contains("daily-task-not-complete", notComplete.Reasons);
        Assert.Contains("daily-task-status-not-claimable", report.Tasks.Single(static task => task.Id == 30150001).Reasons);
        Assert.Contains("daily-task-status-not-claimable", report.Tasks.Single(static task => task.Id == 30160001).Reasons);
        var missingConfig = report.Tasks.Single(static task => task.Id == 90001);
        Assert.Contains("daily-task-config-missing", missingConfig.Reasons);
        Assert.False(missingConfig.CanReceive);
    }

    [Fact]
    public void Scan_treats_absent_status_as_derived_and_claimed_id_key_as_received()
    {
        var sync = Sync();
        var dly = (JsonObject)((JsonObject)((JsonObject)sync["taskTot"]!)["dly"]!)!;
        var taskMap = (JsonObject)dly["taskMap"]!;
        var task = (JsonObject)taskMap["40001"]!;
        task.Remove("status");
        Assert.Equal([40001L], DailyTaskScanPlanner.Scan(sync, Config(), Day, TimeZoneInfo.Utc).CandidateTaskIds);

        ((JsonObject)dly["recvMap"]!)["40001"] = 1;
        var claimed = DailyTaskScanPlanner.Scan(sync, Config(), Day, TimeZoneInfo.Utc);
        Assert.Empty(claimed.CandidateTaskIds);
        Assert.Contains("daily-task-already-received", claimed.Tasks.Single(static item => item.Id == 40001).Reasons);
    }

    [Fact]
    public void Scan_fails_closed_for_missing_or_malformed_shared_ledgers_and_skips_bad_individual_task_entries()
    {
        var config = Config();
        Assert.Equal("scan-blocked", DailyTaskScanPlanner.Scan(new JsonObject(), config, Day, TimeZoneInfo.Utc).Phase);
        Assert.False(DailyTaskScanPlanner.Scan(null, config, Day, TimeZoneInfo.Utc).LedgerKnown);
        Assert.Equal("daily-task-config-unavailable", DailyTaskScanPlanner.Scan(Sync(), null, Day, TimeZoneInfo.Utc).Reasons[0]);

        var badProgress = Sync();
        ((JsonObject)((JsonObject)((JsonObject)badProgress["taskTot"]!)["dly"]!)["progress"]!)["4"] = "500";
        var blockedProgress = DailyTaskScanPlanner.Scan(badProgress, config, Day, TimeZoneInfo.Utc);
        Assert.False(blockedProgress.LedgerKnown);
        Assert.Equal("daily-task-progress-invalid", blockedProgress.Reasons[0]);
        Assert.Empty(blockedProgress.Tasks);

        var badTask = Sync();
        var taskMap = (JsonObject)((JsonObject)((JsonObject)badTask["taskTot"]!)["dly"]!)["taskMap"]!;
        ((JsonObject)taskMap["40001"]!)["targetCnt"] = "500";
        ((JsonObject)taskMap["30140001"]!)["taskId"] = 99999999;
        ((JsonObject)taskMap["30150001"]!)["status"] = 9;
        var scanned = DailyTaskScanPlanner.Scan(badTask, config, Day, TimeZoneInfo.Utc);
        Assert.True(scanned.LedgerKnown);
        Assert.Empty(scanned.CandidateTaskIds);
        Assert.Contains("daily-task-target-invalid", scanned.Tasks.Single(static task => task.Id == 40001).Reasons);
        Assert.Contains("daily-task-taskid-mismatch", scanned.Tasks.Single(static task => task.Id == 30140001).Reasons);
        Assert.Contains("daily-task-status-invalid", scanned.Tasks.Single(static task => task.Id == 30150001).Reasons);

        var missingScore = Sync(score: null);
        ((JsonObject)((JsonObject)((JsonObject)missingScore["taskTot"]!)["dly"]!)!).Remove("score");
        var scoreScan = DailyTaskScanPlanner.Scan(missingScore, config, Day, TimeZoneInfo.Utc);
        Assert.Equal("scan-observed", scoreScan.Phase);
        Assert.Null(scoreScan.StateScore);
        Assert.Equal([40001L], scoreScan.CandidateTaskIds);
    }

    [Fact]
    public void Scan_requires_the_explicit_business_day_in_the_supplied_timezone()
    {
        var late = new DateTimeOffset(2026, 12, 27, 23, 30, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
        var utc = DailyTaskScanPlanner.Scan(Sync(late), Config(), Day, TimeZoneInfo.Utc);
        Assert.Equal([40001L], utc.CandidateTaskIds);
        Assert.True(utc.SameBusinessDay);

        var plus8 = DailyTaskScanPlanner.Scan(Sync(late), Config(), Day, Utc8Zone);
        Assert.Equal("scan-blocked", plus8.Phase);
        Assert.False(plus8.SameBusinessDay);
        Assert.Contains("daily-task-ledger-stale-or-unknown-day", plus8.Reasons);
        Assert.Empty(plus8.CandidateTaskIds);

        var nextDay = new DateOnly(2026, 12, 28);
        var nextInPlus8 = DailyTaskScanPlanner.Scan(Sync(late), Config(), nextDay, Utc8Zone);
        Assert.Equal("scan-observed", nextInPlus8.Phase);
        Assert.Equal([40001L], nextInPlus8.CandidateTaskIds);

        var seconds = late / 1000;
        Assert.Equal([40001L], DailyTaskScanPlanner.Scan(Sync(seconds), Config(), nextDay, Utc8Zone).CandidateTaskIds);
    }
}
