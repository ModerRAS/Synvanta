using System.Text.Json.Nodes;
using MyGardenWorld.Rules.Achievements;

namespace MyGardenWorld.Rules.Tests;

public sealed class AchievementScanTests
{
    private static JsonObject Meta(string classificationsJson) => new()
    {
        ["id"] = -1,
        ["$classifications"] = JsonNode.Parse(classificationsJson),
    };

    private static JsonObject TaskRow(long id, double value) => new()
    {
        ["id"] = id,
        ["value"] = value,
    };

    private static AchievementScanConfig Config(string classificationsJson, params (long Id, double Value)[] tasks)
    {
        var rows = new List<JsonObject> { Meta(classificationsJson) };
        rows.AddRange(tasks.Select(task => TaskRow(task.Id, task.Value)));
        return AchievementScanConfigReader.Create(rows);
    }

    private static JsonNode Sync(string progressJson, string recvMapJson) =>
        JsonNode.Parse("{\"taskTot\":{\"ach\":{\"progress\":" + progressJson + ",\"recvMap\":" + recvMapJson + "}}}")!;

    private static AchievementScanConfig StandardConfig() => Config(
        """[[1,2,4],[4],[10,14]]""",
        (10001, 10), (10002, 20), (20001, 5), (20002, 7), (40001, 0), (100001, 1), (140001, 0));

    [Fact]
    public void Config_reader_flattens_classifications_tracks_nested_groups_and_parses_tasks()
    {
        var config = AchievementScanConfigReader.Create(
        [
            Meta("""[[1,"2",1],[4]]"""),
            TaskRow(10002, 20),
            TaskRow(10001, 10),
            new JsonObject { ["id"] = 0, ["value"] = 1 },
            new JsonObject { ["id"] = 1.5, ["value"] = 1 },
            new JsonObject { ["value"] = 1 },
            TaskRow(20001, 5),
            TaskRow(40001, 0),
        ]);

        Assert.True(config.Available);
        Assert.Null(config.Error);
        Assert.Equal(3, config.GroupCount);
        Assert.Equal([1, 2, 4], config.GroupIds);
        Assert.Equal(4, config.TaskCount);
        Assert.Equal(
            [new AchievementTask(10002, 1, 20), new AchievementTask(10001, 1, 10), new AchievementTask(20001, 2, 5), new AchievementTask(40001, 4, 0)],
            config.Tasks);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("[[1,0]]")]
    [InlineData("[[1,-2]]")]
    [InlineData("[[1,1.5]]")]
    [InlineData("[[1,\"x\"]]")]
    [InlineData("[1,2]")]
    [InlineData("[[],[]]")]
    public void Config_reader_rejects_invalid_classifications_with_legacy_error_token(string classificationsJson)
    {
        var config = AchievementScanConfigReader.Create([Meta(classificationsJson), TaskRow(10001, 1)]);

        Assert.False(config.Available);
        Assert.Equal("config-classifications-invalid", config.Error);
        Assert.Empty(config.Tasks);
        Assert.Empty(config.GroupIds);
    }

    [Fact]
    public void Config_reader_rejects_duplicate_unknown_group_invalid_value_missing_and_broken_sequence_tasks()
    {
        var duplicate = AchievementScanConfigReader.Create([Meta("[[1]]"), TaskRow(10001, 1), TaskRow(10001, 2)]);
        var unknownGroup = AchievementScanConfigReader.Create([Meta("[[1]]"), TaskRow(20001, 1)]);
        var negativeValue = AchievementScanConfigReader.Create([Meta("[[1]]"), TaskRow(10001, -1)]);
        var stringValue = AchievementScanConfigReader.Create([Meta("[[1]]"), new JsonObject { ["id"] = 10001, ["value"] = "5" }]);
        var missingGroupTasks = AchievementScanConfigReader.Create([Meta("[[1,2]]"), TaskRow(10001, 1)]);
        var brokenSequence = AchievementScanConfigReader.Create([Meta("[[1]]"), TaskRow(10002, 1)]);
        var noTasks = AchievementScanConfigReader.Create([Meta("[[1]]")]);

        Assert.Equal("config-task-duplicate", duplicate.Error);
        Assert.Equal("config-task-group-unknown", unknownGroup.Error);
        Assert.Equal("config-value-invalid", negativeValue.Error);
        Assert.Equal("config-value-invalid", stringValue.Error);
        Assert.Equal("config-task-missing", missingGroupTasks.Error);
        Assert.Equal("config-task-sequence-invalid", brokenSequence.Error);
        Assert.Equal("config-task-missing", noTasks.Error);
        Assert.All(new[] { duplicate, unknownGroup, negativeValue, stringValue, missingGroupTasks, brokenSequence, noTasks },
            config => Assert.False(config.Available));
    }

