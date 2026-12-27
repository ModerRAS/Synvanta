namespace MyGardenWorld.Rules.VipTiming;

public enum VipGiftClaimHistory { Unknown = 0, NeverClaimed = 1, ClaimedOnDate = 2 }

public sealed record VipDailyGiftPolicy(bool Enabled = false);

public sealed record VipDailyGiftEvidence(
    DateOnly LocalToday,
    VipFactState AuthoritativeVipActive,
    VipGiftClaimHistory ClaimHistory,
    DateOnly? ReceivedLocalDate,
    bool PendingOrCooldownBlocks);

public sealed record VipDailyGiftEligibility(bool Eligible, string Reason);

/// <summary>
/// Pure default-off daily VIP gift candidate check from explicitly supplied evidence. It never reads a clock,
/// syncs cardMap, resolves receiveTime text/timezone, uses a local 24-hour entitlement, or sends gs.rchgCard.recv.
/// </summary>
public static class VipDailyGiftEligibilityRules
{
    public static VipDailyGiftEligibility Evaluate(VipDailyGiftPolicy? policy, VipDailyGiftEvidence? evidence)
    {
        if (policy is null || !policy.Enabled) return Blocked("vip-gift-disabled");
        if (evidence is null) return Blocked("vip-gift-evidence-missing");
        if (evidence.AuthoritativeVipActive != VipFactState.Yes) return Blocked(evidence.AuthoritativeVipActive == VipFactState.No ? "vip-gift-not-active" : "vip-gift-active-state-unknown");
        if (evidence.ClaimHistory == VipGiftClaimHistory.Unknown) return Blocked("vip-gift-claim-history-unknown");
        if (evidence.ClaimHistory == VipGiftClaimHistory.ClaimedOnDate)
        {
            if (evidence.ReceivedLocalDate is not { } received) return Blocked("vip-gift-receive-date-unknown");
            if (received > evidence.LocalToday) return Blocked("vip-gift-receive-date-invalid");
            if (received == evidence.LocalToday) return Blocked("vip-gift-already-claimed-today");
        }
        else if (evidence.ClaimHistory != VipGiftClaimHistory.NeverClaimed || evidence.ReceivedLocalDate is not null)
            return Blocked("vip-gift-claim-history-invalid");
        if (evidence.PendingOrCooldownBlocks) return Blocked("vip-gift-pending-or-cooldown");
        return new(true, "vip-gift-further-checks-candidate");
    }

    private static VipDailyGiftEligibility Blocked(string reason) => new(false, reason);
}
