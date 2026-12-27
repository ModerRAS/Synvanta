using System.Collections.Immutable;

namespace MyGardenWorld.Rules.SpecialOrders;

public sealed record SpecialOrderFingerprint(long NpcId, long DialogId, long FinishCount, long CTimeUtcMs, ImmutableArray<long> RequiredFlowerIds);

public sealed record SpecialOrderStockFreeze(SpecialOrderFingerprint Fingerprint, long MissingFlowerId, long ObservedInventoryAtError);

public sealed record SpecialOrderStockFreezeDecision(bool FreezeActive, string Reason);

/// <summary>
/// Pure in-memory stock-rejection fingerprint gate. Only an explicit shortage freezes the matching order and
/// missing flower; equality or uncertainty stays blocked. Changed order or strictly higher fresh inventory releases.
/// No response parser, ledger, cooldown store or submission is implemented here.
/// </summary>
public static class SpecialOrderStockFreezeRules
{
    public static SpecialOrderFingerprint? TryCreateFingerprint(long npcId, long dialogId, long finishCount, long cTimeUtcMs, IEnumerable<long>? requiredFlowerIds)
    {
        if (npcId <= 0 || dialogId <= 0 || finishCount < 0 || cTimeUtcMs <= 0 || requiredFlowerIds is null) return null;
        var ids = requiredFlowerIds.Distinct().OrderBy(x => x).ToImmutableArray();
        if (ids.IsDefaultOrEmpty || ids.Any(x => x <= 0)) return null;
        return new(npcId, dialogId, finishCount, cTimeUtcMs, ids);
    }

    public static bool IsValidFingerprint(SpecialOrderFingerprint? fingerprint)
    {
        if (fingerprint is null || fingerprint.NpcId <= 0 || fingerprint.DialogId <= 0 || fingerprint.FinishCount < 0 || fingerprint.CTimeUtcMs <= 0
            || fingerprint.RequiredFlowerIds.IsDefaultOrEmpty) return false;
        long previous = 0; foreach (var id in fingerprint.RequiredFlowerIds) { if (id <= 0 || id <= previous) return false; previous = id; }
        return true;
    }

    public static SpecialOrderStockFreeze? TryRecordShortage(SpecialOrderFingerprint? fingerprint, long missingFlowerId, long observedInventoryAtError)
    {
        if (!IsValidFingerprint(fingerprint) || missingFlowerId <= 0 || !fingerprint!.RequiredFlowerIds.Contains(missingFlowerId) || observedInventoryAtError < 0) return null;
        return new(fingerprint, missingFlowerId, observedInventoryAtError);
    }

    public static bool IsValid(SpecialOrderStockFreeze? freeze) =>
        freeze is not null && IsValidFingerprint(freeze.Fingerprint) && freeze.MissingFlowerId > 0 && freeze.Fingerprint.RequiredFlowerIds.Contains(freeze.MissingFlowerId) && freeze.ObservedInventoryAtError >= 0;

    public static bool Matches(SpecialOrderFingerprint? left, SpecialOrderFingerprint? right) =>
        IsValidFingerprint(left) && IsValidFingerprint(right) && left!.NpcId == right!.NpcId && left.DialogId == right.DialogId && left.FinishCount == right.FinishCount
        && left.CTimeUtcMs == right.CTimeUtcMs && left.RequiredFlowerIds.SequenceEqual(right.RequiredFlowerIds);

    public static SpecialOrderStockFreezeDecision EvaluateFreeze(SpecialOrderStockFreeze? freeze, SpecialOrderFingerprint? currentFingerprint, long? observedMissingInventory)
    {
        if (freeze is null) return new(false, "special-stock-no-freeze-recorded");
        if (!IsValid(freeze)) return new(true, "special-stock-freeze-invalid-conservative");
        if (!IsValidFingerprint(currentFingerprint)) return new(true, "special-stock-current-fingerprint-unknown-conservative");
        if (!Matches(freeze.Fingerprint, currentFingerprint)) return new(false, "special-stock-fingerprint-changed-released");
        if (observedMissingInventory is not >= 0) return new(true, "special-stock-inventory-unknown-conservative");
        if (observedMissingInventory <= freeze.ObservedInventoryAtError) return new(true, "special-stock-inventory-not-above-error");
        return new(false, "special-stock-inventory-recovered-released");
    }
}