    [Fact]
    public void Config_reader_loads_decoded_c_task_ach_rows_and_reports_missing_or_malformed_tables()
    {
        var raw = JsonNode.Parse("""
            {"c_task_ach":{"colMap":{"id":"id","value":"value","$classifications":"$classifications","$":"id"},"list":[{"v":{"-1":{"id":-1,"$classifications":[[1],[4]]},"10001":{"id":10001,"value":12.5},"40001":{"id":40001,"value":0}}}]}}
            """);
        var malformed = JsonNode.Parse("""{"c_task_ach":{"list":"not-an-array"}}""");

        var loaded = AchievementScanConfigReader.Load(raw);
        var missing = AchievementScanConfigReader.Load(JsonNode.Parse("{}"));
        var failed = AchievementScanConfigReader.Load(malformed);

        Assert.True(loaded.Available);
        Assert.Equal([1, 4], loaded.GroupIds);
        Assert.Equal(12.5, loaded.Tasks.Single(task => task.Id == 10001).Value);
        Assert.Equal("config-table-missing", missing.Error);
        Assert.Equal("config-read-failed", failed.Error);
        Assert.False(missing.Available);
        Assert.False(failed.Available);
    }

    [Fact]
    public void Scan_reports_only_plain_non_excluded_eligible_tasks_and_counts_as_read_only()
    {
        var report = AchievementScanPlanner.Scan(
            Sync("""{"1":15,"2":5,"4":0,"10":0,"14":0}""", """{"1":0,"2":1,"4":0,"10":0,"14":0}"""),
            StandardConfig());

        Assert.True(report.Known);
        Assert.Equal("scan-observed", report.Phase);
        Assert.True(report.ScanOnly);
        Assert.False(report.RequestAttempted);
        Assert.Empty(report.Reasons);
        Assert.Equal(7, report.TaskCount);
        Assert.Equal(5, report.GroupCount);
        Assert.Equal(5, report.ProgressKeyCount);
        Assert.Equal(5, report.RecvMapKeyCount);
        Assert.Equal(1, report.ClaimedTaskCount);
        Assert.Equal(6, report.UnclaimedTaskCount);
        Assert.Equal(0, report.ClaimedGroupCount);
        Assert.Equal(1, report.EligibleCount);
        Assert.Equal([10001], report.EligibleTaskIds);
        Assert.Equal(2, report.ExcludedCount);
        Assert.Equal([40001, 140001], report.ExcludedTaskIds);
        Assert.Equal(5, report.ProgressSeenGroupCount);
        Assert.Equal(5, report.RecvMapSeenGroupCount);
    }

    [Fact]
    public void Scan_counts_completed_groups_and_emits_no_candidate_for_fully_claimed_group()
    {
        var config = Config("[[1]]", (10001, 10), (10002, 20));
        var report = AchievementScanPlanner.Scan(Sync("""{"1":100}""", """{"1":2}"""), config);

        Assert.True(report.Known);
        Assert.Equal(2, report.ClaimedTaskCount);
        Assert.Equal(0, report.UnclaimedTaskCount);
        Assert.Equal(1, report.ClaimedGroupCount);
        Assert.Equal(0, report.EligibleCount);
        Assert.Empty(report.EligibleTaskIds);
        Assert.Empty(report.ExcludedTaskIds);
    }

