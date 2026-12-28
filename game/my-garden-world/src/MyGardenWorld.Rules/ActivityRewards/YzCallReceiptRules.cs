using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MyGardenWorld.Rules.ActivityRewards;

/// <summary>
/// Evaluation-only YzCall receipt rules. A receipt is accepted only when it strictly decodes and names a
/// batch/period already recorded in the local attempt ledger; granted confirms the attempt, rejected fails
/// it. Nothing here sends, marks attempts or confirms real rewards.
/// </summary>
public static class YzCallReceiptRules
{
    public enum ReceiptEvaluation
    {
        Confirmed = 0,
        Failed = 1,
        Indeterminate = 2,
        Invalid = 3,
    }

    public sealed record YzCallReceipt(long BatchId, DateOnly Period, string Outcome, string ReceiptId);

    public const string GrantedOutcome = "granted";
    public const string RejectedOutcome = "rejected";

    public static bool TryReadReceipt(string? json, out YzCallReceipt? receipt, out string? error)
    {
        receipt = null;
        error = null;
        if (string.IsNullOrWhiteSpace(json)) { error = "yzcall-receipt-json-empty"; return false; }
        JsonNode? root;
        try { root = JsonNode.Parse(json); }
        catch (JsonException) { error = "yzcall-receipt-json-invalid"; return false; }
        if (root is not JsonObject obj || obj.Count != 5)
        { error = "yzcall-receipt-schema-invalid"; return false; }
        if (!obj.TryGetPropertyValue("version", out var versionNode) || versionNode is not JsonValue versionValue
            || !versionValue.TryGetValue<long>(out var version) || version != 1)
        { error = "yzcall-receipt-version-unsupported"; return false; }
        if (!obj.TryGetPropertyValue("batchId", out var batchNode) || batchNode is not JsonValue batchValue
            || !batchValue.TryGetValue<long>(out var batchId) || batchId <= 0)
        { error = "yzcall-receipt-schema-invalid"; return false; }
        if (!obj.TryGetPropertyValue("period", out var periodNode) || periodNode is not JsonValue periodValue
            || !periodValue.TryGetValue<string>(out var periodText)
            || !DateOnly.TryParseExact(periodText, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var period))
        { error = "yzcall-receipt-schema-invalid"; return false; }
        if (!obj.TryGetPropertyValue("outcome", out var outcomeNode) || outcomeNode is not JsonValue outcomeValue
            || !outcomeValue.TryGetValue<string>(out var outcome)
            || (outcome != GrantedOutcome && outcome != RejectedOutcome))
        { error = "yzcall-receipt-schema-invalid"; return false; }
        if (!obj.TryGetPropertyValue("receiptId", out var receiptNode) || receiptNode is not JsonValue receiptValue
            || !receiptValue.TryGetValue<string>(out var receiptId) || string.IsNullOrWhiteSpace(receiptId))
        { error = "yzcall-receipt-schema-invalid"; return false; }
        receipt = new YzCallReceipt(batchId, period, outcome, receiptId);
        return true;
    }

    public static string SerializeReceipt(YzCallReceipt receipt)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        if (receipt.BatchId <= 0 || (receipt.Outcome != GrantedOutcome && receipt.Outcome != RejectedOutcome)
            || string.IsNullOrWhiteSpace(receipt.ReceiptId))
            throw new ArgumentException("A YzCall receipt needs a positive batch, a granted/rejected outcome and a receipt id.", nameof(receipt));
        return new JsonObject
        {
            ["version"] = 1L,
            ["batchId"] = receipt.BatchId,
            ["period"] = receipt.Period.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ["outcome"] = receipt.Outcome,
            ["receiptId"] = receipt.ReceiptId,
        }.ToJsonString();
    }

    public static ReceiptEvaluation Evaluate(YzCallAttemptLedger? ledger, YzCallReceipt? receipt)
    {
        if (receipt is null || ledger is null || !YzCallAttemptRules.IsValid(ledger)) return ReceiptEvaluation.Invalid;
        var entry = ledger.Entries.FirstOrDefault(e => e.Key.BatchId == receipt.BatchId && e.Key.Period == receipt.Period);
        if (entry is null) return ReceiptEvaluation.Indeterminate;
        return receipt.Outcome == GrantedOutcome ? ReceiptEvaluation.Confirmed : ReceiptEvaluation.Failed;
    }
}
