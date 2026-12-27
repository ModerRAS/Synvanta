namespace MyGardenWorld.Rules.GardenWater;

public enum WaterwheelReceiveEvidenceKind
{
    Unavailable = 0,
    NotObserved = 1,
    PendingWaterSync = 2,
    WaterIncreasedWithoutClaimApplication = 3,
    OutOfRangeWaterDelta = 4,
    Confirmed = 5,
}

/// <summary>Stateless comparison only; callers must associate snapshots with one dispatched recv and re-read authority.</summary>
public sealed record WaterwheelReceiveEvidence(
    WaterwheelReceiveEvidenceKind Kind,
    string? Reason,
    bool StateAdvancedExactlyOne,
    bool BothAuthoritiesUsable,
    long? ClaimedCountDelta,
    long? WaterDelta,
    bool IsAbnormalWaterDelta)
{
    public bool Confirmed => Kind == WaterwheelReceiveEvidenceKind.Confirmed;
}

public static class WaterwheelReceiveEvidenceEvaluator
{
    public static WaterwheelReceiveEvidence Evaluate(
        WaterwheelServerStateRead? before,
        WaterwheelServerStateRead? after,
        WaterAuthorityState? beforeAuthority,
        WaterAuthorityState? afterAuthority,
        WaterwheelStaticConfig? config)
    {
        if (config is null || !config.Available) return Unavailable("waterwheel-config-unavailable");
        if (before is not { Known: true, Snapshot: { } baseline } || after is not { Known: true, Snapshot: { } current })
            return Unavailable("waterwheel-server-state-unavailable");
        var claimedDelta = current.ClaimedCount - baseline.ClaimedCount;
        var advanced = claimedDelta == 1;
        var bothAuthorities = beforeAuthority is { CanConfirmReceipt: true, Count: >= 0 } beforeWater
            && afterAuthority is { CanConfirmReceipt: true, Count: >= 0 } afterWater;
        long? waterDelta = bothAuthorities ? afterAuthority!.Count!.Value - beforeAuthority!.Count!.Value : null;
        if (waterDelta > config.MaximumWaterReward)
            return new(WaterwheelReceiveEvidenceKind.OutOfRangeWaterDelta, "waterwheel-authoritative-water-delta-exceeds-configured-maximum",
                advanced, bothAuthorities, claimedDelta, waterDelta, true);
        if (advanced && waterDelta > 0)
            return new(WaterwheelReceiveEvidenceKind.Confirmed, null, true, bothAuthorities, claimedDelta, waterDelta, false);
        if (advanced)
            return new(WaterwheelReceiveEvidenceKind.PendingWaterSync,
                beforeAuthority is not { CanConfirmReceipt: true, Count: >= 0 } ? "waterwheel-before-authority-unusable"
                    : afterAuthority is not { CanConfirmReceipt: true, Count: >= 0 } ? "waterwheel-after-authority-unusable"
                    : "waterwheel-authoritative-water-not-increased",
                true, bothAuthorities, claimedDelta, waterDelta, false);
        if (waterDelta > 0)
            return new(WaterwheelReceiveEvidenceKind.WaterIncreasedWithoutClaimApplication,
                "waterwheel-water-increased-without-exact-claim-advance", false, bothAuthorities, claimedDelta, waterDelta, false);
        var reason = claimedDelta < 0 ? "waterwheel-claimed-count-regressed-or-reset"
            : claimedDelta > 1 ? "waterwheel-claimed-count-jumped" : "waterwheel-state-unchanged";
        return new(WaterwheelReceiveEvidenceKind.NotObserved, reason, false, bothAuthorities, claimedDelta, waterDelta, false);
    }

    private static WaterwheelReceiveEvidence Unavailable(string reason) =>
        new(WaterwheelReceiveEvidenceKind.Unavailable, reason, false, false, null, null, false);
}
