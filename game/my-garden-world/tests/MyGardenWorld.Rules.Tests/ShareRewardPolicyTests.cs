using MyGardenWorld.Rules.ShareRewards;

namespace MyGardenWorld.Rules.Tests;

public sealed class ShareRewardPolicyTests
{
    [Fact]
    public void All_share_lines_default_off_and_only_explicit_known_lines_can_be_enabled_independently()
    {
        var defaults = ShareRewardSettings.AllDisabled;
        Assert.False(defaults.LevelUpEnabled); Assert.False(defaults.FlowerArtFirstEnabled); Assert.False(defaults.CultivationEnabled);
        foreach (var kind in new[] { ShareRewardKind.LevelUp, ShareRewardKind.FlowerArtFirst, ShareRewardKind.Cultivation, (ShareRewardKind)0, (ShareRewardKind)4 + 1 })
            Assert.False(defaults.IsEnabled(kind));
        var level = new ShareRewardSettings(LevelUpEnabled: true);
        Assert.True(level.IsEnabled(ShareRewardKind.LevelUp)); Assert.False(level.IsEnabled(ShareRewardKind.FlowerArtFirst)); Assert.False(level.IsEnabled(ShareRewardKind.Cultivation));
        var art = new ShareRewardSettings(FlowerArtFirstEnabled: true);
        Assert.False(art.IsEnabled(ShareRewardKind.LevelUp)); Assert.True(art.IsEnabled(ShareRewardKind.FlowerArtFirst));
        var cultivation = new ShareRewardSettings(CultivationEnabled: true);
        Assert.True(cultivation.IsEnabled(ShareRewardKind.Cultivation)); Assert.False(cultivation.IsEnabled(ShareRewardKind.LevelUp));
        Assert.False(level.IsEnabled((ShareRewardKind)999));
    }

    [Fact]
    public void First_trusted_level_only_baselines_then_single_or_jump_increase_reports_current_level_once()
    {
        var baseline = LevelUpShareObservationRules.Observe(null, 5);
        Assert.True(baseline.Evaluated); Assert.True(baseline.BaselineEstablished); Assert.False(baseline.ObservedIncrease); Assert.Null(baseline.CandidateLevel); Assert.Equal(5, baseline.NextBaselineLevel);
        var same = LevelUpShareObservationRules.Observe(baseline.NextBaselineLevel, 5);
        Assert.True(same.Evaluated); Assert.False(same.ObservedIncrease); Assert.Null(same.CandidateLevel); Assert.Equal(5, same.NextBaselineLevel);
        var up = LevelUpShareObservationRules.Observe(same.NextBaselineLevel, 6);
        Assert.True(up.Evaluated); Assert.False(up.BaselineEstablished); Assert.True(up.ObservedIncrease); Assert.Equal(6, up.CandidateLevel); Assert.Equal(6, up.NextBaselineLevel);
        var repeated = LevelUpShareObservationRules.Observe(up.NextBaselineLevel, 6);
        Assert.False(repeated.ObservedIncrease); Assert.Null(repeated.CandidateLevel); Assert.Equal(6, repeated.NextBaselineLevel);
        var jump = LevelUpShareObservationRules.Observe(repeated.NextBaselineLevel, 9);
        Assert.True(jump.ObservedIncrease); Assert.Equal(9, jump.CandidateLevel); Assert.Equal(9, jump.NextBaselineLevel);
    }

    [Fact]
    public void Regressions_and_invalid_levels_never_create_candidates_or_lower_a_valid_baseline()
    {
        var lower = LevelUpShareObservationRules.Observe(7, 4);
        Assert.True(lower.Evaluated); Assert.False(lower.ObservedIncrease); Assert.Null(lower.CandidateLevel); Assert.Equal(7, lower.NextBaselineLevel); Assert.Equal("share-level-regression-ignored", lower.Reason);
        foreach (var bad in new long?[] { null, 0, -1 })
        {
            var observedInvalid = LevelUpShareObservationRules.Observe(7, bad);
            Assert.False(observedInvalid.Evaluated); Assert.False(observedInvalid.ObservedIncrease); Assert.Null(observedInvalid.CandidateLevel); Assert.Equal(7, observedInvalid.NextBaselineLevel);
            var baselineInvalid = LevelUpShareObservationRules.Observe(bad is <= 0 ? bad.Value : 0, 8);
            Assert.False(baselineInvalid.Evaluated); Assert.False(baselineInvalid.ObservedIncrease); Assert.Null(baselineInvalid.CandidateLevel); Assert.Null(baselineInvalid.NextBaselineLevel);
        }
        var noBaselineInvalidObservation = LevelUpShareObservationRules.Observe(null, 0);
        Assert.False(noBaselineInvalidObservation.Evaluated); Assert.Null(noBaselineInvalidObservation.NextBaselineLevel);
    }
}
