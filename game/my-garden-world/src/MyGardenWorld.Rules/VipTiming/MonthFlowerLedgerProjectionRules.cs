namespace MyGardenWorld.Rules.VipTiming;

/// <summary>
/// Projects a validated in-memory attempt record into the ledger classification consumed by the purchase
/// eligibility rule. This derives classification only; it never verifies a server result or authorizes sending.
/// </summary>
public static class MonthFlowerLedgerProjectionRules
{
    public static MonthFlowerLedgerStatus Project(MonthFlowerAttemptState? state, long? candidateFlowerId)
    {
        if (!MonthFlowerAttemptRules.IsValid(state) || candidateFlowerId is not { } candidate || candidate <= 0) return MonthFlowerLedgerStatus.Unknown;
        var s = state!;
        if (s.PendingPhase == MonthFlowerPendingPhase.Pending) return MonthFlowerLedgerStatus.Pending;
        if (s.PendingPhase == MonthFlowerPendingPhase.InFlight) return MonthFlowerLedgerStatus.InFlight;
        if (s.PendingPhase == MonthFlowerPendingPhase.Unknown) return MonthFlowerLedgerStatus.DeliveryUnknown;
        if (s.PendingPhase != MonthFlowerPendingPhase.None) return MonthFlowerLedgerStatus.Unknown;
        if (s.AttemptsThisCycle > 1) return MonthFlowerLedgerStatus.Unknown;
        if (s.ConfirmedFlowerId is { } confirmed) return confirmed == candidate ? MonthFlowerLedgerStatus.ConfirmedCurrentFlower : MonthFlowerLedgerStatus.ConfirmedOtherFlower;
        return s.AttemptsThisCycle == 0 ? MonthFlowerLedgerStatus.Clean : MonthFlowerLedgerStatus.Rejected;
    }
}
