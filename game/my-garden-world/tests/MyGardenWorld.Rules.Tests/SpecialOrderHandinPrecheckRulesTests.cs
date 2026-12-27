using MyGardenWorld.Rules.PalaceOrders;
using MyGardenWorld.Rules.SpecialOrders;

namespace MyGardenWorld.Rules.Tests;

public sealed class SpecialOrderHandinPrecheckRulesTests
{
    private static readonly SpecialOrderSubmissionPolicy On = new(true);
    private static SpecialOrderSubmissionEvidence Ready(SpecialOrderKind kind = SpecialOrderKind.Satin) => new(kind, true, PalaceOrderFact.Yes, PalaceOrderFact.Yes, PalaceOrderFact.No, 20, 20, false, true, true, false);
    private static SpecialOrderFingerprint Fp(long npc = 1) => SpecialOrderStockFreezeRules.TryCreateFingerprint(npc, 2, 3, 1000, new long[] { 10, 20 })!;
    private static SpecialOrderStockFreeze? Freeze(long observed = 3) => SpecialOrderStockFreezeRules.TryRecordShortage(Fp(), 10, observed);
    private static SpecialOrderSharedBoardFacts Board(long board = 0, long flowers = 0, long used = 0, long satin = 0, long decorate = 0) => new(board, flowers, used, satin, decorate);

    [Fact]
    public void All_explicit_nonvideo_facts_must_pass_and_green_precheck_is_only_a_further_checks_candidate()
    {
        var satin = SpecialOrderHandinPrecheckRules.Evaluate(On, Ready(), null, null, null, Board()); Assert.True(satin.Eligible); Assert.Equal("special-order-handin-precheck-further-checks-candidate", satin.Reason);
        var decorate = SpecialOrderHandinPrecheckRules.Evaluate(On, Ready(SpecialOrderKind.Decorate), null, Fp(), 999, Board(satin: 120)); Assert.True(decorate.Eligible); Assert.Equal(satin.Reason, decorate.Reason);
        Assert.Equal("special-order-policy-missing", SpecialOrderHandinPrecheckRules.Evaluate(null, Ready(), Freeze(), Fp(), 0, null).Reason); Assert.Equal("special-order-submission-disabled", SpecialOrderHandinPrecheckRules.Evaluate(new(), Ready(), Freeze(), Fp(), 0, null).Reason); Assert.Equal("special-order-evidence-missing", SpecialOrderHandinPrecheckRules.Evaluate(On, null, Freeze(), Fp(), 0, null).Reason);
        Assert.Equal("special-order-video-or-unknown-not-handin-eligible", SpecialOrderHandinPrecheckRules.Evaluate(On, Ready() with { IsVideo = PalaceOrderFact.Yes }, null, null, null, Board()).Reason); Assert.Equal("special-order-video-or-unknown-not-handin-eligible", SpecialOrderHandinPrecheckRules.Evaluate(On, Ready() with { IsVideo = PalaceOrderFact.Unknown }, null, null, null, Board()).Reason);
        Assert.Equal("special-order-cannot-finish-or-unknown", SpecialOrderHandinPrecheckRules.Evaluate(On, Ready() with { CanFinish = PalaceOrderFact.Unknown }, null, null, null, Board()).Reason); Assert.Equal("special-order-inventory-insufficient", SpecialOrderHandinPrecheckRules.Evaluate(On, Ready() with { AvailableInventory = 19 }, null, null, null, Board()).Reason);
        Assert.Equal("special-order-stock-rejection-freeze", SpecialOrderHandinPrecheckRules.Evaluate(On, Ready() with { StockRejectionFreezeActive = true }, null, null, null, Board()).Reason); Assert.Equal("special-order-shared-board-budget-blocks", SpecialOrderHandinPrecheckRules.Evaluate(On, Ready() with { SharedOrderBoardBudgetAllows = false }, null, null, null, Board()).Reason); Assert.Equal("special-order-session-or-experience-guard-blocks", SpecialOrderHandinPrecheckRules.Evaluate(On, Ready() with { SessionAndExperienceGuardAllows = false }, null, null, null, Board()).Reason); Assert.Equal("special-order-pending-blocks", SpecialOrderHandinPrecheckRules.Evaluate(On, Ready() with { PendingBlocks = true }, null, null, null, Board()).Reason);
    }

