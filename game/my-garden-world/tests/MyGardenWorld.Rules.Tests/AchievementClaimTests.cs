using System.Text.Json.Nodes;
using MyGardenWorld.Rules.Achievements;

namespace MyGardenWorld.Rules.Tests;

public sealed class AchievementClaimTests
{
    private static JsonObject Meta(string classificationsJson) => new()
    {
        ["id"] = -1,
        ["$classifications"] = JsonNode.Parse(classificationsJson),
    };

    private static JsonObject TaskRow(long id, double value) => new() { ["id"] = id, ["value"] = value };

    private static AchievementScanConfig Config(string classificationsJson, params (long Id, double Value)[] tasks)
    {
        var rows = new List<JsonObject> { Meta(classificationsJson) };
        rows.AddRange(tasks.Select(task => TaskRow(task.Id, task.Value)));
        return AchievementScanConfigReader.Create(rows);
    }

    private static JsonNode Sync(string progressJson, string recvMapJson) =>
        JsonNode.Parse("{\"taskTot\":{\"ach\":{\"progress\":" + progressJson + ",\"recvMap\":" + recvMapJson + "}}}")!;

    private static AchievementScanConfig StandardConfig() => Config(
        """[[1,2,4,10,14]]""",
        (10001, 10), (10002, 20), (20001, 5), (20002, 7), (40001, 0), (100001, 1), (140001, 0));

    private static JsonNode StandardSync() => Sync(
        """{"1":15,"2":5,"4":0,"10":0,"14":0}""",
        """{"1":0,"2":1,"4":0,"10":0,"14":0}""");

    [Fact]
    public void Plan_is_disabled_by_default_and_never_selects_even_with_an_approved_policy_list()
    {
        var config = StandardConfig();
        var sync = StandardSync();

        var absent = AchievementClaimPlanner.Plan(sync, config, null);
        var disabled = AchievementClaimPlanner.Plan(sync, config, new AchievementClaimPolicy(false, new long[] { 10001 }));
        var explicitDisabled = AchievementClaimPlanner.Plan(sync, config, AchievementClaimPolicy.Disabled);

        Assert.Equal(AchievementClaimPlanner.ActionNone, absent.Action);
        Assert.Equal(AchievementClaimPlanner.PhaseDisabled, absent.Phase);
        Assert.Equal(["disabled"], absent.Reasons);
        Assert.True(absent.ScanKnown);
        Assert.False(absent.CanDispatchSingleClaim);
        Assert.Null(absent.SelectedTaskId);
        Assert.Equal(1, disabled.WhitelistCount);
        Assert.Equal(AchievementClaimPlanner.PhaseDisabled, disabled.Phase);
        Assert.Equal(AchievementClaimPlanner.PhaseDisabled, explicitDisabled.Phase);
        Assert.Equal(0, explicitDisabled.WhitelistCount);
    }

    [Fact]
    public void Plan_intersects_scan_eligible_ids_with_approved_policy_and_selects_smallest_one()
    {
        var config = Config("[[1,2]]", (10001, 10), (10002, 20), (20001, 5), (20002, 7));
        var sync = Sync("""{"1":25,"2":7}""", """{"1":0,"2":0}""");
        var policy = new AchievementClaimPolicy(true, new long[] { 20001, 10001 });

        var decision = AchievementClaimPlanner.Plan(sync, config, policy);

        Assert.True(decision.ScanKnown);
        Assert.Equal(AchievementClaimPlanner.ActionRecv, decision.Action);
        Assert.Equal(AchievementClaimPlanner.PhaseEligible, decision.Phase);
        Assert.Empty(decision.Reasons);
        Assert.Equal(2, decision.WhitelistCount);
        Assert.Equal([10001, 20001], decision.EligibleTaskIds);
        Assert.Equal(2, decision.EligibleCount);
        Assert.Equal(10001, decision.SelectedTaskId);
        Assert.Equal(1, decision.SelectedGroup);
        Assert.Equal(0, decision.BeforeRecvCount);
        Assert.True(decision.CanDispatchSingleClaim);
    }

