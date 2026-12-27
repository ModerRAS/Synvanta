using MyGardenWorld.Game.GardenLand;
using MyGardenWorld.Rules.ExperienceGuard;
using MyGardenWorld.Rules.GardenLand;

namespace MyGardenWorld.Game.Tests;

public sealed class GardenLandHarvestPreflightTests
{
    private static readonly long Now = 1_800_000_000_000;
    private static readonly ExperienceGuardDecision Allowed = new(ExperienceGuardVerdict.Allowed, "experience-allowed", ExperienceGuardMode.Protect, 50m, 100m, 100m, 10m, 110m, 0m, 100m);
    private const string Raw = """{"$usrLandTot":{"usrLand":{"landMap":{"5":{"state":3},"2":{"state":2,"nextTime":"2026-12-27T03:30:00Z"},"1":{"state":1},"4":{}}}}}""";

    [Fact]
    public void Raw_json_and_due_classification_flow_to_ordered_guarded_harvest_candidates_without_writes()
    {
        var calls = new List<long>(); var result = GardenLandHarvestPreflight.Evaluate(Raw, Now, 2, id => { calls.Add(id); return Allowed; });
        Assert.True(result.Evaluated); Assert.Null(result.Error); Assert.True(result.Summary!.Evaluated); Assert.Equal([4L], result.Summary.EmptyLandIds); Assert.Equal([1L, 2L, 4L, 5L], result.Summary.Rows.Select(static r => r.LandId)); Assert.NotNull(result.Selection); Assert.True(result.Selection!.Accepted); Assert.Equal("garden-land-harvest-candidates-guarded", result.Reason);
        Assert.Equal([2L, 5L], result.Summary.MatureLandIds); Assert.Equal([2L, 5L], result.Selection.LandIds); Assert.Equal([2L, 5L], calls);
    }

    [Fact]
    public void Guard_rejection_stops_following_lands_but_a_bad_limit_or_missing_guard_rejects_selection_after_evaluation()
    {
        var raw = """{"$usrLandTot":{"usrLand":{"landMap":{"2":{"state":3},"3":{"state":3},"5":{"state":3}}}}}""";
        var calls = new List<long>(); var blocked = Allowed with { Verdict = ExperienceGuardVerdict.Blocked, Reason = "experience-guard-threshold-reached" };
        var stopped = GardenLandHarvestPreflight.Evaluate(raw, Now, 3, id => { calls.Add(id); return id == 3 ? blocked : Allowed; });
        Assert.True(stopped.Evaluated); Assert.True(stopped.Selection!.Accepted); Assert.Equal([2L], stopped.Selection.LandIds); Assert.Equal(3, stopped.Selection.StoppedAtLandId); Assert.Equal([2L, 3L], calls); Assert.Equal("garden-land-experience-guard-stopped", stopped.Reason);
        var badLimit = GardenLandHarvestPreflight.Evaluate(raw, Now, 0, _ => throw new InvalidOperationException("must not be called")); Assert.True(badLimit.Evaluated); Assert.False(badLimit.Selection!.Accepted); Assert.Equal("garden-land-harvest-limit-invalid", badLimit.Reason); Assert.Equal([2L, 3L, 5L], badLimit.Summary!.MatureLandIds);
        var noGuard = GardenLandHarvestPreflight.Evaluate(raw, Now, 1, null); Assert.True(noGuard.Evaluated); Assert.False(noGuard.Selection!.Accepted); Assert.Equal("garden-land-experience-guard-unavailable", noGuard.Reason); Assert.Empty(noGuard.Selection.LandIds);
    }

    [Fact]
    public void Raw_corruption_duplicates_map_shape_and_clock_fail_before_any_guard_or_selection_candidate()
    {
        var called = false; ExperienceGuardDecision? Guard(long _) { called = true; return Allowed; }
        Assert.False(GardenLandHarvestPreflight.Evaluate("{bad", Now, 1, Guard).Evaluated); Assert.Equal("garden-land-json-invalid", GardenLandHarvestPreflight.Evaluate("{bad", Now, 1, Guard).Error);
        var duplicate = GardenLandHarvestPreflight.Evaluate("{\"$usrLandTot\":{\"usrLand\":{\"landMap\":{\"1\":{\"state\":3,\"state\":3}}}}}", Now, 1, Guard);
        Assert.False(duplicate.Evaluated); Assert.Equal("garden-land-json-duplicate", duplicate.Reason); Assert.Null(duplicate.Summary); Assert.Null(duplicate.Selection);
        var missingMap = GardenLandHarvestPreflight.Evaluate("{}", Now, 1, Guard); Assert.False(missingMap.Evaluated); Assert.Equal("garden-land-map-unavailable", missingMap.Reason);
        var badRow = GardenLandHarvestPreflight.Evaluate("{\"$usrLandTot\":{\"usrLand\":{\"landMap\":{\"1\":{\"state\":\"3\"}}}}}", Now, 1, Guard); Assert.False(badRow.Evaluated); Assert.Equal("garden-land-row-invalid", badRow.Reason); Assert.Null(badRow.Selection);
        var badClock = GardenLandHarvestPreflight.Evaluate(Raw, 0, 1, Guard); Assert.False(badClock.Evaluated); Assert.Equal("garden-land-clock-invalid", badClock.Reason); Assert.NotNull(badClock.Summary); Assert.Null(badClock.Selection);
        Assert.False(called);
    }
}
