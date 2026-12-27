namespace MyGardenWorld.Rules.GardenLand;

public sealed record GardenLandTargetSelection(bool Accepted, string Reason, IReadOnlyList<long> LandIds);

/// <summary>
/// Pure target selection from an existing evaluated summary only. It never performs harvest, checks experience/stock,
/// reads authoritative state, or grants dispatch permission. Unknown or malformed input is rejected, not repaired.
/// </summary>
public static class GardenLandSelectionRules
{
    public const int MaxSupportedHarvestCount = 16;

    public static GardenLandTargetSelection SelectHarvest(GardenLandSummary? summary, int maxHarvestCount)
    {
        if (summary is not { Evaluated: true, Error: null } || summary.MatureLandIds is null)
            return Rejected("garden-land-summary-unavailable");
        if (maxHarvestCount is <= 0 or > MaxSupportedHarvestCount) return Rejected("garden-land-harvest-limit-invalid");
        var ids = summary.MatureLandIds.Take(maxHarvestCount).ToArray();
        return new(true, ids.Length == 0 ? "garden-land-no-mature-land" : "garden-land-harvest-candidates", ids);
    }

    public static GardenLandTargetSelection SelectWater(GardenLandSummary? summary)
    {
        if (summary is not { Evaluated: true, Error: null } || summary.Rows is null)
            return Rejected("garden-land-summary-unavailable");
        var ids = summary.Rows.Where(static row => row is { State: GardenLandStateRules.GrowingState, Mature: false, Empty: false })
            .Select(static row => row.LandId).ToArray();
        return new(true, ids.Length == 0 ? "garden-land-no-water-target" : "garden-land-water-targets", ids);
    }

    private static GardenLandTargetSelection Rejected(string reason) => new(false, reason, []);
}
