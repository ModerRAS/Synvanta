using System.Text.Json.Nodes;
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

    [Fact]
    public void Settings_parser_accepts_only_missing_or_boolean_fields_and_malformed_input_closes_all_lines()
    {
        Assert.False(ShareRewardSettingsParser.Parse(null).IsValid); Assert.False(ShareRewardSettingsParser.Parse(null).Settings.IsEnabled(ShareRewardKind.LevelUp));
        foreach (var bad in new[] { "[]", "true", "1", "\"true\"", "{\"claimLevelUpShareReward\":\"true\"}", "{\"claimLevelUpShareReward\":1}", "{\"claimFlowerArtFirstShareReward\":null}", "{\"claimCultivationShareReward\":{}}" })
        {
            var parsed = ShareRewardSettingsParser.Parse(JsonNode.Parse(bad));
            Assert.False(parsed.IsValid); Assert.Equal("share-settings-invalid", parsed.Error);
            Assert.False(parsed.Settings.LevelUpEnabled); Assert.False(parsed.Settings.FlowerArtFirstEnabled); Assert.False(parsed.Settings.CultivationEnabled);
        }
        var empty = ShareRewardSettingsParser.Parse(JsonNode.Parse("{}"));
        Assert.True(empty.IsValid); Assert.Null(empty.Error); Assert.False(empty.Settings.LevelUpEnabled); Assert.False(empty.Settings.FlowerArtFirstEnabled); Assert.False(empty.Settings.CultivationEnabled);
        var enabled = ShareRewardSettingsParser.Parse(JsonNode.Parse("""{"claimLevelUpShareReward":true,"claimFlowerArtFirstShareReward":false,"claimCultivationShareReward":true,"ignored":123}"""));
        Assert.True(enabled.IsValid); Assert.True(enabled.Settings.IsEnabled(ShareRewardKind.LevelUp)); Assert.False(enabled.Settings.IsEnabled(ShareRewardKind.FlowerArtFirst)); Assert.True(enabled.Settings.IsEnabled(ShareRewardKind.Cultivation));
        var malformedOne = ShareRewardSettingsParser.Parse(JsonNode.Parse("""{"claimLevelUpShareReward":true,"claimCultivationShareReward":"false"}"""));
        Assert.False(malformedOne.IsValid); Assert.False(malformedOne.Settings.IsEnabled(ShareRewardKind.LevelUp)); Assert.False(malformedOne.Settings.IsEnabled(ShareRewardKind.Cultivation));
    }

    [Fact]
    public void Level_up_eligibility_requires_explicit_enable_strict_increase_known_attempts_no_pending_and_daily_budget()
    {
        var off = ShareRewardSettings.AllDisabled; var on = new ShareRewardSettings(LevelUpEnabled: true);
        Assert.Equal("share-level-disabled", LevelUpShareEligibilityRules.Evaluate(off, 5, 6, 0, [], ShareLedgerPendingState.None, false).Reason);
        Assert.Equal("share-level-disabled", LevelUpShareEligibilityRules.Evaluate(null, 5, 6, 0, [], ShareLedgerPendingState.None, false).Reason);
        var eligible = LevelUpShareEligibilityRules.Evaluate(on, 5, 6, 0, [], ShareLedgerPendingState.None, false);
        Assert.True(eligible.Eligible); Assert.Equal("share-level-candidate-only", eligible.Reason); Assert.Equal(6, eligible.CandidateLevel);
        Assert.False(LevelUpShareEligibilityRules.Evaluate(on, null, 5, 0, [], ShareLedgerPendingState.None, false).Eligible);
        Assert.False(LevelUpShareEligibilityRules.Evaluate(on, 5, 6, 0, [6], ShareLedgerPendingState.None, false).Eligible);
        Assert.Equal("share-level-daily-limit", LevelUpShareEligibilityRules.Evaluate(on, 5, 6, 3, [], ShareLedgerPendingState.None, false).Reason);
        Assert.Equal("share-level-pending-blocks", LevelUpShareEligibilityRules.Evaluate(on, 5, 6, 0, [], ShareLedgerPendingState.Pending, false).Reason);
        Assert.Equal("share-level-pending-blocks", LevelUpShareEligibilityRules.Evaluate(on, 5, 6, 0, [], ShareLedgerPendingState.Unknown, false).Reason);
        Assert.Equal("share-level-cooldown-blocks", LevelUpShareEligibilityRules.Evaluate(on, 5, 6, 0, [], ShareLedgerPendingState.None, true).Reason);
        Assert.Equal("share-level-attempts-unknown", LevelUpShareEligibilityRules.Evaluate(on, 5, 6, 0, null, ShareLedgerPendingState.None, false).Reason);
        Assert.Equal("share-level-attempts-invalid", LevelUpShareEligibilityRules.Evaluate(on, 5, 6, 0, [6, 6], ShareLedgerPendingState.None, false).Reason);
        Assert.Equal("share-level-attempts-invalid", LevelUpShareEligibilityRules.Evaluate(on, 5, 6, 0, [0], ShareLedgerPendingState.None, false).Reason);
        Assert.Equal("share-level-attempt-count-invalid", LevelUpShareEligibilityRules.Evaluate(on, 5, 6, -1, [], ShareLedgerPendingState.None, false).Reason);
        Assert.Equal("share-level-pending-unknown", LevelUpShareEligibilityRules.Evaluate(on, 5, 6, 0, [], (ShareLedgerPendingState)99, false).Reason);
    }
}
