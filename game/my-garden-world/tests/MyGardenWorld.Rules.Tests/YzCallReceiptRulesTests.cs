using MyGardenWorld.Rules.ActivityRewards;

namespace MyGardenWorld.Rules.Tests;

public sealed class YzCallReceiptRulesTests
{
    private static readonly DateOnly Period = new(2026, 12, 27);

    private static YzCallAttemptLedger ReservedLedger()
        => YzCallAttemptRules.Reserve(YzCallAttemptLedger.Empty, 1, new YzCallAttemptKey(11001, Period)).State;

    [Fact]
    public void Granted_receipt_on_reserved_attempt_confirms()
    {
        var receipt = new YzCallReceiptRules.YzCallReceipt(11001, Period, YzCallReceiptRules.GrantedOutcome, "r-1");
        Assert.Equal(YzCallReceiptRules.ReceiptEvaluation.Confirmed, YzCallReceiptRules.Evaluate(ReservedLedger(), receipt));
    }

    [Fact]
    public void Rejected_receipt_fails_and_unrecorded_target_is_indeterminate()
    {
        var rejected = new YzCallReceiptRules.YzCallReceipt(11001, Period, YzCallReceiptRules.RejectedOutcome, "r-2");
        Assert.Equal(YzCallReceiptRules.ReceiptEvaluation.Failed, YzCallReceiptRules.Evaluate(ReservedLedger(), rejected));
        var orphan = new YzCallReceiptRules.YzCallReceipt(9999, Period, YzCallReceiptRules.GrantedOutcome, "r-3");
        Assert.Equal(YzCallReceiptRules.ReceiptEvaluation.Indeterminate, YzCallReceiptRules.Evaluate(ReservedLedger(), orphan));
    }

    [Fact]
    public void Codec_round_trips_and_rejects_bad_shapes()
    {
        var receipt = new YzCallReceiptRules.YzCallReceipt(11001, Period, YzCallReceiptRules.GrantedOutcome, "r-1");
        var json = YzCallReceiptRules.SerializeReceipt(receipt);
        Assert.True(YzCallReceiptRules.TryReadReceipt(json, out var back, out _));
        Assert.Equal(receipt, back);
        Assert.False(YzCallReceiptRules.TryReadReceipt("{\"version\":2,\"batchId\":11001,\"period\":\"2026-12-27\",\"outcome\":\"granted\",\"receiptId\":\"r-1\"}", out _, out _));
        Assert.False(YzCallReceiptRules.TryReadReceipt("{\"version\":1,\"batchId\":11001,\"period\":\"2026-12-27\",\"outcome\":\"pending\",\"receiptId\":\"r-1\"}", out _, out _));
        Assert.False(YzCallReceiptRules.TryReadReceipt("{\"version\":1,\"batchId\":11001,\"period\":\"2026-12-27\",\"outcome\":\"granted\",\"receiptId\":\"\"}", out _, out _));
        Assert.False(YzCallReceiptRules.TryReadReceipt("{\"version\":1,\"batchId\":11001,\"period\":\"2026-12-27\",\"outcome\":\"granted\",\"receiptId\":\"r-1\",\"extra\":1}", out _, out _));
        Assert.Equal(YzCallReceiptRules.ReceiptEvaluation.Invalid, YzCallReceiptRules.Evaluate(null, receipt));
    }
}
