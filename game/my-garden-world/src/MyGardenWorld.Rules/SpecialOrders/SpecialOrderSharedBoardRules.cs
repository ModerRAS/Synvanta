namespace MyGardenWorld.Rules.SpecialOrders;

/// <summary>Explicit planning snapshot only; no counts are fetched, reserved or incremented here.</summary>
public sealed record SpecialOrderSharedBoardFacts(
    long BoardCompletedCount,
    long FlowerOrdersCompletedToday,
    long VideoCandidatesUsedThisRound,
    long SatinCompletedToday,
    long DecorateCompletedToday,
    long SatinDailyLimit = 120,
    long DecorateDailyLimit = 120,
    long FlowerDailyTarget = 200,
    long VideoCandidateCap = 3);

public sealed record SpecialOrderSharedBoardDecision(
    bool SatinCandidateAllowed,
    bool DecorateCandidateAllowed,
    bool VideoCandidateAllowed,
    string SatinReason,
    string DecorateReason,
    string VideoReason);

/// <summary>
/// Pure per-candidate budget evaluation over one caller-supplied shared-board snapshot.
/// Allowed is a further-checks candidate only, never a reservation or concurrent-safe permission.
/// The 49/99 stop points, 120 per-kind limits and 200 flower target are explicit configurable inputs.
/// </summary>
public static class SpecialOrderSharedBoardRules
{
    public static SpecialOrderSharedBoardDecision Evaluate(SpecialOrderSharedBoardFacts? facts)
    {
        const string invalid = "shared-board-facts-invalid";
        if (facts is null || facts.BoardCompletedCount < 0 || facts.FlowerOrdersCompletedToday < 0 || facts.VideoCandidatesUsedThisRound < 0
            || facts.SatinCompletedToday < 0 || facts.DecorateCompletedToday < 0
            || facts.SatinDailyLimit < 0 || facts.DecorateDailyLimit < 0 || facts.FlowerDailyTarget is < 0 or > 1000
            || facts.VideoCandidateCap is < 0 or > 5 || facts.VideoCandidatesUsedThisRound > facts.VideoCandidateCap)
            return new(false, false, false, invalid, invalid, invalid);

        if (facts.BoardCompletedCount is 49 or 99)
            return new(false, false, false, "shared-board-stop-point", "shared-board-stop-point", "shared-board-stop-point");

        var satin = facts.SatinDailyLimit == 0 ? "satin-daily-limit-disabled"
            : facts.FlowerDailyTarget > 0 && facts.FlowerOrdersCompletedToday >= facts.FlowerDailyTarget ? "flower-daily-target-reached"
            : facts.SatinCompletedToday >= facts.SatinDailyLimit ? "satin-daily-limit-reached" : "satin-candidate-further-checks";
        var decorate = facts.DecorateDailyLimit == 0 ? "decorate-daily-limit-disabled"
            : facts.FlowerDailyTarget > 0 && facts.FlowerOrdersCompletedToday >= facts.FlowerDailyTarget ? "flower-daily-target-reached"
            : facts.DecorateCompletedToday >= facts.DecorateDailyLimit ? "decorate-daily-limit-reached" : "decorate-candidate-further-checks";
        var video = facts.VideoCandidatesUsedThisRound >= facts.VideoCandidateCap ? "video-round-cap-reached" : "video-candidate-further-checks";
        return new(satin.EndsWith("candidate-further-checks", StringComparison.Ordinal), decorate.EndsWith("candidate-further-checks", StringComparison.Ordinal), video == "video-candidate-further-checks", satin, decorate, video);
    }
}