    [Theory]
    [InlineData("""{}""", """{"1":0}""", "achievement-progress-group-missing")]
    [InlineData("""{"1":10}""", """{}""", "achievement-recv-map-group-missing")]
    public void Scan_treats_a_missing_group_entry_as_unknown_blocker_instead_of_zero(
        string progressJson,
        string recvMapJson,
        string expectedReason)
    {
        var config = Config("[[1]]", (10001, 10));

        var report = AchievementScanPlanner.Scan(Sync(progressJson, recvMapJson), config);

        Assert.False(report.Known);
        Assert.Equal("scan-blocked", report.Phase);
        Assert.Contains(expectedReason, report.Reasons);
        Assert.Empty(report.EligibleTaskIds);
        Assert.Null(report.EligibleCount);
        Assert.False(report.RequestAttempted);
    }

    [Fact]
    public void Scan_blocks_on_missing_ledger_or_invalid_map_shapes_and_values()
    {
        var config = Config("[[1]]", (10001, 10));
        var missingSync = AchievementScanPlanner.Scan(JsonNode.Parse("""[]"""), config);
        var missingLedger = AchievementScanPlanner.Scan(JsonNode.Parse("""{"taskTot":{}}"""), config);
        var badProgressShape = AchievementScanPlanner.Scan(Sync("[]", """{"1":0}"""), config);
        var badRecvShape = AchievementScanPlanner.Scan(Sync("""{"1":0}""", "null"), config);
        var negativeProgress = AchievementScanPlanner.Scan(Sync("""{"1":-1}""", """{"1":0}"""), config);
        var fractionalRecv = AchievementScanPlanner.Scan(Sync("""{"1":0}""", """{"1":0.5}"""), config);
        var stringRecv = AchievementScanPlanner.Scan(Sync("""{"1":0}""", """{"1":"0"}"""), config);
        var tooManyRecv = AchievementScanPlanner.Scan(Sync("""{"1":10}""", """{"1":2}"""), config);

        Assert.False(missingSync.Known);
        Assert.Contains("sync-invalid", missingSync.Reasons);
        Assert.False(missingLedger.Known);
        Assert.Contains("achievement-ledger-missing", missingLedger.Reasons);
        Assert.False(badProgressShape.Known);
        Assert.Contains("achievement-progress-invalid", badProgressShape.Reasons);
        Assert.False(badRecvShape.Known);
        Assert.Contains("achievement-recv-map-invalid", badRecvShape.Reasons);
        Assert.False(negativeProgress.Known);
        Assert.Contains("achievement-progress-invalid", negativeProgress.Reasons);
        Assert.False(fractionalRecv.Known);
        Assert.Contains("achievement-recv-map-invalid", fractionalRecv.Reasons);
        Assert.False(stringRecv.Known);
        Assert.Contains("achievement-recv-map-invalid", stringRecv.Reasons);
        Assert.False(tooManyRecv.Known);
        Assert.Contains("achievement-claimed-count-invalid", tooManyRecv.Reasons);
        Assert.All(new[] { missingSync, missingLedger, badProgressShape, badRecvShape, negativeProgress, fractionalRecv, stringRecv, tooManyRecv },
            report =>
            {
                Assert.False(report.Known);
                Assert.Equal("scan-blocked", report.Phase);
                Assert.Empty(report.EligibleTaskIds);
                Assert.Empty(report.ExcludedTaskIds);
            });
    }

    [Fact]
    public void Scan_blocks_when_config_is_absent_or_unavailable()
    {
        var sync = Sync("""{"1":10}""", """{"1":0}""");
        var valid = Config("[[1]]", (10001, 10));

        var absent = AchievementScanPlanner.Scan(sync, null);
        var unavailable = AchievementScanPlanner.Scan(sync, AchievementScanConfig.Empty("config-classifications-invalid"));

        Assert.False(absent.Known);
        Assert.Contains("config-unavailable", absent.Reasons);
        Assert.False(absent.ConfigAvailable);
        Assert.False(unavailable.Known);
        Assert.Contains("config-unavailable", unavailable.Reasons);
        Assert.False(unavailable.ConfigAvailable);
        Assert.True(valid.Available);
    }
}
