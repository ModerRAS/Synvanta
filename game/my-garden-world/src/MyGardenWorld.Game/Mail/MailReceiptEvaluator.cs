using MyGardenWorld.Rules.Mail;

namespace MyGardenWorld.Game.Mail;

/// <summary>
/// Read-only receipt evaluator over the durable mail attempt file store. Decodes a receipt, evaluates it
/// against the stored ledger and reports the verdict without writing anything, marking attempts or
/// sending requests. A missing store evaluates against an empty ledger; an invalid stored state yields
/// Indeterminate.
/// </summary>
public static class MailReceiptEvaluator
{
    public sealed record EvaluationResult(MailReceiptRules.ReceiptEvaluation Verdict, MailReceiptRules.MailReceipt? Receipt, string? Error);

    public static EvaluationResult Evaluate(MailAttemptFileStore store, string? receiptJson)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (!MailReceiptRules.TryReadReceipt(receiptJson, out var receipt, out var error))
            return new(MailReceiptRules.ReceiptEvaluation.Invalid, null, error);
        using var lease = store.TryAcquireExclusiveLease(out var leaseError);
        if (lease is null)
            return new(MailReceiptRules.ReceiptEvaluation.Indeterminate, receipt, leaseError);
        var read = store.Read();
        if (read.Status == MailAttemptFileStatus.Invalid)
            return new(MailReceiptRules.ReceiptEvaluation.Indeterminate, receipt, read.Error);
        var ledger = read.Status == MailAttemptFileStatus.Valid ? read.Ledger : MailAttemptLedger.Empty;
        return new(MailReceiptRules.Evaluate(ledger, receipt), receipt, null);
    }
}
