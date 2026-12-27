using MyGardenWorld.Rules.ExperienceGuard;

namespace MyGardenWorld.Rules.GardenLand;

public sealed record GardenLandHarvestGuardedSelection(
    bool Accepted,
    string Reason,
    IReadOnlyList<long> LandIds,
    long? StoppedAtLandId,
    string? GuardReason);

/// <summary>
/// Pure composition of ordered harvest candidates with a caller-provided per-land experience decision.
/// It never estimates experience, snapshots evidence, sends harvests, or converts a guard failure into permission.
/// </summary>
public static class GardenLandHarvestGuardedSelectionRules
{
    public static GardenLandHarvestGuardedSelection Select(GardenLandSummary? summary, int maxHarvestCount,
        Func<long, ExperienceGuardDecision?>? evaluateGuard)
    {
        var selection = GardenLandSelectionRules.SelectHarvest(summary, maxHarvestCount);
        if (!selection.Accepted) return new(false, selection.Reason, [], null, null);
        if (selection.LandIds.Count == 0) return new(true, selection.Reason, [], null, null);
        if (evaluateGuard is null) return new(false, "garden-land-experience-guard-unavailable", [], null, null);
        var accepted = new List<long>();
        foreach (var landId in selection.LandIds)
        {
            ExperienceGuardDecision? decision;
            try { decision = evaluateGuard(landId); }
            catch (Exception) { return new(false, "garden-land-experience-guard-exception", [], landId, null); }
            if (decision is null) return new(false, "garden-land-experience-guard-unavailable", [], landId, null);
            if (decision.Verdict != ExperienceGuardVerdict.Allowed)
                return new(true, "garden-land-experience-guard-stopped", accepted, landId, decision.Reason ?? "experience-guard-not-allowed");
            accepted.Add(landId);
        }
        return new(true, "garden-land-harvest-candidates-guarded", accepted, null, null);
    }
}