    [Fact]
    public void Plan_blocks_missing_or_excluded_whitelist_entries_during_preflight()
    {
        var config = StandardConfig();
        var sync = StandardSync();

        var missing = AchievementClaimPlanner.Plan(sync, config, new AchievementClaimPolicy(true, new long[] { 10001, 99999 }));
        var empty = AchievementClaimPlanner.Plan(sync, config, new AchievementClaimPolicy(true, Array.Empty<long>()));
        var nullList = AchievementClaimPlanner.Plan(sync, config, new AchievementClaimPolicy(true, null!));
        var baselineExcluded = AchievementClaimPlanner.Plan(sync, config, new AchievementClaimPolicy(true, new long[] { 40001 }));
        var videoExcluded = AchievementClaimPlanner.Plan(sync, config, new AchievementClaimPolicy(true, new long[] { 100001 }));
        var policyExcluded = AchievementClaimPlanner.Plan(
            sync, config, new AchievementClaimPolicy(true, new long[] { 20001 }, new long[] { 2 }));

        foreach (var decision in new[] { missing, empty, nullList })
        {
            Assert.Equal(AchievementClaimPlanner.ActionNone, decision.Action);
            Assert.Equal(AchievementClaimPlanner.PhasePreflightBlocked, decision.Phase);
            Assert.Contains("whitelist-config-missing", decision.Reasons);
            Assert.Null(decision.SelectedTaskId);
            Assert.False(decision.CanDispatchSingleClaim);
        }

        Assert.Contains("whitelist-excluded-task", baselineExcluded.Reasons);
        Assert.Contains("whitelist-excluded-task", videoExcluded.Reasons);
        Assert.Contains("whitelist-excluded-task", policyExcluded.Reasons);
        Assert.Equal(AchievementClaimPlanner.PhasePreflightBlocked, policyExcluded.Phase);
        Assert.Null(policyExcluded.SelectedTaskId);
    }

    [Fact]
    public void Plan_requires_explicit_zero_group_recv_count_and_does_not_select_claimed_group()
    {
        var config = Config("[[1]]", (10001, 10), (10002, 20));
        var sync = Sync("""{"1":25}""", """{"1":1}""");

        var both = AchievementClaimPlanner.Plan(sync, config, new AchievementClaimPolicy(true, new long[] { 10001, 10002 }));
        var oldTask = AchievementClaimPlanner.Plan(sync, config, new AchievementClaimPolicy(true, new long[] { 10001 }));

        Assert.Equal(AchievementClaimPlanner.ActionNone, both.Action);
        Assert.Equal(AchievementClaimPlanner.PhaseNoEligible, both.Phase);
        Assert.Contains("whitelist-already-claimed", both.Reasons);
        Assert.Equal(0, both.EligibleCount);
        Assert.Null(both.SelectedTaskId);
        Assert.Equal(AchievementClaimPlanner.ActionNone, oldTask.Action);
        Assert.Equal(AchievementClaimPlanner.PhaseNoEligible, oldTask.Phase);
        Assert.Empty(oldTask.Reasons);
        Assert.Null(oldTask.SelectedTaskId);
    }

    [Fact]
    public void Plan_returns_no_eligible_when_progress_is_below_threshold_and_blocks_on_unknown_scan()
    {
        var lowConfig = Config("[[1]]", (10001, 10));
        var below = AchievementClaimPlanner.Plan(
            Sync("""{"1":9}""", """{"1":0}"""), lowConfig, new AchievementClaimPolicy(true, new long[] { 10001 }));
        var unknown = AchievementClaimPlanner.Plan(
            Sync("""{"1":10}""", """{}"""), lowConfig, new AchievementClaimPolicy(true, new long[] { 10001 }));

        Assert.Equal(AchievementClaimPlanner.ActionNone, below.Action);
        Assert.Equal(AchievementClaimPlanner.PhaseNoEligible, below.Phase);
        Assert.Empty(below.Reasons);
        Assert.Null(below.SelectedTaskId);
        Assert.Equal(AchievementClaimPlanner.ActionNone, unknown.Action);
        Assert.Equal(AchievementClaimPlanner.PhasePreflightBlocked, unknown.Phase);
        Assert.False(unknown.ScanKnown);
        Assert.Contains("achievement-recv-map-group-missing", unknown.Reasons);
        Assert.Null(unknown.SelectedTaskId);
    }

