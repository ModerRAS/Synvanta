using System.Text.Json.Nodes;

namespace MyGardenWorld.Rules.Collection;

/// <summary>Explicit opt-in for collection claims. Disabled unless a caller supplies Enabled=true.</summary>
public sealed record CollectionClaimPolicy(bool Enabled)
{
    public static CollectionClaimPolicy Disabled { get; } = new(false);
}

/// <summary>The single request shape is {type}; candidate tiers are evidence only, never request fields.</summary>
public sealed record CollectionPlannedRequest(
    long Type,
    double CurrentExp,
    IReadOnlyList<long> CandidateTierIds,
    IReadOnlyList<long> BeforeRecvIds);

public sealed record CollectionClaimDecision(
    string Action,
    string Phase,
    IReadOnlyList<string> Reasons,
    bool ScanKnown,
    int CandidateTypeCount,
    int CandidateTierCount,
    long? SelectedType,
    IReadOnlyList<long> SelectedTierIds,
    IReadOnlyList<CollectionPlannedRequest> Requests)
{
    public bool CanDispatchSingleClaim => Action == CollectionClaimPlanner.ActionRecv && Requests.Count == 1;
}

public sealed record CollectionClaimResponseEvidence(
    bool Rejected,
    bool LedgerKnown,
    long Type,
    IReadOnlyList<long>? AfterRecvIds,
    IReadOnlyList<long> AddedTierIds,
    bool Confirmed);

/// <summary>
/// Pure collection planning. At most one type request is planned per call, in 11 -> 12 -> 13 order;
/// all reachable unclaimed tiers of that type stay as evidence because one recv may settle more than one.
/// </summary>
public static class CollectionClaimPlanner
{
    public const string ActionNone = "none";
    public const string ActionRecv = "recv";
    public const int MaxRequestsPerPlanningCall = 1;

    public static CollectionClaimDecision Plan(JsonNode? syncValue, CollectionStaticConfig? config, CollectionClaimPolicy? policy)
    {
        var scan = CollectionScanPlanner.Scan(syncValue, config);
        var scanKnown = scan.ConfigAvailable && scan.LedgerKnown;
        if (policy is null || !policy.Enabled)
        {
            return new CollectionClaimDecision(ActionNone, "disabled", ["disabled"], scanKnown, 0, 0, null, [], []);
        }

        if (!scanKnown)
        {
            return new CollectionClaimDecision(
                ActionNone, "preflight-blocked", scan.Reasons.Count > 0 ? scan.Reasons : ["collection-scan-blocked"],
                false, 0, 0, null, [], []);
        }

        if (scan.ClaimableTypes.Count == 0)
        {
            var reasons = scan.Reasons.Count > 0
                ? scan.Reasons.Append("collection-no-reachable-unclaimed-tier").ToArray()
                : ["collection-no-reachable-unclaimed-tier"];
            return new CollectionClaimDecision(ActionNone, "no-eligible", reasons, true, 0, 0, null, [], []);
        }

        var type = scan.ClaimableTypes[0];
        var status = scan.Types.Single(entry => entry.Type == type);
        if (!CollectionStaticConfig.SupportedTypes.Contains(type)
            || status.Exp is not { } exp
            || status.ClaimableTierIds.Count == 0)
        {
            return new CollectionClaimDecision(ActionNone, "preflight-blocked", ["collection-type-selection-invalid"], true, 0, 0, null, [], []);
        }

        var request = new CollectionPlannedRequest(type, exp, status.ClaimableTierIds, status.ClaimedTierIds);
        return new CollectionClaimDecision(
            ActionRecv,
            "eligible",
            ["collection-tier-unclaimed"],
            true,
            scan.ClaimableTypes.Count,
            scan.ClaimableTierCount,
            type,
            status.ClaimableTierIds,
            [request]);
    }

    public static CollectionClaimResponseEvidence SummarizeResponse(
        string? errorMessage,
        JsonNode? value,
        long type,
        IReadOnlyList<long> expectedTierIds,
        IReadOnlyList<long> beforeRecvIds)
    {
        if (!string.IsNullOrWhiteSpace(errorMessage))
        {
            return new CollectionClaimResponseEvidence(true, false, type, null, [], false);
        }

        if (!CollectionStaticConfig.SupportedTypes.Contains(type)
            || expectedTierIds is null || expectedTierIds.Count == 0
            || beforeRecvIds is null
            || !IsValidIds(expectedTierIds)
            || !IsValidIds(beforeRecvIds)
            || !CollectionLedgerReader.TryReadEntry(value, type, out var entry, out _))
        {
            return new CollectionClaimResponseEvidence(false, false, type, null, [], false);
        }

        var before = beforeRecvIds.ToHashSet();
        var after = entry.RecvIds.ToHashSet();
        var stillPresent = before.All(after.Contains);
        var added = expectedTierIds
            .Where(id => !before.Contains(id) && after.Contains(id))
            .Order()
            .ToArray();
        return new CollectionClaimResponseEvidence(
            false,
            true,
            type,
            entry.RecvIds,
            added,
            stillPresent && added.Length > 0);
    }

    private static bool IsValidIds(IReadOnlyList<long> ids)
    {
        const long maxSafeInteger = 9_007_199_254_740_991;
        var seen = new HashSet<long>();
        return ids.All(id => id > 0 && id <= maxSafeInteger && seen.Add(id));
    }
}
