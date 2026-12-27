namespace MyGardenWorld.Rules.ExperienceGuard;

public enum ExperienceGuardMode
{
    Protect = 0,
    Follow = 1,
}

public enum ExperienceGuardVerdict
{
    Allowed = 0,
    Blocked = 1,
}

/// <summary>
/// Normalized guard settings. Invalid or missing mode falls back to protect; invalid threshold falls back to
/// 0.5 percentage points. Follow always resolves to an effective zero threshold regardless of its stored percent.
/// </summary>
public sealed record ExperienceGuardPolicy(ExperienceGuardMode Mode, decimal ThresholdPercent)
{
    public const decimal DefaultThresholdPercent = 0.5m;

    public static ExperienceGuardPolicy Default { get; } = new(ExperienceGuardMode.Protect, DefaultThresholdPercent);

    public decimal EffectiveThresholdPercent => Mode == ExperienceGuardMode.Follow ? 0m : ThresholdPercent;

    public static bool IsValidThresholdPercent(decimal value)
    {
        if (value < 0m)
        {
            return false;
        }

        try
        {
            var scaled = value * 100m;
            return scaled == decimal.Truncate(scaled);
        }
        catch (OverflowException)
        {
            return false;
        }
    }

    public static ExperienceGuardMode NormalizeMode(string? raw) =>
        string.Equals(raw, "follow", StringComparison.Ordinal) ? ExperienceGuardMode.Follow : ExperienceGuardMode.Protect;

    public static decimal NormalizeThreshold(decimal? raw) =>
        raw is { } value && IsValidThresholdPercent(value) ? value : DefaultThresholdPercent;

    public static ExperienceGuardPolicy Normalize(string? rawMode, decimal? rawThresholdPercent) =>
        new(NormalizeMode(rawMode), NormalizeThreshold(rawThresholdPercent));
}

/// <summary>A computed guard line for one account level. RequiredExp must be strictly positive.</summary>
public sealed record ExperienceGuardThreshold(
    decimal RequiredExp,
    decimal EffectivePercent,
    decimal ReservedExp,
    decimal ProtectionLimitExp);

public sealed record ExperienceGuardDecision(
    ExperienceGuardVerdict Verdict,
    string Reason,
    ExperienceGuardMode Mode,
    decimal EffectivePercent,
    decimal? CurrentExp,
    decimal? RequiredExp,
    decimal? MaxGainExp,
    decimal? ProjectedExp,
    decimal? ReservedExp,
    decimal? ProtectionLimitExp)
{
    public bool Blocked => Verdict == ExperienceGuardVerdict.Blocked;
}

/// <summary>
/// Pure, stateless pre-action experience threshold evaluation. It does not persist a ceiling, estimate gains,
/// follow authoritative level-ups, trip/reset the follow safety valve, or perform the action.
/// All arithmetic that determines the line uses decimal, not binary floating point.
/// </summary>
public static class ExperienceGuardRules
{
    public const string ReasonAllowed = "experience-allowed";
    public const string ReasonZeroThreshold = "experience-allowed-zero-threshold";
    public const string ReasonThresholdReached = "experience-guard-threshold-reached";
    public const string ReasonAccountUnknown = "account-experience-unknown";
    public const string ReasonRequiredUnknown = "required-experience-unknown";
    public const string ReasonEstimateUnknown = "experience-estimate-unknown";
    public const string ReasonEstimateInvalid = "experience-estimate-invalid";

    public static bool TryCalculateThreshold(
        decimal requiredExp,
        decimal thresholdPercent,
        out ExperienceGuardThreshold? threshold)
    {
        threshold = null;
        if (requiredExp <= 0m || !ExperienceGuardPolicy.IsValidThresholdPercent(thresholdPercent))
        {
            return false;
        }

        decimal reserved;
        try
        {
            reserved = decimal.Ceiling(requiredExp * thresholdPercent / 100m);
        }
        catch (OverflowException)
        {
            return false;
        }

        threshold = new ExperienceGuardThreshold(requiredExp, thresholdPercent, reserved, requiredExp - reserved);
        return true;
    }

    public static ExperienceGuardDecision Evaluate(
        ExperienceGuardPolicy? policy,
        decimal? currentExp,
        decimal? requiredExp,
        decimal? maxGainExp)
    {
        var effectivePolicy = policy ?? ExperienceGuardPolicy.Default;
        var mode = Enum.IsDefined(effectivePolicy.Mode) ? effectivePolicy.Mode : ExperienceGuardMode.Protect;
        var normalized = mode == effectivePolicy.Mode && ExperienceGuardPolicy.IsValidThresholdPercent(effectivePolicy.ThresholdPercent)
            ? effectivePolicy
            : new ExperienceGuardPolicy(mode, ExperienceGuardPolicy.IsValidThresholdPercent(effectivePolicy.ThresholdPercent)
                ? effectivePolicy.ThresholdPercent
                : ExperienceGuardPolicy.DefaultThresholdPercent);
        var percent = normalized.EffectiveThresholdPercent;

        if (currentExp is not { } current || current < 0m)
        {
            return Denied(ReasonAccountUnknown, normalized, currentExp, requiredExp, maxGainExp, null);
        }

        if (requiredExp is not { } required || required <= 0m)
        {
            return Denied(ReasonRequiredUnknown, normalized, currentExp, requiredExp, maxGainExp, null);
        }

        if (maxGainExp is not { } gain)
        {
            return Denied(ReasonEstimateUnknown, normalized, currentExp, requiredExp, maxGainExp, null);
        }

        if (gain < 0m)
        {
            return Denied(ReasonEstimateInvalid, normalized, currentExp, requiredExp, maxGainExp, null);
        }

        if (!TryCalculateThreshold(required, percent, out var line) || line is null)
        {
            return Denied(ReasonRequiredUnknown, normalized, currentExp, requiredExp, maxGainExp, null);
        }

        decimal projected;
        try
        {
            projected = checked(current + gain);
        }
        catch (OverflowException)
        {
            return Denied(ReasonEstimateInvalid, normalized, currentExp, requiredExp, maxGainExp, line);
        }

        if (percent > 0m && gain > 0m && projected >= line.ProtectionLimitExp)
        {
            return new ExperienceGuardDecision(
                ExperienceGuardVerdict.Blocked,
                ReasonThresholdReached,
                normalized.Mode,
                percent,
                current,
                required,
                gain,
                projected,
                line.ReservedExp,
                line.ProtectionLimitExp);
        }

        var reason = percent == 0m ? ReasonZeroThreshold : ReasonAllowed;
        return new ExperienceGuardDecision(
            ExperienceGuardVerdict.Allowed,
            reason,
            normalized.Mode,
            percent,
            current,
            required,
            gain,
            projected,
            line.ReservedExp,
            line.ProtectionLimitExp);
    }

    private static ExperienceGuardDecision Denied(
        string reason,
        ExperienceGuardPolicy policy,
        decimal? currentExp,
        decimal? requiredExp,
        decimal? maxGainExp,
        ExperienceGuardThreshold? line) =>
        new(
            ExperienceGuardVerdict.Blocked,
            reason,
            policy.Mode,
            policy.EffectiveThresholdPercent,
            currentExp,
            requiredExp,
            maxGainExp,
            null,
            line?.ReservedExp,
            line?.ProtectionLimitExp);
}
