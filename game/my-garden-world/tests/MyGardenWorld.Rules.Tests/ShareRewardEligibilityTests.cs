using MyGardenWorld.Rules.ShareRewards;

namespace MyGardenWorld.Rules.Tests;

public sealed class ShareRewardEligibilityTests
{
    private static readonly ShareRewardSettings Art = new(FlowerArtFirstEnabled: true);
    private static readonly ShareRewardSettings Cultivation = new(CultivationEnabled: true);

    [Fact]
    public void Art_first_requires_made_and_server_received_known_unclaimed_not_attempted_and_stable_lowest_candidate()
    {
        var ok = FlowerArtFirstShareEligibilityRules.Evaluate(Art, [9, 4, 7], [7], [9], ShareLedgerPendingState.None, 0, 0);
        Assert.True(ok.Eligible); Assert.Equal(4, ok.CandidateTargetId); Assert.Equal("share-art-candidate-only", ok.Reason);
        Assert.Equal("share-art-disabled", FlowerArtFirstShareEligibilityRules.Evaluate(ShareRewardSettings.AllDisabled, [4], [], [], ShareLedgerPendingState.None, 0, 0).Reason);
        Assert.Equal("share-art-made-unknown", FlowerArtFirstShareEligibilityRules.Evaluate(Art, null, [], [], ShareLedgerPendingState.None, 0, 0).Reason);
        Assert.Equal("share-art-received-unknown", FlowerArtFirstShareEligibilityRules.Evaluate(Art, [4], null, [], ShareLedgerPendingState.None, 0, 0).Reason);
        Assert.Equal("share-art-attempts-unknown", FlowerArtFirstShareEligibilityRules.Evaluate(Art, [4], [], null, ShareLedgerPendingState.None, 0, 0).Reason);
        Assert.Equal("share-art-no-candidate", FlowerArtFirstShareEligibilityRules.Evaluate(Art, [4, 7], [4], [7], ShareLedgerPendingState.None, 0, 0).Reason);
        Assert.Equal("share-art-no-candidate", FlowerArtFirstShareEligibilityRules.Evaluate(Art, [], [], [], ShareLedgerPendingState.None, 0, 0).Reason);
        Assert.Equal("share-art-run-limit", FlowerArtFirstShareEligibilityRules.Evaluate(Art, [4], [], [], ShareLedgerPendingState.None, 1, 0).Reason);
        Assert.Equal("share-art-daily-limit", FlowerArtFirstShareEligibilityRules.Evaluate(Art, [4], [], [], ShareLedgerPendingState.None, 0, 5).Reason);
        Assert.Equal("share-art-pending-blocks", FlowerArtFirstShareEligibilityRules.Evaluate(Art, [4], [], [], ShareLedgerPendingState.Pending, 0, 0).Reason);
        Assert.Equal("share-art-observations-invalid".Replace("observations", "attempts"), FlowerArtFirstShareEligibilityRules.Evaluate(Art, [4], [], [0], ShareLedgerPendingState.None, 0, 0).Reason);
        Assert.Equal("share-art-attempt-count-invalid", FlowerArtFirstShareEligibilityRules.Evaluate(Art, [4], [], [], ShareLedgerPendingState.None, -1, 0).Reason);
    }

    [Fact]
    public void Cultivation_requires_exact_status_two_and_unclaimed_zero_uses_stable_lowest_and_enforces_caps_and_cooldown()
    {
        CultivationShareObservation[] rows =
        [
            new(30, 2, 0),
            new(10, 2, 0),
            new(11, 1, 0),
            new(12, 2, 1),
            new(13, 2, null),
            new(14, 3, 0),
        ];
        var ok = CultivationShareEligibilityRules.Evaluate(Cultivation, rows, [30], ShareLedgerPendingState.None, 0, 0, false);
        Assert.True(ok.Eligible); Assert.Equal(10, ok.CandidateTargetId);
        Assert.Equal("share-cultivation-disabled", CultivationShareEligibilityRules.Evaluate(ShareRewardSettings.AllDisabled, rows, [], ShareLedgerPendingState.None, 0, 0, false).Reason);
        Assert.Equal("share-cultivation-cooldown-blocks", CultivationShareEligibilityRules.Evaluate(Cultivation, rows, [], ShareLedgerPendingState.None, 0, 0, true).Reason);
        Assert.Equal("share-cultivation-run-limit", CultivationShareEligibilityRules.Evaluate(Cultivation, rows, [], ShareLedgerPendingState.None, 1, 0, false).Reason);
        Assert.Equal("share-cultivation-daily-limit", CultivationShareEligibilityRules.Evaluate(Cultivation, rows, [], ShareLedgerPendingState.None, 0, 3, false).Reason);
        Assert.Equal("share-cultivation-observations-unknown", CultivationShareEligibilityRules.Evaluate(Cultivation, null, [], ShareLedgerPendingState.None, 0, 0, false).Reason);
        Assert.Equal("share-cultivation-attempts-unknown", CultivationShareEligibilityRules.Evaluate(Cultivation, rows, null, ShareLedgerPendingState.None, 0, 0, false).Reason);
        Assert.Equal("share-cultivation-no-candidate", CultivationShareEligibilityRules.Evaluate(Cultivation, [new(11, 1, 0), new(12, 2, 1)], [], ShareLedgerPendingState.None, 0, 0, false).Reason);
        Assert.Equal("share-cultivation-pending-blocks", CultivationShareEligibilityRules.Evaluate(Cultivation, rows, [], ShareLedgerPendingState.Pending, 0, 0, false).Reason);
    }

    [Fact]
    public void Malformed_duplicate_or_nonpositive_identifiers_never_produce_a_candidate()
    {
        CultivationShareObservation[] duplicate = [new(10, 2, 0), new(10, 2, 0)];
        Assert.Equal("share-cultivation-observations-invalid", CultivationShareEligibilityRules.Evaluate(Cultivation, duplicate, [], ShareLedgerPendingState.None, 0, 0, false).Reason);
        Assert.Equal("share-cultivation-observations-invalid", CultivationShareEligibilityRules.Evaluate(Cultivation, [new(0, 2, 0)], [], ShareLedgerPendingState.None, 0, 0, false).Reason);
        Assert.Equal("share-cultivation-attempts-invalid", CultivationShareEligibilityRules.Evaluate(Cultivation, [new(10, 2, 0)], [5, 5], ShareLedgerPendingState.None, 0, 0, false).Reason);
        Assert.Equal("share-art-attempts-invalid", FlowerArtFirstShareEligibilityRules.Evaluate(Art, [4], [], [0], ShareLedgerPendingState.None, 0, 0).Reason);
        Assert.Equal("share-art-made-invalid", FlowerArtFirstShareEligibilityRules.Evaluate(Art, [4, 4], [], [], ShareLedgerPendingState.None, 0, 0).Reason);
        Assert.Equal(1800000, CultivationShareEligibilityRules.FailureCooldownMilliseconds);
    }
}
