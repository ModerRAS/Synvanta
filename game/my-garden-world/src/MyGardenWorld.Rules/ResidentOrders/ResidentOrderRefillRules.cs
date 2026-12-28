namespace MyGardenWorld.Rules.ResidentOrders;

public sealed record ResidentOrderRefillCandidate(long BoxId, long? CdTimeUnixMs);

public sealed record ResidentOrderRefillEvaluation(
    bool CanSelectAny,
    IReadOnlyList<long> EligibleBoxIds,
    IReadOnlyDictionary<long, string> BlockedReasons,
    string GlobalReason);

/// <summary>
/// Pure refill (cdTime) candidate gate (R-09). A box whose server-provided cdTime has not
/// passed is still refilling and must not be resubmitted; cdTime comes only from order data
/// (never a hardcoded refill duration) and an unknown cdTime blocks. Pure only: no request.
/// </summary>
public static class ResidentOrderRefillRules
{
    public const string ReasonDisabled = "resident-refill-disabled";
    public const string ReasonInputInvalid = "resident-refill-input-invalid";
    public const string ReasonCdUnknown = "resident-refill-cd-unknown";
    public const string ReasonInRefill = "resident-refill-in-refill";
    public const string ReasonOk = "resident-refill-ok";

    public static ResidentOrderRefillEvaluation Evaluate(
        bool enabled,
        IReadOnlyList<ResidentOrderRefillCandidate>? candidates,
        long nowUnixMs)
    {
        if (!enabled) return Global(ReasonDisabled);
        if (candidates is null || nowUnixMs < 0) return Global(ReasonInputInvalid);
        var seen = new HashSet<long>();
        foreach (var candidate in candidates)
        {
            if (candidate is null || candidate.BoxId <= 0 || !seen.Add(candidate.BoxId))
                return Global(ReasonInputInvalid);
        }
        var eligible = new List<long>();
        var blocked = new Dictionary<long, string>();
        foreach (var candidate in candidates)
        {
            if (candidate.CdTimeUnixMs is null) { blocked[candidate.BoxId] = ReasonCdUnknown; continue; }
            if (candidate.CdTimeUnixMs.Value > nowUnixMs) { blocked[candidate.BoxId] = ReasonInRefill; continue; }
            eligible.Add(candidate.BoxId);
        }
        return new(eligible.Count > 0, eligible, blocked, eligible.Count > 0 ? ReasonOk : ReasonInRefill);
    }

    private static ResidentOrderRefillEvaluation Global(string reason) =>
        new(false, Array.Empty<long>(), new Dictionary<long, string>(), reason);
}