using MyGardenWorld.Rules.Mail;

namespace MyGardenWorld.Rules.Tests;

public sealed class MailReceiptRulesTests
{
    private static MailAttemptLedger ReservedLedger(long msId, long allId) =>
        MailAttemptRules.Reserve(MailAttemptLedger.Empty, 1, new MailAttemptKey(msId, allId)).State;

    [Fact]
    public void Granted_receipt_for_recorded_identity_confirms_and_rejected_fails()
    {
        var ledger = ReservedLedger(42, 0);
        Assert.Equal(MailReceiptRules.ReceiptEvaluation.Confirmed,
            MailReceiptRules.Evaluate(ledger, new MailReceiptRules.MailReceipt(42, 0, MailReceiptRules.GrantedOutcome, "r-1")));
        Assert.Equal(MailReceiptRules.ReceiptEvaluation.Failed,
            MailReceiptRules.Evaluate(ledger, new MailReceiptRules.MailReceipt(42, 0, MailReceiptRules.RejectedOutcome, "r-2")));
        Assert.Equal(MailReceiptRules.ReceiptEvaluation.Confirmed,
            MailReceiptRules.Evaluate(ReservedLedger(0, 7), new MailReceiptRules.MailReceipt(0, 7, MailReceiptRules.GrantedOutcome, "r-3")));
    }

    [Fact]
    public void Unrecorded_identity_is_indeterminate_and_bad_inputs_are_invalid()
    {
        var ledger = ReservedLedger(42, 0);
        Assert.Equal(MailReceiptRules.ReceiptEvaluation.Indeterminate,
            MailReceiptRules.Evaluate(ledger, new MailReceiptRules.MailReceipt(43, 0, MailReceiptRules.GrantedOutcome, "r-1")));
        Assert.Equal(MailReceiptRules.ReceiptEvaluation.Invalid, MailReceiptRules.Evaluate(null, new MailReceiptRules.MailReceipt(42, 0, MailReceiptRules.GrantedOutcome, "r-1")));
        Assert.Equal(MailReceiptRules.ReceiptEvaluation.Invalid, MailReceiptRules.Evaluate(ledger, null));
    }

    [Fact]
    public void Receipt_serializes_round_trip_and_strict_reader_rejects_bad_shapes()
    {
        var receipt = new MailReceiptRules.MailReceipt(42, 0, MailReceiptRules.GrantedOutcome, "r-1");
        var json = MailReceiptRules.SerializeReceipt(receipt);
        Assert.True(MailReceiptRules.TryReadReceipt(json, out var back, out _));
        Assert.Equal(receipt, back);
        Assert.False(MailReceiptRules.TryReadReceipt("{\"version\":2,\"msId\":42,\"allId\":0,\"outcome\":\"granted\",\"receiptId\":\"r\"}", out _, out _));
        Assert.False(MailReceiptRules.TryReadReceipt("{\"version\":1,\"msId\":0,\"allId\":0,\"outcome\":\"granted\",\"receiptId\":\"r\"}", out _, out _));
        Assert.False(MailReceiptRules.TryReadReceipt("{\"version\":1,\"msId\":42,\"allId\":0,\"outcome\":\"pending\",\"receiptId\":\"r\"}", out _, out _));
        Assert.False(MailReceiptRules.TryReadReceipt("{\"version\":1,\"msId\":42,\"allId\":0,\"outcome\":\"granted\"}", out _, out _));
        Assert.False(MailReceiptRules.TryReadReceipt("not-json", out _, out _));
    }
}