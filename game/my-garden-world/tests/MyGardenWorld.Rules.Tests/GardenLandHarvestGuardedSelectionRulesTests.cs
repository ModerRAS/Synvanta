using MyGardenWorld.Rules.ExperienceGuard;
using MyGardenWorld.Rules.GardenLand;

namespace MyGardenWorld.Rules.Tests;

public sealed class GardenLandHarvestGuardedSelectionRulesTests
{
    private const long Now = 1_800_000_000_000;
    private static readonly ExperienceGuardDecision Allowed = new(ExperienceGuardVerdict.Allowed, "experience-allowed", ExperienceGuardMode.Protect, 50m, 100m, 100m, 10m, 110m, 0m, 100m);
    private static GardenLandSummary Report() => GardenLandStateRules.Summarize([new(5, 3), new(2, 3), new(3, 3), new(1, 1)], Now);

    [Fact]
    public void Allowed_guard_decisions_only_keep_ordered_mature_candidates_within_limit()
    {
        var calls = new List<long>();
        var result = GardenLandHarvestGuardedSelectionRules.Select(Report(), 2, id => { calls.Add(id); return Allowed; });
        Assert.True(result.Accepted); Assert.Equal("garden-land-harvest-candidates-guarded", result.Reason); Assert.Equal([2L, 3L], result.LandIds); Assert.Equal([2L, 3L], calls); Assert.Null(result.StoppedAtLandId);
        var wide = GardenLandHarvestGuardedSelectionRules.Select(Report(), 16, _ => Allowed); Assert.True(wide.Accepted); Assert.Equal([2L, 3L, 5L], wide.LandIds);
        calls.Clear(); var none = GardenLandHarvestGuardedSelectionRules.Select(GardenLandStateRules.Summarize([new(1, 1)], Now), 1, _ => { calls.Add(99); return null; });
        Assert.True(none.Accepted); Assert.Equal("garden-land-no-mature-land", none.Reason); Assert.Empty(none.LandIds); Assert.Empty(calls);
    }

    [Fact]
    public void First_non_allowed_decision_stops_further_evaluations_and_keeps_only_prior_allowed_candidates()
    {
        var calls = new List<long>(); var blocked = Allowed with { Verdict = ExperienceGuardVerdict.Blocked, Reason = "experience-guard-threshold-reached" };
        var stopped = GardenLandHarvestGuardedSelectionRules.Select(Report(), 3, id => { calls.Add(id); return id == 3 ? blocked : Allowed; });
        Assert.True(stopped.Accepted); Assert.Equal("garden-land-experience-guard-stopped", stopped.Reason); Assert.Equal([2L], stopped.LandIds); Assert.Equal(3, stopped.StoppedAtLandId); Assert.Equal("experience-guard-threshold-reached", stopped.GuardReason); Assert.Equal([2L, 3L], calls);
        var first = GardenLandHarvestGuardedSelectionRules.Select(Report(), 3, _ => blocked); Assert.True(first.Accepted); Assert.Empty(first.LandIds); Assert.Equal(2, first.StoppedAtLandId); Assert.Equal("experience-guard-threshold-reached", first.GuardReason);
        var invalidEnum = GardenLandHarvestGuardedSelectionRules.Select(Report(), 1, _ => Allowed with { Verdict = (ExperienceGuardVerdict)99 }); Assert.True(invalidEnum.Accepted); Assert.Empty(invalidEnum.LandIds); Assert.Equal(2, invalidEnum.StoppedAtLandId);
    }

    [Fact]
    public void Missing_throwing_or_invalid_guard_evidence_and_bad_harvest_limits_fail_closed_without_candidates()
    {
        foreach (var result in new[]
        {
            GardenLandHarvestGuardedSelectionRules.Select(Report(), 2, null),
            GardenLandHarvestGuardedSelectionRules.Select(Report(), 2, _ => null),
            GardenLandHarvestGuardedSelectionRules.Select(Report(), 2, _ => throw new InvalidOperationException("guard unavailable")),
        })
        {
            Assert.False(result.Accepted); Assert.Empty(result.LandIds); Assert.Null(result.GuardReason);
        }
        Assert.Equal("garden-land-experience-guard-unavailable", GardenLandHarvestGuardedSelectionRules.Select(Report(), 2, null).Reason);
        Assert.Equal("garden-land-experience-guard-exception", GardenLandHarvestGuardedSelectionRules.Select(Report(), 2, _ => throw new InvalidOperationException()).Reason);
        var badLimit = GardenLandHarvestGuardedSelectionRules.Select(Report(), 0, _ => throw new InvalidOperationException("must not evaluate")); Assert.False(badLimit.Accepted); Assert.Equal("garden-land-harvest-limit-invalid", badLimit.Reason); Assert.Empty(badLimit.LandIds);
    }
}
