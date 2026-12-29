using System.Globalization;
using MyGardenWorld.Rules.ShareRewards;

namespace MyGardenWorld.Game.ShareRewards;

/// <summary>
/// Read-only composition of explicit persisted share-attempt/cooldown evidence with the pure cultivation eligibility.
/// It does not roll days, reserve, record cooldown, call a platform SDK, or construct/dispatch a share request.
/// </summary>
public static class ShareRewardCultivationPrecheck
{
    public static ShareTargetEligibility Evaluate(ShareRewardSettings? settings,
        IReadOnlyCollection<CultivationShareObservation>? cultivatedFlowers,
        int attemptsThisRun, ShareRewardAttemptCoordinator ledger, IShareRewardCultivationCooldownReadStore cooldowns,
        long nowUnixMs, TimeZoneInfo timeZone)
    {
        ArgumentNullException.ThrowIfNull(ledger);
        ArgumentNullException.ThrowIfNull(cooldowns);
        ArgumentNullException.ThrowIfNull(timeZone);
        if (settings is null || !settings.IsEnabled(ShareRewardKind.Cultivation)) return Blocked("share-cultivation-disabled");
        if (attemptsThisRun < 0) return Blocked("share-cultivation-attempt-count-invalid");
        string today;
        try
        {
            if (nowUnixMs <= 0) return Blocked("share-cultivation-clock-invalid");
            today = TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeMilliseconds(nowUnixMs), timeZone).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }
        catch (ArgumentOutOfRangeException) { return Blocked("share-cultivation-clock-invalid"); }
        return FinishFromReads(ledger.Read(), cooldowns.Read(), settings, cultivatedFlowers, attemptsThisRun, today, nowUnixMs);
    }

    /// <summary>Same gates as <see cref="Evaluate"/>, but the ledger and cooldown are each read under
    /// their store's exclusive lease so concurrent coordinators cannot interleave writes with the
    /// reads; a busy lease fails closed as unavailable ledger/cooldown.</summary>
    public static ShareTargetEligibility EvaluateUnderLease(ShareRewardSettings? settings,
        IReadOnlyCollection<CultivationShareObservation>? cultivatedFlowers,
        int attemptsThisRun, ShareRewardAttemptCoordinator ledger, IShareRewardCultivationCooldownReadStore cooldowns,
        long nowUnixMs, TimeZoneInfo timeZone)
    {
        ArgumentNullException.ThrowIfNull(ledger);
        ArgumentNullException.ThrowIfNull(cooldowns);
        ArgumentNullException.ThrowIfNull(timeZone);
        if (settings is null || !settings.IsEnabled(ShareRewardKind.Cultivation)) return Blocked("share-cultivation-disabled");
        if (attemptsThisRun < 0) return Blocked("share-cultivation-attempt-count-invalid");
        string today;
        try
        {
            if (nowUnixMs <= 0) return Blocked("share-cultivation-clock-invalid");
            today = TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeMilliseconds(nowUnixMs), timeZone).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }
        catch (ArgumentOutOfRangeException) { return Blocked("share-cultivation-clock-invalid"); }
        return FinishFromReads(ledger.ReadUnderLease(), cooldowns.ReadUnderLease(), settings, cultivatedFlowers, attemptsThisRun, today, nowUnixMs);
    }

    private static ShareTargetEligibility FinishFromReads(ShareRewardAttemptOperation ledgerRead, ShareRewardCooldownFileRead cooldownRead,
        ShareRewardSettings? settings, IReadOnlyCollection<CultivationShareObservation>? cultivatedFlowers, int attemptsThisRun, string today, long nowUnixMs)
    {
        if (!ledgerRead.Accepted) return Blocked("share-cultivation-ledger-unavailable");
        var state = ledgerRead.State;
        if (state is not null && (!ShareRewardAttemptRules.IsValid(state) || state.Kind != ShareRewardKind.Cultivation)) return Blocked("share-cultivation-ledger-invalid");
        if (state is not null && !string.Equals(state.DayKey, today, StringComparison.Ordinal)) return Blocked("share-cultivation-ledger-stale");
        var attemptsToday = state?.AttemptsToday ?? 0;
        if (attemptsThisRun > attemptsToday) return Blocked("share-cultivation-run-count-inconsistent");
        if (cooldownRead.Status == ShareRewardCooldownFileStatus.Invalid) return Blocked("share-cultivation-cooldown-unknown");
        var cooldown = cooldownRead.Status == ShareRewardCooldownFileStatus.Missing ? ShareRewardCultivationCooldown.Empty : cooldownRead.Cooldown!;
        var pending = state?.PendingTargetId is null ? ShareLedgerPendingState.None
            : state.PendingPhase == ShareRewardAttemptPhase.Unknown ? ShareLedgerPendingState.Unknown : ShareLedgerPendingState.Pending;
        return CultivationShareEligibilityRules.Evaluate(settings, cultivatedFlowers, state?.ConsumedTargetIds ?? [], pending,
            attemptsThisRun, attemptsToday, cooldown, nowUnixMs);
    }

    private static ShareTargetEligibility Blocked(string reason) => new(false, reason, null);
}
