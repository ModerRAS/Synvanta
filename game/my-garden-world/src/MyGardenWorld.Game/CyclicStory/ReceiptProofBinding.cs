using System.Security.Cryptography;
using System.Text;

namespace MyGardenWorld.Game.CyclicStory;

/// <summary>Canonical descriptive label issued by the cyclic verifiers for a confirmed receipt proof.
// This is a description only: it is a public, recomputable digest and is never accepted as
// evidence by itself. Adoption re-verifies the raw action-linked observation (status, action
// link, strict receipt fields, single distinct receipt, legal ledger transition) and never
// trusts a caller-supplied <c>VerificationResult</c> or proof description.
/// </summary>
public static class ReceiptProofBinding
{
    public static string BindingDescription(string kind, string targetFieldName, long batchId, string periodKey, long targetId, string receiptId, string ledgerJson)
    {
        var digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(ledgerJson))).ToLowerInvariant();
        return $"cyclic-receipt-binding:v1|kind={kind}|batchId={batchId}|periodKey={periodKey}|{targetFieldName}={targetId}|receiptId={receiptId}|ledgerSha256={digest}";
    }
}
