using MyGardenWorld.Rules.PalaceOrders;

namespace MyGardenWorld.Rules.Tests;

public sealed class PalaceOrderSelectionRulesTests
{
    private static PalaceOrderSelectionCandidate C(long id, PalaceOrderFact daily = PalaceOrderFact.Yes, PalaceOrderFact? done = null, PalaceOrderFact? fields = null, long qty = 20, string source = "source-A") => new(id, source, qty, fields ?? PalaceOrderFact.Yes, done ?? PalaceOrderFact.No, daily);

    [Fact]
    public void Chooses_smallest_positive_order_id_among_daily_unfinished_validated_candidates_not_input_order()
    {
        var input = new[] { C(802), C(801), C(803, daily: PalaceOrderFact.No), C(800, done: PalaceOrderFact.Yes) }; var decision = PalaceOrderSelectionRules.SelectForDailyCompletion(input); Assert.Equal(PalaceOrderSelectionStatus.Selected, decision.Status); Assert.Equal("palace-order-selection-smallest-daily-order-id", decision.Reason); Assert.Equal(801, decision.Selected!.OrderId); Assert.Equal("source-A", decision.Selected.SourceKey); Assert.Equal(20, decision.Selected.RequiredQuantity); Assert.Equal(new long[] { 802, 801, 803, 800 }, input.Select(x => x.OrderId));
        var multi = PalaceOrderSelectionRules.SelectForDailyCompletion(new[] { C(900, source: "srcZ"), C(100, source: "srcA", qty: 7) }); Assert.Equal(100, multi.Selected!.OrderId); Assert.Equal("srcA", multi.Selected.SourceKey); Assert.Equal(7, multi.Selected.RequiredQuantity);
        var none = PalaceOrderSelectionRules.SelectForDailyCompletion(new[] { C(1, daily: PalaceOrderFact.No), C(2, done: PalaceOrderFact.Yes) }); Assert.Equal(PalaceOrderSelectionStatus.NoneEligible, none.Status); Assert.Equal("palace-order-selection-none-daily-eligible", none.Reason); Assert.Null(none.Selected);
        var empty = PalaceOrderSelectionRules.SelectForDailyCompletion(Array.Empty<PalaceOrderSelectionCandidate>()); Assert.Equal(PalaceOrderSelectionStatus.NoneEligible, empty.Status); Assert.Null(empty.Selected); Assert.NotEqual(PalaceOrderSelectionStatus.Selected, empty.Status);
    }

    [Fact]
    public void Unknown_incomplete_malformed_or_null_candidate_blocks_whole_selection_instead_of_being_skipped()
    {
        foreach (var d in new[] { PalaceOrderSelectionRules.SelectForDailyCompletion(null), PalaceOrderSelectionRules.SelectForDailyCompletion(new PalaceOrderSelectionCandidate[] { C(1), null! }), PalaceOrderSelectionRules.SelectForDailyCompletion(new[] { C(1, fields: PalaceOrderFact.No) }), PalaceOrderSelectionRules.SelectForDailyCompletion(new[] { C(1, fields: PalaceOrderFact.Unknown) }), PalaceOrderSelectionRules.SelectForDailyCompletion(new[] { C(1, daily: PalaceOrderFact.Unknown) }), PalaceOrderSelectionRules.SelectForDailyCompletion(new[] { C(1, done: PalaceOrderFact.Unknown) }), PalaceOrderSelectionRules.SelectForDailyCompletion(new[] { C(1, daily: (PalaceOrderFact)99) }) }) { Assert.Equal(PalaceOrderSelectionStatus.Unknown, d.Status); Assert.Null(d.Selected); }
        Assert.Equal("palace-order-selection-candidates-missing", PalaceOrderSelectionRules.SelectForDailyCompletion(null).Reason); Assert.Equal("palace-order-selection-candidate-invalid", PalaceOrderSelectionRules.SelectForDailyCompletion(new PalaceOrderSelectionCandidate[] { C(1), null! }).Reason); Assert.Equal("palace-order-selection-fields-incomplete", PalaceOrderSelectionRules.SelectForDailyCompletion(new[] { C(1, fields: PalaceOrderFact.No) }).Reason); Assert.Equal("palace-order-selection-fields-unknown", PalaceOrderSelectionRules.SelectForDailyCompletion(new[] { C(1, fields: PalaceOrderFact.Unknown) }).Reason); Assert.Equal("palace-order-selection-daily-unknown", PalaceOrderSelectionRules.SelectForDailyCompletion(new[] { C(1, daily: PalaceOrderFact.Unknown) }).Reason); Assert.Equal("palace-order-selection-completed-unknown", PalaceOrderSelectionRules.SelectForDailyCompletion(new[] { C(1, done: PalaceOrderFact.Unknown) }).Reason);
        var withUnknown = PalaceOrderSelectionRules.SelectForDailyCompletion(new[] { C(1), C(2, fields: PalaceOrderFact.No) }); Assert.Equal(PalaceOrderSelectionStatus.Unknown, withUnknown.Status); Assert.Null(withUnknown.Selected);
        Assert.Equal("palace-order-selection-candidate-invalid", PalaceOrderSelectionRules.SelectForDailyCompletion(new[] { C(1, daily: (PalaceOrderFact)99) }).Reason);
    }

    [Fact]
    public void Duplicate_order_ids_or_invalid_target_fields_source_or_quantity_are_unknown_even_with_a_valid_candidate_present()
    {
        var dup = PalaceOrderSelectionRules.SelectForDailyCompletion(new[] { C(1), C(1, source: "source-B") }); Assert.Equal(PalaceOrderSelectionStatus.Unknown, dup.Status); Assert.Equal("palace-order-selection-duplicate-order-id", dup.Reason); Assert.Null(dup.Selected);
        Assert.Equal("palace-order-selection-duplicate-order-id", PalaceOrderSelectionRules.SelectForDailyCompletion(new[] { C(1), C(1) }).Reason); Assert.Equal("palace-order-selection-duplicate-order-id", PalaceOrderSelectionRules.SelectForDailyCompletion(new[] { C(1, daily: PalaceOrderFact.No), C(1, done: PalaceOrderFact.Yes) }).Reason);
        foreach (var bad in new[] { C(0), C(-1), C(1, qty: 0), C(1, qty: -1), C(1, source: ""), C(1, source: " \t"), C(1, source: null!) }) { var d = PalaceOrderSelectionRules.SelectForDailyCompletion(new[] { C(2), bad }); Assert.Equal(PalaceOrderSelectionStatus.Unknown, d.Status); Assert.Equal("palace-order-selection-candidate-invalid", d.Reason); Assert.Null(d.Selected); }
        var ok = PalaceOrderSelectionRules.SelectForDailyCompletion(new[] { C(5, done: PalaceOrderFact.No, daily: PalaceOrderFact.Yes, fields: PalaceOrderFact.Yes, qty: long.MaxValue) }); Assert.Equal(PalaceOrderSelectionStatus.Selected, ok.Status); Assert.Equal(5, ok.Selected!.OrderId);
    }
}
