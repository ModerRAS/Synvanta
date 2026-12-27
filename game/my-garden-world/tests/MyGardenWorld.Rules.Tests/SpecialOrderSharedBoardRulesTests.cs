using MyGardenWorld.Rules.SpecialOrders;

namespace MyGardenWorld.Rules.Tests;

public sealed class SpecialOrderSharedBoardRulesTests
{
    private static SpecialOrderSharedBoardFacts Facts(long board = 0, long flowers = 0, long used = 0, long satin = 0, long decorate = 0, long satinCap = 120, long decorateCap = 120, long target = 200, long videoCap = 3) => new(board, flowers, used, satin, decorate, satinCap, decorateCap, target, videoCap);

    [Fact]
    public void Defaults_allow_all_candidate_families_and_only_exact_49_or_99_blocks_every_family()
    {
        var d = SpecialOrderSharedBoardRules.Evaluate(Facts()); Assert.True(d.SatinCandidateAllowed); Assert.True(d.DecorateCandidateAllowed); Assert.True(d.VideoCandidateAllowed); Assert.Equal("satin-candidate-further-checks", d.SatinReason); Assert.Equal("decorate-candidate-further-checks", d.DecorateReason); Assert.Equal("video-candidate-further-checks", d.VideoReason);
        foreach (var board in new long[] { 0, 48, 50, 98, 100, long.MaxValue }) { var open = SpecialOrderSharedBoardRules.Evaluate(Facts(board: board, flowers: 0, satin: 0, decorate: 0)); Assert.True(open.SatinCandidateAllowed); Assert.True(open.DecorateCandidateAllowed); Assert.True(open.VideoCandidateAllowed); }
        foreach (var board in new long[] { 49, 99 }) { var stop = SpecialOrderSharedBoardRules.Evaluate(Facts(board: board)); Assert.False(stop.SatinCandidateAllowed); Assert.False(stop.DecorateCandidateAllowed); Assert.False(stop.VideoCandidateAllowed); Assert.Equal("shared-board-stop-point", stop.SatinReason); Assert.Equal("shared-board-stop-point", stop.DecorateReason); Assert.Equal("shared-board-stop-point", stop.VideoReason); }
        Assert.All(new[] { SpecialOrderSharedBoardRules.Evaluate(null) }, d => { Assert.False(d.SatinCandidateAllowed); Assert.False(d.DecorateCandidateAllowed); Assert.False(d.VideoCandidateAllowed); Assert.Equal("shared-board-facts-invalid", d.VideoReason); });
    }

    [Fact]
    public void Flower_target_and_per_kind_limits_block_only_flowers_while_video_round_cap_blocks_only_video()
    {
        var atFlowerBoundary = SpecialOrderSharedBoardRules.Evaluate(Facts(flowers: 199, satin: 119, decorate: 119)); Assert.True(atFlowerBoundary.SatinCandidateAllowed); Assert.True(atFlowerBoundary.DecorateCandidateAllowed); Assert.True(atFlowerBoundary.VideoCandidateAllowed);
        var targetReached = SpecialOrderSharedBoardRules.Evaluate(Facts(flowers: 200, used: 2)); Assert.False(targetReached.SatinCandidateAllowed); Assert.False(targetReached.DecorateCandidateAllowed); Assert.True(targetReached.VideoCandidateAllowed); Assert.Equal("flower-daily-target-reached", targetReached.SatinReason); Assert.Equal("flower-daily-target-reached", targetReached.DecorateReason); Assert.Equal("video-candidate-further-checks", targetReached.VideoReason);
        var satinReached = SpecialOrderSharedBoardRules.Evaluate(Facts(flowers: 10, used: 2, satin: 120, decorate: 119)); Assert.False(satinReached.SatinCandidateAllowed); Assert.True(satinReached.DecorateCandidateAllowed); Assert.True(satinReached.VideoCandidateAllowed); Assert.Equal("satin-daily-limit-reached", satinReached.SatinReason);
        var decorateReached = SpecialOrderSharedBoardRules.Evaluate(Facts(flowers: 10, used: 2, satin: 119, decorate: 120)); Assert.True(decorateReached.SatinCandidateAllowed); Assert.False(decorateReached.DecorateCandidateAllowed); Assert.Equal("decorate-daily-limit-reached", decorateReached.DecorateReason);
        var videoReached = SpecialOrderSharedBoardRules.Evaluate(Facts(flowers: 10, used: 3, satin: 10, decorate: 10)); Assert.True(videoReached.SatinCandidateAllowed); Assert.True(videoReached.DecorateCandidateAllowed); Assert.False(videoReached.VideoCandidateAllowed); Assert.Equal("video-round-cap-reached", videoReached.VideoReason);
        var targetOff = SpecialOrderSharedBoardRules.Evaluate(Facts(flowers: 1000, target: 0)); Assert.True(targetOff.SatinCandidateAllowed); Assert.True(targetOff.DecorateCandidateAllowed);
        var disabled = SpecialOrderSharedBoardRules.Evaluate(Facts(satinCap: 0, decorateCap: 0, used: 0, videoCap: 1)); Assert.False(disabled.SatinCandidateAllowed); Assert.False(disabled.DecorateCandidateAllowed); Assert.True(disabled.VideoCandidateAllowed); Assert.Equal("satin-daily-limit-disabled", disabled.SatinReason); Assert.Equal("decorate-daily-limit-disabled", disabled.DecorateReason);
        var noVideo = SpecialOrderSharedBoardRules.Evaluate(Facts(videoCap: 0)); Assert.False(noVideo.VideoCandidateAllowed); Assert.True(noVideo.SatinCandidateAllowed); Assert.True(noVideo.DecorateCandidateAllowed);
        Assert.True(SpecialOrderSharedBoardRules.Evaluate(Facts(satinCap: long.MaxValue, satin: long.MaxValue - 1, decorateCap: long.MaxValue, decorate: long.MaxValue - 1, target: 1000, videoCap: 5, used: 4)).SatinCandidateAllowed);
    }

    [Fact]
    public void Invalid_or_inconsistent_budget_facts_fail_closed_for_every_family()
    {
        var cases = new SpecialOrderSharedBoardFacts[] {
            Facts(board: -1), Facts(flowers: -1), Facts(used: -1), Facts(satin: -1), Facts(decorate: -1), Facts(satinCap: -1), Facts(decorateCap: -1), Facts(target: -1), Facts(target: 1001), Facts(videoCap: -1), Facts(videoCap: 6), Facts(used: 4, videoCap: 3), Facts(used: 1, videoCap: 0)
        };
        foreach (var f in cases) { var d = SpecialOrderSharedBoardRules.Evaluate(f); Assert.False(d.SatinCandidateAllowed); Assert.False(d.DecorateCandidateAllowed); Assert.False(d.VideoCandidateAllowed); Assert.Equal("shared-board-facts-invalid", d.SatinReason); Assert.Equal("shared-board-facts-invalid", d.DecorateReason); Assert.Equal("shared-board-facts-invalid", d.VideoReason); }
    }
}