    [Fact]
    public void Fresh_freeze_evaluation_can_still_block_or_release_even_when_prior_evidence_boolean_said_no_freeze()
    {
        var blocked = SpecialOrderHandinPrecheckRules.Evaluate(On, Ready(), Freeze(3), Fp(), 3, Board()); Assert.False(blocked.Eligible); Assert.Equal("special-stock-inventory-not-above-error", blocked.Reason);
        var low = SpecialOrderHandinPrecheckRules.Evaluate(On, Ready(), Freeze(3), Fp(), 0, Board()); Assert.False(low.Eligible); Assert.Equal("special-stock-inventory-not-above-error", low.Reason);
        var unknown = SpecialOrderHandinPrecheckRules.Evaluate(On, Ready(), Freeze(3), Fp(), null, Board()); Assert.False(unknown.Eligible); Assert.Equal("special-stock-inventory-unknown-conservative", unknown.Reason);
        var changed = SpecialOrderHandinPrecheckRules.Evaluate(On, Ready(), Freeze(3), Fp(npc: 9), 0, Board()); Assert.True(changed.Eligible); Assert.Equal("special-order-handin-precheck-further-checks-candidate", changed.Reason);
        var recovered = SpecialOrderHandinPrecheckRules.Evaluate(On, Ready(), Freeze(3), Fp(), 4, Board()); Assert.True(recovered.Eligible); Assert.Equal("special-order-handin-precheck-further-checks-candidate", recovered.Reason);
    }

    [Fact]
    public void Shared_board_checks_only_the_handin_kind_and_video_budget_never_gates_handins()
    {
        var satinCapped = SpecialOrderHandinPrecheckRules.Evaluate(On, Ready(), null, null, null, Board(satin: 120)); Assert.False(satinCapped.Eligible); Assert.Equal("satin-daily-limit-reached", satinCapped.Reason);
        var decorateCapped = SpecialOrderHandinPrecheckRules.Evaluate(On, Ready(SpecialOrderKind.Decorate), null, null, null, Board(decorate: 120)); Assert.False(decorateCapped.Eligible); Assert.Equal("decorate-daily-limit-reached", decorateCapped.Reason);
        var target = SpecialOrderHandinPrecheckRules.Evaluate(On, Ready(), null, null, null, Board(flowers: 200)); Assert.False(target.Eligible); Assert.Equal("flower-daily-target-reached", target.Reason);
        var stop = SpecialOrderHandinPrecheckRules.Evaluate(On, Ready(SpecialOrderKind.Decorate), null, null, null, Board(board: 99, used: 3)); Assert.False(stop.Eligible); Assert.Equal("shared-board-stop-point", stop.Reason);
        var videoCapFull = SpecialOrderHandinPrecheckRules.Evaluate(On, Ready(), null, null, null, Board(used: 3)); Assert.True(videoCapFull.Eligible); Assert.Equal("special-order-handin-precheck-further-checks-candidate", videoCapFull.Reason);
        var noFacts = SpecialOrderHandinPrecheckRules.Evaluate(On, Ready(), null, null, null, null); Assert.False(noFacts.Eligible); Assert.Equal("shared-board-facts-invalid", noFacts.Reason);
        var badVideoConfig = SpecialOrderHandinPrecheckRules.Evaluate(On, Ready(), null, null, null, new SpecialOrderSharedBoardFacts(0, 0, 0, 0, 0, VideoCandidateCap: 6)); Assert.False(badVideoConfig.Eligible); Assert.Equal("shared-board-facts-invalid", badVideoConfig.Reason);
    }
}
