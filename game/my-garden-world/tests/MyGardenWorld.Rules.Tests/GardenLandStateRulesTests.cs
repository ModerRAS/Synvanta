using MyGardenWorld.Rules.GardenLand;

namespace MyGardenWorld.Rules.Tests;

public sealed class GardenLandStateRulesTests
{
    private const long Now = 1_800_000_000_000;

    [Fact]
    public void State_three_or_due_state_two_is_mature_missing_or_zero_state_is_empty_and_future_or_one_is_growing()
    {
        var report = GardenLandStateRules.Summarize([
            new(1003, 2, Now + 1), new(1002, null), new(1001, 3), new(1005, 2, Now),
            new(1004, 0), new(1006, 1), new(1007, 2), new(1008, 9, -5),
        ], Now);
        Assert.True(report.Evaluated); Assert.Null(report.Error); Assert.Equal(8, report.Total);
        Assert.Equal([1001L, 1002, 1003, 1004, 1005, 1006, 1007, 1008], report.Rows.Select(static row => row.LandId));
        Assert.Equal([1001L, 1005], report.MatureLandIds); Assert.Equal([1002L, 1004], report.EmptyLandIds);
        Assert.Equal([1003L, 1006, 1007, 1008], report.GrowingLandIds);
        Assert.True(report.Rows.Single(static row => row.LandId == 1005).Mature); Assert.False(report.Rows.Single(static row => row.LandId == 1003).Mature);
        Assert.True(report.Rows.Single(static row => row.LandId == 1002).Empty); Assert.Equal(0, report.Rows.Single(static row => row.LandId == 1002).State);
        Assert.Empty(GardenLandStateRules.Summarize([], Now).Rows);
    }

    [Fact]
    public void Undecoded_or_bad_rows_unknown_collection_and_untrusted_clock_fail_closed_without_partial_sets()
    {
        Assert.False(GardenLandStateRules.Summarize(null, Now).Evaluated);
        Assert.Equal("garden-land-rows-unknown", GardenLandStateRules.Summarize(null, Now).Error);
        Assert.Equal("garden-land-clock-invalid", GardenLandStateRules.Summarize([new(1, 3)], 0).Error);
        Assert.Equal("garden-land-clock-invalid", GardenLandStateRules.Summarize([new(1, 3)], -1).Error);
        foreach (var bad in new[] { new GardenLandInputRow(0, 3), new(1, -1), new(1, 2, -1), null! })
        {
            var report = GardenLandStateRules.Summarize([bad], Now); Assert.False(report.Evaluated); Assert.Equal("garden-land-row-invalid", report.Error); Assert.Empty(report.MatureLandIds); Assert.Empty(report.Rows);
        }
        var duplicate = GardenLandStateRules.Summarize([new(5, 1), new(5, 3)], Now); Assert.False(duplicate.Evaluated); Assert.Empty(duplicate.Rows); Assert.Empty(duplicate.GrowingLandIds);
    }

    [Fact]
    public void Timed_due_boundary_is_exact_and_no_time_source_or_action_is_invoked()
    {
        var before = GardenLandStateRules.Summarize([new(9, 2, Now)], Now - 1); Assert.Empty(before.MatureLandIds); Assert.Equal([9L], before.GrowingLandIds);
        var exact = GardenLandStateRules.Summarize([new(9, 2, Now)], Now); Assert.Equal([9L], exact.MatureLandIds);
        var dueNowWithTimezoneIndependentMilliseconds = GardenLandStateRules.Summarize([new(9, 2, long.MaxValue)], Now); Assert.Empty(dueNowWithTimezoneIndependentMilliseconds.MatureLandIds);
        Assert.Equal(1, GardenLandStateRules.GrowingState); Assert.Equal(2, GardenLandStateRules.TimedState); Assert.Equal(3, GardenLandStateRules.MatureState);
    }
}
