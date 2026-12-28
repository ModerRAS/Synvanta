namespace MyGardenWorld.Rules.VideoRewards;

public enum VideoRejectionCategory
{
    AlreadyClaimed = 0,
    NotJoined = 1,
    Unknown = 2,
}

public sealed record VideoRejectionClassification(VideoRejectionCategory Category, long CooldownMs);

/// <summary>
/// Pure per-shareId 60-second throttle (V04) and rejection classification (V07).
/// Terminal rejections (already claimed / not joined) block until the next local day;
/// unknown rejections get a 10-minute cooldown. Pure only: no request, no retry.
/// </summary>
public static class VideoRewardThrottleRules
{
    public const long MinIntervalMs = 60 * 1000;
    public const long UnknownCooldownMs = 10 * 60 * 1000;
    public const string ReasonThrottleInvalid = "video-throttle-invalid";
    public const string ReasonThrottled = "video-throttled";
    public const string ReasonThrottleOk = "video-throttle-ok";

    public static (bool Allowed, string Reason) EvaluateThrottle(long? lastSentUnixMs, long nowUnixMs, bool timeTrusted)
    {
        if (!timeTrusted || nowUnixMs < 0 || lastSentUnixMs is < 0) return (false, ReasonThrottleInvalid);
        if (lastSentUnixMs is null) return (true, ReasonThrottleOk);
        if (nowUnixMs - lastSentUnixMs.Value < MinIntervalMs) return (false, ReasonThrottled);
        return (true, ReasonThrottleOk);
    }

    public static VideoRejectionClassification ClassifyRejection(string? errorText)
    {
        if (errorText is null || errorText.Length == 0) return new(VideoRejectionCategory.Unknown, UnknownCooldownMs);
        if (errorText.Contains("waterwheel_tips1") || errorText.Contains("freeWater_tips1")
            || errorText.Contains("freeWater_tips2") || errorText.Contains("已领取")
            || errorText.Contains("不可补领") || errorText.Contains("code:12"))
            return new(VideoRejectionCategory.AlreadyClaimed, -1);
        if (errorText.Contains("$fml_notJoined") || errorText.Contains("未加入任何公会"))
            return new(VideoRejectionCategory.NotJoined, -1);
        return new(VideoRejectionCategory.Unknown, UnknownCooldownMs);
    }
}