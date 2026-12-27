namespace MyGardenWorld.Rules.PalaceOrders;

public sealed record PalaceOrderShortageRecord(long OrderId, long InventoryAtShortage);

public sealed record PalaceOrderRecoveryObservation(
    bool FreshAuthoritativeSync,
    long? ObservedOrderId,
    long? ObservedInventory,
    bool PendingOrRefreshIncomplete);

public sealed record PalaceOrderShortageReevaluationDecision(bool MayReevaluate, string Reason);

/// <summary>
/// Pure shortage memory for reevaluation only. After an explicit shortage record, only a fresh authoritative
/// observation showing a changed order or strictly more inventory permits reevaluation. Never submits or retries.
/// </summary>
public static class PalaceOrderShortageRecoveryRules
{
    public static PalaceOrderShortageRecord? TryRecordShortage(long orderId, long inventoryAtShortage) =>
        orderId > 0 && inventoryAtShortage >= 0 ? new(orderId, inventoryAtShortage) : null;

    public static bool IsValid(PalaceOrderShortageRecord? record) => record is not null && record.OrderId > 0 && record.InventoryAtShortage >= 0;

    public static PalaceOrderShortageReevaluationDecision Evaluate(PalaceOrderShortageRecord? record, PalaceOrderRecoveryObservation? observation)
    {
        if (!IsValid(record)) return No("palace-shortage-record-invalid");
        if (observation is null) return No("palace-shortage-observation-missing");
        if (!observation.FreshAuthoritativeSync) return No("palace-shortage-observation-not-fresh-authoritative");
        if (observation.PendingOrRefreshIncomplete) return No("palace-shortage-refresh-or-pending-incomplete");
        if (observation.ObservedOrderId is not > 0) return No("palace-shortage-observed-order-unknown");
        if (observation.ObservedOrderId != record!.OrderId) return new(true, "palace-shortage-order-changed-reevaluation-only");
        if (observation.ObservedInventory is not >= 0) return No("palace-shortage-observed-inventory-unknown-or-invalid");
        if (observation.ObservedInventory <= record.InventoryAtShortage) return No("palace-shortage-inventory-not-recovered");
        return new(true, "palace-shortage-inventory-recovered-reevaluation-only");
    }

    private static PalaceOrderShortageReevaluationDecision No(string reason) => new(false, reason);
}
