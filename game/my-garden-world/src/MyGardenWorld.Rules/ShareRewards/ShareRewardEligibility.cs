namespace MyGardenWorld.Rules.ShareRewards;

public sealed record ShareTargetEligibility(bool Eligible, string Reason, long? CandidateTargetId);

public sealed record CultivationShareObservation(long FlowerId, long Status, long? IsRecvShareRwd);

/// <summary>
/// Pure first-flower-art share eligibility over caller-supplied sets. It does not parse snapshots, persist attempts,
/// consume budgets, open a share panel, or construct a platform or game request.
/// </summary>
public static class FlowerArtFirstShareEligibilityRules
{
    public const int PerRunLimit = 1;
    public const int DailyLimit = 5;

    public static ShareTargetEligibility Evaluate(ShareRewardSettings? settings,
        IReadOnlyCollection<long>? madeArtIds, IReadOnlyCollection<long>? serverReceivedArtIds,
        IReadOnlyCollection<long>? locallyAttemptedArtIds, ShareLedgerPendingState pendingState,
        int attemptsThisRun, int attemptsToday)
    {
        if (settings is null || !settings.IsEnabled(ShareRewardKind.FlowerArtFirst)) return Blocked("share-art-disabled");
        if (attemptsThisRun < 0 || attemptsToday < 0) return Blocked("share-art-attempt-count-invalid");
        if (pendingState is not (ShareLedgerPendingState.None or ShareLedgerPendingState.Pending or ShareLedgerPendingState.Unknown))
            return Blocked("share-art-pending-unknown");
        if (pendingState != ShareLedgerPendingState.None) return Blocked("share-art-pending-blocks");
        if (madeArtIds is null) return Blocked("share-art-made-unknown");
        if (!TryReadIds(madeArtIds, out var made)) return Blocked("share-art-made-invalid");
        if (serverReceivedArtIds is null) return Blocked("share-art-received-unknown");
        if (!TryReadIds(serverReceivedArtIds, out var received)) return Blocked("share-art-received-invalid");
        if (locallyAttemptedArtIds is null) return Blocked("share-art-attempts-unknown");
        if (!TryReadIds(locallyAttemptedArtIds, out var attempted)) return Blocked("share-art-attempts-invalid");
        if (attemptsThisRun >= PerRunLimit) return Blocked("share-art-run-limit");
        if (attemptsToday >= DailyLimit) return Blocked("share-art-daily-limit");
        var candidate = made.Where(id => !received.Contains(id) && !attempted.Contains(id)).Order().FirstOrDefault();
        if (candidate <= 0) return Blocked("share-art-no-candidate");
        return new(true, "share-art-candidate-only", candidate);
    }

    private static bool TryReadIds(IReadOnlyCollection<long>? source, out HashSet<long> ids)
    {
        ids = [];
        if (source is null) return false;
        foreach (var id in source)
            if (id <= 0 || !ids.Add(id)) return false;
        return true;
    }

    private static ShareTargetEligibility Blocked(string reason) => new(false, reason, null);
}

/// <summary>
/// Pure cultivation share eligibility over already-decoded status/isRecvShareRwd fields. It never invokes sharing,
/// mutates observed rows, writes ledgers, or proves that a reward will be paid.
/// </summary>
public static class CultivationShareEligibilityRules
{
    public const int PerRunLimit = 1;
    public const int DailyLimit = 3;
    public const long FailureCooldownMilliseconds = 30 * 60 * 1000;

    /// <summary>Uses explicit pure cooldown evidence. Missing/invalid cooldown or nonpositive clock fails closed; no stored value is modified.</summary>
    public static ShareTargetEligibility Evaluate(ShareRewardSettings? settings,
        IReadOnlyCollection<CultivationShareObservation>? cultivatedFlowers,
        IReadOnlyCollection<long>? locallyAttemptedFlowerIds, ShareLedgerPendingState pendingState,
        int attemptsThisRun, int attemptsToday, ShareRewardCultivationCooldown? cooldown, long nowUnixMs)
    {
        if (settings is null || !settings.IsEnabled(ShareRewardKind.Cultivation)) return Blocked("share-cultivation-disabled");
        if (cooldown is null || !cooldown.IsValid) return Blocked("share-cultivation-cooldown-unknown");
        if (nowUnixMs <= 0) return Blocked("share-cultivation-clock-invalid");
        return Evaluate(settings, cultivatedFlowers, locallyAttemptedFlowerIds, pendingState, attemptsThisRun, attemptsToday, cooldown.IsBlocked(nowUnixMs));
    }

    public static ShareTargetEligibility Evaluate(ShareRewardSettings? settings,
        IReadOnlyCollection<CultivationShareObservation>? cultivatedFlowers,
        IReadOnlyCollection<long>? locallyAttemptedFlowerIds, ShareLedgerPendingState pendingState,
        int attemptsThisRun, int attemptsToday, bool failureCooldownBlocked)
    {
        if (settings is null || !settings.IsEnabled(ShareRewardKind.Cultivation)) return Blocked("share-cultivation-disabled");
        if (attemptsThisRun < 0 || attemptsToday < 0) return Blocked("share-cultivation-attempt-count-invalid");
        if (pendingState is not (ShareLedgerPendingState.None or ShareLedgerPendingState.Pending or ShareLedgerPendingState.Unknown))
            return Blocked("share-cultivation-pending-unknown");
        if (pendingState != ShareLedgerPendingState.None) return Blocked("share-cultivation-pending-blocks");
        if (failureCooldownBlocked) return Blocked("share-cultivation-cooldown-blocks");
        if (cultivatedFlowers is null) return Blocked("share-cultivation-observations-unknown");
        if (locallyAttemptedFlowerIds is null) return Blocked("share-cultivation-attempts-unknown");
        var attempted = new HashSet<long>();
        foreach (var id in locallyAttemptedFlowerIds)
            if (id <= 0 || !attempted.Add(id)) return Blocked("share-cultivation-attempts-invalid");
        var seen = new HashSet<long>();
        foreach (var row in cultivatedFlowers)
            if (row is null || row.FlowerId <= 0 || !seen.Add(row.FlowerId)) return Blocked("share-cultivation-observations-invalid");
        if (attemptsThisRun >= PerRunLimit) return Blocked("share-cultivation-run-limit");
        if (attemptsToday >= DailyLimit) return Blocked("share-cultivation-daily-limit");
        var candidate = cultivatedFlowers
            .Where(row => row.Status == 2 && row.IsRecvShareRwd == 0 && !attempted.Contains(row.FlowerId))
            .Select(static row => row.FlowerId).Order().FirstOrDefault();
        return candidate > 0 ? new(true, "share-cultivation-candidate-only", candidate) : Blocked("share-cultivation-no-candidate");
    }

    private static ShareTargetEligibility Blocked(string reason) => new(false, reason, null);
}
