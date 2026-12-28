namespace MyGardenWorld.Rules.Pearl;

/// <summary>Server overview fields the harvest gate may use. CanRecvNum is the only documented server signal (PL-02).</summary>
public sealed record PearlHarvestSnapshot(int? CanRecvNum);

public sealed record PearlHarvestPlan(bool CanPlan, string Reason, int? PlannedRecvCount);

/// <summary>
/// Pure default-off one-shot harvest planner (PL-02). Plans at most one recvOneKey only when the server
/// overview reports a positive canRecvNum. The planned count is bookkeeping only: it never proves arrival.
/// No request is built, sent, or verified here.
/// </summary>
public static class PearlHarvestRules
{
    public const string ReasonDisabled = "pearl-harvest-disabled";
    public const string ReasonSnapshotMissing = "pearl-harvest-snapshot-missing";
    public const string ReasonCanRecvUnknown = "pearl-harvest-can-recv-unknown";
    public const string ReasonNoneAvailable = "pearl-harvest-none-available";
    public const string ReasonOnePlan = "pearl-harvest-one-plan";

    public static PearlHarvestPlan Plan(PearlHarvestSnapshot? snapshot, bool enabled)
    {
        if (!enabled) return new(false, ReasonDisabled, null);
        if (snapshot is null) return new(false, ReasonSnapshotMissing, null);
        if (snapshot.CanRecvNum is null) return new(false, ReasonCanRecvUnknown, null);
        if (snapshot.CanRecvNum.Value <= 0) return new(false, ReasonNoneAvailable, null);
        return new(true, ReasonOnePlan, snapshot.CanRecvNum);
    }
}