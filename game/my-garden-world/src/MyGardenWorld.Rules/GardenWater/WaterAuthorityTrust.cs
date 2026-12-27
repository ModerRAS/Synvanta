namespace MyGardenWorld.Rules.GardenWater;

public enum WaterAuthorityKind
{
    Invalidated = 0,
    ServerAuthoritative = 1,
    ClientComputedFromServerBaseline = 2,
}

/// <summary>In-memory balance trust tag only; it has no snapshot age/freshness verification or persistence.</summary>
public sealed record WaterAuthorityState(
    WaterAuthorityKind Kind,
    long? Count,
    string? SourcePath,
    long? ObservedAtUnixMs)
{
    public static WaterAuthorityState Invalidated { get; } = new(WaterAuthorityKind.Invalidated, null, null, null);
    public bool CanAuthorizeSpend => Kind == WaterAuthorityKind.ServerAuthoritative && Count is >= 0;
    public bool CanConfirmReceipt => Kind == WaterAuthorityKind.ServerAuthoritative && Count is >= 0;

    public static WaterAuthorityState FromServerSnapshot(WaterDropAuthorityReport report, long observedAtUnixMs)
    {
        ArgumentNullException.ThrowIfNull(report);
        return report is { Known: true, Count: >= 0 } && observedAtUnixMs > 0
            ? new(WaterAuthorityKind.ServerAuthoritative, report.Count, report.SourcePath, observedAtUnixMs)
            : Invalidated;
    }

    /// <summary>Client arithmetic on an authoritative baseline is explicitly non-authoritative.</summary>
    public WaterAuthorityState ComputeClientFromServerBaseline(long delta, long observedAtUnixMs)
    {
        if (Kind != WaterAuthorityKind.ServerAuthoritative || Count is not { } baseline || observedAtUnixMs <= 0) return Invalidated;
        long next;
        try { next = checked(baseline + delta); }
        catch (OverflowException) { return Invalidated; }
        return next < 0
            ? Invalidated
            : new(WaterAuthorityKind.ClientComputedFromServerBaseline, next, SourcePath, observedAtUnixMs);
    }

    /// <summary>Mandatory after any water-source-changing action; old authority is never reused.</summary>
    public WaterAuthorityState AfterWaterSourceDelta() => Kind == WaterAuthorityKind.Invalidated ? this : Invalidated;
}
