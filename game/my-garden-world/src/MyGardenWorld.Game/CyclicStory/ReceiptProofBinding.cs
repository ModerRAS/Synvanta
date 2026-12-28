using System.Security.Cryptography;
using System.Text;
using Synvanta.Automation.Contracts.Verification;

namespace MyGardenWorld.Game.CyclicStory;

/// <summary>Binds a <see cref="VerificationResult"/> proof to the exact receipt it confirms.
// The proof contract (Kind/Description/ObservationIds) carries no event or action reference, so the
// binding is carried in the proof Description as a canonical, versioned digest string and the
// proof ObservationIds must be a subset of the result's SupportingObservationIds. This is a
// backward-compatible convention: the contract types are unchanged. Trust boundary: a proof
// whose Description matches the receipt digest is treated as the authoritative evidence for
// that receipt only; any other proof, however successful, does not bind.
/// </summary>
public static class ReceiptProofBinding
{
    public static string BindingDescription(string kind, string targetFieldName, long batchId, string periodKey, long targetId, string receiptId, string ledgerJson)
    {
        var digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(ledgerJson))).ToLowerInvariant();
        return $"cyclic-receipt-binding:v1|kind={kind}|batchId={batchId}|periodKey={periodKey}|{targetFieldName}={targetId}|receiptId={receiptId}|ledgerSha256={digest}";
    }

    public static bool IsBound(VerificationResult? result, string expectedDescription)
    {
        if (result is null
            || result.Verdict != VerificationVerdict.Confirmed
            || result.ObservedEffects != EffectObservation.ExpectedStateObserved
            || result.Causality != CausalityAssessment.ProvenByAuthoritativeLink
            || result.SupportingObservationIds.Count == 0)
        {
            return false;
        }
        return result.Proofs.Any(proof =>
            proof.Kind == VerificationProofKind.AuthoritativeSuccess
            && string.Equals(proof.Description, expectedDescription, StringComparison.Ordinal)
            && proof.ObservationIds.Count > 0
            && proof.ObservationIds.All(id => result.SupportingObservationIds.Contains(id)));
    }
}
