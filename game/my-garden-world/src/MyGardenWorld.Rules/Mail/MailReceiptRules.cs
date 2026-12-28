using System.Text.Json;
using System.Text.Json.Nodes;

namespace MyGardenWorld.Rules.Mail;

/// <summary>
/// Evaluation-only mail receipt rules. A receipt is accepted only when it strictly decodes and names a
/// (msId, allId) identity already recorded in the local attempt ledger; granted confirms the attempt,
/// rejected fails it. Nothing here sends, marks attempts or confirms real rewards.
/// </summary>
public static class MailReceiptRules
{
    public enum ReceiptEvaluation
    {
        Confirmed = 0,
        Failed = 1,
        Indeterminate = 2,
        Invalid = 3,
    }

    public sealed record MailReceipt(long MsId, long AllId, string Outcome, string ReceiptId);

    public const string GrantedOutcome = "granted";
    public const string RejectedOutcome = "rejected";

    public static bool TryReadReceipt(string? json, out MailReceipt? receipt, out string? error)
    {
        receipt = null;
        error = null;
        if (string.IsNullOrWhiteSpace(json)) { error = "mail-receipt-json-empty"; return false; }
        JsonNode? root;
        try { root = JsonNode.Parse(json); }
        catch (JsonException) { error = "mail-receipt-json-invalid"; return false; }
        if (root is not JsonObject obj || obj.Count != 5)
        { error = "mail-receipt-schema-invalid"; return false; }
        if (!obj.TryGetPropertyValue("version", out var versionNode) || versionNode is not JsonValue versionValue
            || !versionValue.TryGetValue<long>(out var version) || version != 1)
        { error = "mail-receipt-version-unsupported"; return false; }
        if (!obj.TryGetPropertyValue("msId", out var msNode) || msNode is not JsonValue msValue
            || !msValue.TryGetValue<long>(out var msId) || msId < 0)
        { error = "mail-receipt-schema-invalid"; return false; }
        if (!obj.TryGetPropertyValue("allId", out var allNode) || allNode is not JsonValue allValue
            || !allValue.TryGetValue<long>(out var allId) || allId < 0)
        { error = "mail-receipt-schema-invalid"; return false; }
        if (msId <= 0 && allId <= 0)
        { error = "mail-receipt-schema-invalid"; return false; }
        if (!obj.TryGetPropertyValue("outcome", out var outcomeNode) || outcomeNode is not JsonValue outcomeValue
            || !outcomeValue.TryGetValue<string>(out var outcome)
            || (outcome != GrantedOutcome && outcome != RejectedOutcome))
        { error = "mail-receipt-schema-invalid"; return false; }
        if (!obj.TryGetPropertyValue("receiptId", out var receiptNode) || receiptNode is not JsonValue receiptValue
            || !receiptValue.TryGetValue<string>(out var receiptId) || string.IsNullOrWhiteSpace(receiptId))
        { error = "mail-receipt-schema-invalid"; return false; }
        receipt = new MailReceipt(msId, allId, outcome, receiptId);
        return true;
    }

    public static string SerializeReceipt(MailReceipt receipt)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        if (receipt.MsId < 0 || receipt.AllId < 0 || (receipt.MsId <= 0 && receipt.AllId <= 0)
            || (receipt.Outcome != GrantedOutcome && receipt.Outcome != RejectedOutcome)
            || string.IsNullOrWhiteSpace(receipt.ReceiptId))
            throw new ArgumentException("A mail receipt needs a valid identity, a granted/rejected outcome and a receipt id.", nameof(receipt));
        return new JsonObject
        {
            ["version"] = 1L,
            ["msId"] = receipt.MsId,
            ["allId"] = receipt.AllId,
            ["outcome"] = receipt.Outcome,
            ["receiptId"] = receipt.ReceiptId,
        }.ToJsonString();
    }

    public static ReceiptEvaluation Evaluate(MailAttemptLedger? ledger, MailReceipt? receipt)
    {
        if (receipt is null || ledger is null || !MailAttemptRules.IsValid(ledger)) return ReceiptEvaluation.Invalid;
        var entry = ledger.Entries.FirstOrDefault(e => e.Key.MsId == receipt.MsId && e.Key.AllId == receipt.AllId);
        if (entry is null) return ReceiptEvaluation.Indeterminate;
        return receipt.Outcome == GrantedOutcome ? ReceiptEvaluation.Confirmed : ReceiptEvaluation.Failed;
    }
}