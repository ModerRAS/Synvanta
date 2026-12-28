namespace MyGardenWorld.Rules.VideoRewards;

public sealed record VideoRewardEntry(int ShareId, int DailyLimit, bool RequiresExtId);

public sealed record VideoRewardQuotaEvaluation(bool Available, string Reason);

/// <summary>
/// Pure seven-entry video reward catalog (V01/V03) and daily quota gate. Limits are the
/// documented static table (20/10/6/2/999/3/1); unknown entries or counts block.
/// Pure only: no request, no ad bypass, no dispatch.
/// </summary>
public static class VideoRewardCatalogRules
{
    public static readonly IReadOnlyList<VideoRewardEntry> Entries = [
        new(8, 20, true), new(15, 10, true), new(9, 6, false), new(10, 2, false),
        new(11, 999, false), new(13, 3, true), new(14, 1, true),
    ];

    public const string ReasonDisabled = "video-reward-disabled";
    public const string ReasonUnknownEntry = "video-reward-unknown-entry";
    public const string ReasonCountInvalid = "video-reward-count-invalid";
    public const string ReasonQuotaExhausted = "video-reward-quota-exhausted";
    public const string ReasonOk = "video-reward-quota-ok";

    public static VideoRewardQuotaEvaluation EvaluateQuota(bool enabled, int shareId, int usedCount)
    {
        if (!enabled) return new(false, ReasonDisabled);
        var entry = Entries.FirstOrDefault(e => e.ShareId == shareId);
        if (entry is null) return new(false, ReasonUnknownEntry);
        if (usedCount < 0) return new(false, ReasonCountInvalid);
        if (usedCount >= entry.DailyLimit) return new(false, ReasonQuotaExhausted);
        return new(true, ReasonOk);
    }

    public const string ReasonDoubleGoldRenew = "video-double-gold-renew";
    public const string ReasonDoubleGoldWait = "video-double-gold-wait";
    public const string ReasonDoubleGoldInvalid = "video-double-gold-invalid";

    /// <summary>
    /// Double-gold renewal gate (V06): renew only when there is no sync state or the
    /// remaining buff is below the lead (default 20 minutes). Negative input blocks.
    /// </summary>
    public static (bool ShouldRenew, string Reason) EvaluateDoubleGoldRenew(long? remainingMs, long leadMs = 20 * 60 * 1000)
    {
        if (leadMs < 0 || remainingMs is < 0) return (false, ReasonDoubleGoldInvalid);
        if (remainingMs is null) return (true, ReasonDoubleGoldRenew);
        if (remainingMs.Value < leadMs) return (true, ReasonDoubleGoldRenew);
        return (false, ReasonDoubleGoldWait);
    }
}