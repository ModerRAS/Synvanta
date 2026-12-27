using MyGardenWorld.Rules.ExperienceGuard;
using MyGardenWorld.Rules.GardenLand;

namespace MyGardenWorld.Game.GardenLand;

public sealed record GardenLandHarvestPreflightResult(
    bool Evaluated,
    string Reason,
    string? Error,
    GardenLandSummary? Summary,
    GardenLandHarvestGuardedSelection? Selection);

/// <summary>
/// Read-only composition of raw decoded JSON input, land classification and guarded candidate selection.
/// It reaches no game service, takes no experience snapshots, and never harvests or writes state.
/// </summary>
public static class GardenLandHarvestPreflight
{
    public static GardenLandHarvestPreflightResult Evaluate(string? rawSyncJson, long nowUnixMs, int maxHarvestCount,
        Func<long, ExperienceGuardDecision?>? evaluateExperienceGuard)
    {
        var read = GardenLandSyncInputReader.ReadJson(rawSyncJson);
        if (!read.Known) return new(false, read.Error ?? "garden-land-input-unavailable", read.Error, null, null);
        var summary = GardenLandStateRules.Summarize(read.Rows, nowUnixMs);
        if (!summary.Evaluated) return new(false, summary.Error ?? "garden-land-summary-unavailable", summary.Error, summary, null);
        var selection = GardenLandHarvestGuardedSelectionRules.Select(summary, maxHarvestCount, evaluateExperienceGuard);
        return new(true, selection.Reason, null, summary, selection);
    }
}