    [Fact]
    public void SummarizeResponse_requires_same_group_recv_count_exactly_before_plus_one()
    {
        var confirmedFromZero = AchievementClaimPlanner.SummarizeResponse(
            null, Sync("""{"1":0}""", """{"1":1}"""), 10001, 0);
        var confirmedFromOne = AchievementClaimPlanner.SummarizeResponse(
            "", Sync("""{"1":0}""", """{"1":2}"""), 10001, 1);
        var unchanged = AchievementClaimPlanner.SummarizeResponse(
            null, Sync("""{"1":0}""", """{"1":1}"""), 10001, 1);
        var doubled = AchievementClaimPlanner.SummarizeResponse(
            null, Sync("""{"1":0}""", """{"1":2}"""), 10001, 0);
        var otherGroupOnly = AchievementClaimPlanner.SummarizeResponse(
            null, Sync("""{"1":0,"2":0}""", """{"1":0,"2":1}"""), 10001, 0);
        var missingGroup = AchievementClaimPlanner.SummarizeResponse(
            null, Sync("""{"1":0}""", """{"2":1}"""), 10001, 0);
        var negativeAfter = AchievementClaimPlanner.SummarizeResponse(
            null, Sync("""{"1":0}""", """{"1":-1}"""), 10001, 0);
        var fractionalAfter = AchievementClaimPlanner.SummarizeResponse(
            null, Sync("""{"1":0}""", """{"1":1.5}"""), 10001, 0);
        var stringAfter = AchievementClaimPlanner.SummarizeResponse(
            null, Sync("""{"1":0}""", """{"1":"1"}"""), 10001, 0);
        var missingBefore = AchievementClaimPlanner.SummarizeResponse(
            null, Sync("""{"1":0}""", """{"1":1}"""), 10001, null);
        var negativeBefore = AchievementClaimPlanner.SummarizeResponse(
            null, Sync("""{"1":0}""", """{"1":1}"""), 10001, -1);

        Assert.Equal(new AchievementClaimResponseEvidence(false, true, 1, true), confirmedFromZero);
        Assert.Equal(new AchievementClaimResponseEvidence(false, true, 2, true), confirmedFromOne);
        Assert.False(unchanged.Confirmed);
        Assert.Equal(1, unchanged.AfterRecvCount);
        Assert.False(doubled.Confirmed);
        Assert.Equal(2, doubled.AfterRecvCount);
        Assert.False(otherGroupOnly.Confirmed);
        Assert.Equal(0, otherGroupOnly.AfterRecvCount);
        Assert.True(otherGroupOnly.RecvMapKnown);
        Assert.True(missingGroup.RecvMapKnown);
        Assert.Null(missingGroup.AfterRecvCount);
        Assert.False(missingGroup.Confirmed);
        Assert.Null(negativeAfter.AfterRecvCount);
        Assert.Null(fractionalAfter.AfterRecvCount);
        Assert.Null(stringAfter.AfterRecvCount);
        Assert.False(missingBefore.Confirmed);
        Assert.False(negativeBefore.Confirmed);
    }

    [Fact]
    public void SummarizeResponse_marks_errors_rejected_and_missing_maps_unknown_without_confirmation()
    {
        var value = Sync("""{"1":0}""", """{"1":1}""");

        var rejected = AchievementClaimPlanner.SummarizeResponse("server rejected", value, 10001, 0);
        var nullValue = AchievementClaimPlanner.SummarizeResponse(null, null, 10001, 0);
        var noMap = AchievementClaimPlanner.SummarizeResponse(null, JsonNode.Parse("""{"taskTot":{"ach":{}}}"""), 10001, 0);
        var arrayMap = AchievementClaimPlanner.SummarizeResponse(null, JsonNode.Parse("""{"taskTot":{"ach":{"recvMap":[]}}}"""), 10001, 0);

        Assert.Equal(new AchievementClaimResponseEvidence(true, false, null, false), rejected);
        Assert.Equal(new AchievementClaimResponseEvidence(false, false, null, false), nullValue);
        Assert.Equal(new AchievementClaimResponseEvidence(false, false, null, false), noMap);
        Assert.Equal(new AchievementClaimResponseEvidence(false, false, null, false), arrayMap);
    }
}
