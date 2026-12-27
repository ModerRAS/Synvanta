using System.Globalization;

namespace MyGardenWorld.Rules.ShareRewards;

public enum ShareRewardAttemptPhase { Pending = 0, InFlight = 1, Confirmed = 2, BusinessRejected = 3, Unknown = 4 }

public sealed record ShareRewardAttemptLedger(
    ShareRewardKind Kind,
    string DayKey,
    int AttemptsToday,
    IReadOnlyList<long> ConsumedTargetIds,
    long? PendingTargetId,
    ShareRewardAttemptPhase PendingPhase);

public sealed record ShareRewardAttemptTransition(bool Accepted, string Reason, ShareRewardAttemptLedger? State);

/// <summary>
/// Pure attempt ledger primitives for share lines. Reservation consumes both the one-time target and daily budget
/// before any dispatch could happen. It never creates a request, checks platform credentials, or persists a state.
/// </summary>
public static class ShareRewardAttemptRules
{
    public static int DailyLimit(ShareRewardKind kind) => kind switch
    {
        ShareRewardKind.LevelUp => 3, ShareRewardKind.FlowerArtFirst => 5, ShareRewardKind.Cultivation => 3, _ => 0,
    };

    public static ShareRewardAttemptLedger CreateEmpty(ShareRewardKind kind, string dayKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dayKey);
        if (DailyLimit(kind) == 0) throw new ArgumentOutOfRangeException(nameof(kind));
        return ValidDay(dayKey) ? new(kind, dayKey, 0, [], null, ShareRewardAttemptPhase.Pending) : throw new ArgumentException("DayKey must be yyyy-MM-dd.", nameof(dayKey));
    }

    public static bool IsValid(ShareRewardAttemptLedger? state)
    {
        if (state is null || DailyLimit(state.Kind) == 0 || !ValidDay(state.DayKey) || state.AttemptsToday < 0
            || state.AttemptsToday > DailyLimit(state.Kind) || state.ConsumedTargetIds is null
            || state.ConsumedTargetIds.Any(static id => id <= 0) || state.ConsumedTargetIds.Distinct().Count() != state.ConsumedTargetIds.Count) return false;
        if (state.PendingTargetId is null) return state.PendingPhase == ShareRewardAttemptPhase.Pending;
        return state.ConsumedTargetIds.Contains(state.PendingTargetId.Value) && state.PendingPhase is >= ShareRewardAttemptPhase.Pending and <= ShareRewardAttemptPhase.Unknown;
    }

    public static bool IsBlocked(ShareRewardAttemptLedger? state) => IsValid(state) && state!.PendingTargetId is not null;

    public static ShareRewardAttemptTransition Reserve(ShareRewardAttemptLedger? state, ShareRewardKind kind, string dayKey, long targetId)
    {
        if (!IsValid(state)) return Reject("share-attempt-ledger-invalid", state);
        if (state!.Kind != kind || DailyLimit(kind) == 0) return Reject("share-attempt-kind-mismatch", state);
        if (!ValidDay(dayKey) || !string.Equals(state.DayKey, dayKey, StringComparison.Ordinal)) return Reject("share-attempt-day-mismatch", state);
        if (targetId <= 0) return Reject("share-attempt-target-invalid", state);
        if (state.PendingTargetId is not null) return Reject(state.PendingPhase == ShareRewardAttemptPhase.Unknown ? "share-attempt-outcome-unknown" : "share-attempt-pending-blocks", state);
        if (state.ConsumedTargetIds.Contains(targetId)) return Reject("share-attempt-target-used", state);
        if (state.AttemptsToday >= DailyLimit(kind)) return Reject("share-attempt-daily-limit", state);
        var consumed = state.ConsumedTargetIds.Append(targetId).ToArray();
        return new(true, "share-attempt-reserved", state with { AttemptsToday = checked(state.AttemptsToday + 1), ConsumedTargetIds = consumed, PendingTargetId = targetId, PendingPhase = ShareRewardAttemptPhase.Pending });
    }

    /// <summary>Explicit forward day rollover keeps lifetime consumed targets/baselines but resets only today's count. No pending may cross.</summary>
    public static ShareRewardAttemptTransition RollToDay(ShareRewardAttemptLedger? state, string newDayKey)
    {
        if (!IsValid(state)) return Reject("share-attempt-ledger-invalid", state);
        if (!ValidDay(newDayKey)) return Reject("share-attempt-day-invalid", state);
        if (string.CompareOrdinal(newDayKey, state!.DayKey) <= 0) return Reject("share-attempt-day-not-forward", state);
        if (state.PendingTargetId is not null) return Reject("share-attempt-pending-blocks-rollover", state);
        return new(true, "share-attempt-day-rolled", state with { DayKey = newDayKey, AttemptsToday = 0 });
    }

    public static ShareRewardAttemptTransition MarkInFlight(ShareRewardAttemptLedger? state)
    {
        if (!IsValid(state)) return Reject("share-attempt-ledger-invalid", state);
        if (state!.PendingTargetId is null) return Reject("share-attempt-no-pending", state);
        if (state.PendingPhase != ShareRewardAttemptPhase.Pending) return Reject("share-attempt-phase-not-pending", state);
        return new(true, "share-attempt-in-flight", state with { PendingPhase = ShareRewardAttemptPhase.InFlight });
    }

    public static ShareRewardAttemptTransition Settle(ShareRewardAttemptLedger? state, ShareRewardAttemptPhase outcome)
    {
        if (!IsValid(state)) return Reject("share-attempt-ledger-invalid", state);
        if (state!.PendingTargetId is null) return Reject("share-attempt-no-pending", state);
        if (state.PendingPhase != ShareRewardAttemptPhase.InFlight) return Reject("share-attempt-phase-not-in-flight", state);
        if (outcome is not (ShareRewardAttemptPhase.Confirmed or ShareRewardAttemptPhase.BusinessRejected or ShareRewardAttemptPhase.Unknown))
            return Reject("share-attempt-outcome-invalid", state);
        var next = state with { PendingPhase = outcome };
        if (outcome != ShareRewardAttemptPhase.Unknown)
            next = next with { PendingTargetId = null, PendingPhase = ShareRewardAttemptPhase.Pending };
        return new(true, "share-attempt-settled", next);
    }

    private static bool ValidDay(string dayKey) => DateOnly.TryParseExact(dayKey, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);

    private static ShareRewardAttemptTransition Reject(string reason, ShareRewardAttemptLedger? state) => new(false, reason, state);
}
