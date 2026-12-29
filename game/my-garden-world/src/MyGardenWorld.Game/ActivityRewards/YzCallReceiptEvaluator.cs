using MyGardenWorld.Rules.ActivityRewards;

namespace MyGardenWorld.Game.ActivityRewards;

/// <summary>
/// Read-only receipt evaluator over the durable attempt file store. Decodes a receipt, evaluates it against
/// the stored ledger and reports the verdict without writing anything, marking attempts or sending requests.
/// A missing store evaluates against an empty ledger; an invalid stored state yields Indeterminate.
/// </summary>
public static class YzCallReceiptEvaluator
{
    public sealed record EvaluationResult(YzCallReceiptRules.ReceiptEvaluation Verdict, YzCallReceiptRules.YzCallReceipt? Receipt, string? Error);

    public static EvaluationResult Evaluate(IYzCallAttemptLeasedReadStore store, string? receiptJson)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (!YzCallReceiptRules.TryReadReceipt(receiptJson, out var receipt, out var error))
            return new(YzCallReceiptRules.ReceiptEvaluation.Invalid, null, error);
        using var lease = store.TryAcquireExclusiveLease(out var leaseError);
        if (lease is null)
            return new(YzCallReceiptRules.ReceiptEvaluation.Indeterminate, receipt, leaseError);
        var read = store.Read();
        if (read.Status == YzCallAttemptFileStatus.Invalid)
            return new(YzCallReceiptRules.ReceiptEvaluation.Indeterminate, receipt, read.Error);
        var ledger = read.Status == YzCallAttemptFileStatus.Valid ? read.Ledger : YzCallAttemptLedger.Empty;
        return new(YzCallReceiptRules.Evaluate(ledger, receipt), receipt, null);
    }
}
