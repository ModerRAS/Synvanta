namespace MyGardenWorld.Rules.FlowerRack;

public sealed record FlowerRackDoubleGoldWindow(bool CanUseDoubleGold, string Reason);

/// <summary>Pure double-gold window gate (R-08): the double-gold path needs the explicit
/// switch on, a trusted clock, and at least 60_000 ms of remaining double-gold time.
/// Anything else falls back to the ordinary sell path; never a write by itself.</summary>
public static class FlowerRackDoubleGoldWindowRules
{
    public const long MinRemainingMs = 60_000;
    public const string ReasonDisabled = "flower-rack-double-gold-disabled";
    public const string ReasonTimeUntrusted = "flower-rack-double-gold-time-untrusted";
    public const string ReasonBelowMinimum = "flower-rack-double-gold-below-minimum";
    public const string ReasonInvalidInput = "flower-rack-double-gold-input-invalid";
    public const string ReasonOpen = "flower-rack-double-gold-open";

    public static FlowerRackDoubleGoldWindow Evaluate(bool allowed, bool timeTrusted, long remainingMs)
    {
        if (!allowed) return new(false, ReasonDisabled);
        if (!timeTrusted) return new(false, ReasonTimeUntrusted);
        if (remainingMs < 0) return new(false, ReasonInvalidInput);
        if (remainingMs < MinRemainingMs) return new(false, ReasonBelowMinimum);
        return new(true, ReasonOpen);
    }
}