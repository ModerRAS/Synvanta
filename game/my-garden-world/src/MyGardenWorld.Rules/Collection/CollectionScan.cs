using System.Text.Json.Nodes;

namespace MyGardenWorld.Rules.Collection;

public sealed record CollectionTypeScan(
    long Type,
    bool ConfigKnown,
    bool LedgerKnown,
    double? Exp,
    IReadOnlyList<long> ClaimedTierIds,
    IReadOnlyList<long> ClaimableTierIds,
    IReadOnlyList<string> Reasons);

/// <summary>Pure read-only scan result; no requester or write port is reachable from this type.</summary>
public sealed record CollectionScanReport(
    string StepName,
    bool ScanOnly,
    bool RequestAttempted,
    string Phase,
    IReadOnlyList<string> Reasons,
    bool ConfigAvailable,
    bool LedgerKnown,
    IReadOnlyList<long> OtherTypes,
    IReadOnlyList<CollectionTypeScan> Types,
    IReadOnlyList<long> ClaimableTypes,
    int ClaimableTypeCount,
    int ClaimableTierCount);

/// <summary>Strict reachability scan for c_flowerCollect plus the three supported rwdMap entries.</summary>
public static class CollectionScanPlanner
{
    public static CollectionScanReport Scan(JsonNode? syncValue, CollectionStaticConfig? config)
    {
        var ledger = CollectionLedgerReader.ReadAll(syncValue);
        var globalReasons = new List<string>();
        if (config is null || !config.Available)
        {
            globalReasons.Add(config?.Error ?? "config-unavailable");
        }

        if (!ledger.Known)
        {
            globalReasons.Add(ledger.Error ?? "collection-ledger-unknown");
        }

        var types = new List<CollectionTypeScan>();
        var claimableTypes = new List<long>();
        var claimableTierCount = 0;
        foreach (var type in CollectionStaticConfig.SupportedTypes)
        {
            var series = config?.FindSeries(type);
            var entry = ledger.Find(type);
            var reasons = new List<string>();
            if (series is null)
            {
                reasons.Add("collection-config-type-missing");
            }

            if (entry is null)
            {
                reasons.Add("collection-ledger-unknown");
            }

            long[] claimable = [];
            if (series is not null && entry is not null)
            {
                var claimed = entry.RecvIds.ToHashSet();
                claimable = series.Tiers
                    .Where(tier => tier.Exp > 0 && entry.Exp >= tier.Exp && !claimed.Contains(tier.Id))
                    .Select(static tier => tier.Id)
                    .ToArray();
                if (claimable.Length > 0)
                {
                    claimableTypes.Add(type);
                    claimableTierCount += claimable.Length;
                }
            }

            types.Add(new CollectionTypeScan(
                type,
                series is not null,
                entry is not null,
                entry?.Exp,
                entry?.RecvIds ?? Array.Empty<long>(),
                claimable,
                reasons));
        }

        var canPlan = config?.Available == true && ledger.Known;
        return new CollectionScanReport(
            "collectionOnlyScan",
            true,
            false,
            canPlan ? "scan-observed" : "scan-blocked",
            globalReasons,
            config?.Available == true,
            ledger.Known,
            config?.OtherTypes ?? Array.Empty<long>(),
            types,
            claimableTypes,
            claimableTypes.Count,
            claimableTierCount);
    }
}
