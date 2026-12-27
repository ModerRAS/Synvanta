using System.Globalization;
using MyGardenWorld.Rules.ShareRewards;

namespace MyGardenWorld.Game.ShareRewards;

/// <summary>
/// Read-only composition of persisted attempt evidence with pure level-up share eligibility.
/// Trusted baseline/observed levels are supplied by the caller; this does not persist observations or dispatch shares.
/// </summary>
public static class ShareRewardLevelUpPrecheck
{
    public static ShareTargetEligibility Evaluate(ShareRewardSettings? settings, long? previousBaselineLevel, long? observedLevel,
        ShareRewardAttemptCoordinator ledger, long nowUnixMs, TimeZoneInfo timeZone)
    {
        ArgumentNullException.ThrowIfNull(ledger);
        ArgumentNullException.ThrowIfNull(timeZone);
        if (settings is null || !settings.IsEnabled(ShareRewardKind.LevelUp)) return Blocked("share-level-disabled");
        string today;
        try
        {
            if (nowUnixMs <= 0) return Blocked("share-level-clock-invalid");
            today = TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeMilliseconds(nowUnixMs), timeZone).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }
        catch (ArgumentOutOfRangeException) { return Blocked("share-level-clock-invalid"); }
        var ledgerRead = ledger.Read();
        if (!ledgerRead.Accepted) return Blocked("share-level-ledger-unavailable");
        var state = ledgerRead.State;
        if (state is not null && (!ShareRewardAttemptRules.IsValid(state) || state.Kind != ShareRewardKind.LevelUp)) return Blocked("share-level-ledger-invalid");
        if (state is not null && !string.Equals(state.DayKey, today, StringComparison.Ordinal)) return Blocked("share-level-ledger-stale");
        var pending = state?.PendingTargetId is null ? ShareLedgerPendingState.None
            : state.PendingPhase == ShareRewardAttemptPhase.Unknown ? ShareLedgerPendingState.Unknown : ShareLedgerPendingState.Pending;
        var result = LevelUpShareEligibilityRules.Evaluate(settings, previousBaselineLevel, observedLevel,
            state?.AttemptsToday ?? 0, state?.ConsumedTargetIds ?? [], pending, cooldownBlocked: false);
        return result.Eligible ? new(true, result.Reason, result.CandidateLevel) : new(false, result.Reason, null);
    }

    private static ShareTargetEligibility Blocked(string reason) => new(false, reason, null);
}
