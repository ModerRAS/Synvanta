using System.Globalization;
using MyGardenWorld.Rules.ShareRewards;

namespace MyGardenWorld.Game.ShareRewards;

/// <summary>
/// Read-only composition of explicit persisted attempt evidence with pure first flower-art eligibility.
/// Caller-supplied made/received sets remain unverified. It never reserves, rolls days, composes share UI or sends.
/// </summary>
public static class ShareRewardFlowerArtPrecheck
{
    public static ShareTargetEligibility Evaluate(ShareRewardSettings? settings,
        IReadOnlyCollection<long>? madeArtIds, IReadOnlyCollection<long>? serverReceivedArtIds,
        int attemptsThisRun, ShareRewardAttemptCoordinator ledger, long nowUnixMs, TimeZoneInfo timeZone)
    {
        ArgumentNullException.ThrowIfNull(ledger);
        ArgumentNullException.ThrowIfNull(timeZone);
        if (settings is null || !settings.IsEnabled(ShareRewardKind.FlowerArtFirst)) return Blocked("share-art-disabled");
        if (attemptsThisRun < 0) return Blocked("share-art-attempt-count-invalid");
        string today;
        try
        {
            if (nowUnixMs <= 0) return Blocked("share-art-clock-invalid");
            today = TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeMilliseconds(nowUnixMs), timeZone).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }
        catch (ArgumentOutOfRangeException) { return Blocked("share-art-clock-invalid"); }
        var ledgerRead = ledger.Read();
        if (!ledgerRead.Accepted) return Blocked("share-art-ledger-unavailable");
        var state = ledgerRead.State;
        if (state is not null && (!ShareRewardAttemptRules.IsValid(state) || state.Kind != ShareRewardKind.FlowerArtFirst)) return Blocked("share-art-ledger-invalid");
        if (state is not null && !string.Equals(state.DayKey, today, StringComparison.Ordinal)) return Blocked("share-art-ledger-stale");
        var attemptsToday = state?.AttemptsToday ?? 0;
        if (attemptsThisRun > attemptsToday) return Blocked("share-art-run-count-inconsistent");
        var pending = state?.PendingTargetId is null ? ShareLedgerPendingState.None
            : state.PendingPhase == ShareRewardAttemptPhase.Unknown ? ShareLedgerPendingState.Unknown : ShareLedgerPendingState.Pending;
        return FlowerArtFirstShareEligibilityRules.Evaluate(settings, madeArtIds, serverReceivedArtIds,
            state?.ConsumedTargetIds ?? [], pending, attemptsThisRun, attemptsToday);
    }

    private static ShareTargetEligibility Blocked(string reason) => new(false, reason, null);
}
