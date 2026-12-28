using MyGardenWorld.Rules.Pearl;

namespace MyGardenWorld.Rules.Tests;

public sealed class PearlHireReceiptRulesTests
{
    [Fact]
    public void matching_labor_uid_with_positive_end_confirms_and_keeps_round_open()
    {
        var report = PearlHireReceiptRules.Evaluate(42, 10, 9, 42, 1_800_000_000, false);
        Assert.True(report.Confirmed);
        Assert.Equal(PearlHireReceiptRules.ReasonConfirmedLaborUid, report.Reason);
        Assert.False(report.ShouldStopRound);
        Assert.Equal(42, report.AfterLaborUid);
    }

    [Fact]
    public void ledger_deduction_of_exactly_one_with_positive_end_confirms_without_labor_uid()
    {
        var report = PearlHireReceiptRules.Evaluate(7, 6, 5, null, 1_800_000_000, false);
        Assert.True(report.Confirmed);
        Assert.Equal(PearlHireReceiptRules.ReasonConfirmedLedger, report.Reason);
        Assert.False(report.ShouldStopRound);
    }

    [Fact]
    public void different_labor_uid_is_a_mismatch_and_stops_the_round()
    {
        var report = PearlHireReceiptRules.Evaluate(42, 10, 9, 43, 1_800_000_000, false);
        Assert.False(report.Confirmed);
        Assert.Equal(PearlHireReceiptRules.ReasonLaborUidMismatch, report.Reason);
        Assert.True(report.ShouldStopRound);
    }

    [Fact]
    public void server_shortage_stops_the_round_even_with_matching_labor_uid()
    {
        var report = PearlHireReceiptRules.Evaluate(42, 10, 9, 42, 1_800_000_000, true);
        Assert.False(report.Confirmed);
        Assert.Equal(PearlHireReceiptRules.ReasonShortage, report.Reason);
        Assert.True(report.ShouldStopRound);
    }

    [Fact]
    public void matching_uid_without_positive_end_is_pending()
    {
        var report = PearlHireReceiptRules.Evaluate(42, 10, 9, 42, 0, false);
        Assert.False(report.Confirmed);
        Assert.Equal(PearlHireReceiptRules.ReasonPendingLaborState, report.Reason);
        Assert.True(report.ShouldStopRound);
    }

    [Fact]
    public void unknown_counts_without_labor_uid_is_pending()
    {
        var report = PearlHireReceiptRules.Evaluate(42, null, null, null, 1_800_000_000, false);
        Assert.False(report.Confirmed);
        Assert.Equal(PearlHireReceiptRules.ReasonPendingCountUnknown, report.Reason);
        Assert.True(report.ShouldStopRound);
    }

    [Fact]
    public void unchanged_count_without_labor_uid_is_pending_no_deduction()
    {
        var report = PearlHireReceiptRules.Evaluate(42, 10, 10, null, 1_800_000_000, false);
        Assert.False(report.Confirmed);
        Assert.Equal(PearlHireReceiptRules.ReasonPendingNoDeduction, report.Reason);
        Assert.True(report.ShouldStopRound);
    }

    [Fact]
    public void deduction_by_more_than_one_is_not_confirmed_by_ledger_path()
    {
        var report = PearlHireReceiptRules.Evaluate(42, 10, 8, null, 1_800_000_000, false);
        Assert.False(report.Confirmed);
        Assert.Equal(PearlHireReceiptRules.ReasonPendingNoDeduction, report.Reason);
    }

    [Fact]
    public void invalid_baseline_or_negative_inputs_are_rejected()
    {
        Assert.Equal(PearlHireReceiptRules.ReasonInvalidBaseline,
            PearlHireReceiptRules.Evaluate(null, 10, 9, 42, 1_800_000_000, false).Reason);
        Assert.Equal(PearlHireReceiptRules.ReasonInvalidBaseline,
            PearlHireReceiptRules.Evaluate(0, 10, 9, 42, 1_800_000_000, false).Reason);
        Assert.Equal(PearlHireReceiptRules.ReasonInvalidBaseline,
            PearlHireReceiptRules.Evaluate(42, -1, 9, 42, 1_800_000_000, false).Reason);
        Assert.Equal(PearlHireReceiptRules.ReasonInvalidBaseline,
            PearlHireReceiptRules.Evaluate(42, 10, 9, 42, -5, false).Reason);
    }
}
