using System.Collections.Immutable;

namespace MyGardenWorld.Rules.SpecialOrders;

public enum SpecialOrderVideoCooldownScope
{
    Kind = 1,
    Box = 2,
}

/// <summary>Primitive-only canonical key: video:shareId:boxId when a box exists, otherwise video:shareId:kind.</summary>
public sealed record SpecialOrderVideoCooldownKey(long ShareId, SpecialOrderVideoCooldownScope Scope, long ScopeId);

public sealed record SpecialOrderVideoCooldownDecision(bool CoolingDown, long? UntilMs, string Reason);

/// <summary>
/// Pure failure cooldown projection for the legacy video key only. It does not classify server errors or
/// implement a video action/reward path. A caller must explicitly supply an observed failure or confirmed success.
/// </summary>
public static class SpecialOrderVideoFailureCooldownRules
{
    public const long FailureCooldownMs = 300_000;

    public static SpecialOrderVideoCooldownKey? TryCreateKey(long shareId, SpecialOrderKind kind, long? boxId)
    {
        if (shareId <= 0 || !Enum.IsDefined(kind)) return null;
        if (boxId is { } box) return box > 0 ? new(shareId, SpecialOrderVideoCooldownScope.Box, box) : null;
        return new(shareId, SpecialOrderVideoCooldownScope.Kind, (long)kind);
    }

    public static bool IsValid(SpecialOrderVideoCooldownKey? key) =>
        key is not null && key.ShareId > 0 && ((key.Scope == SpecialOrderVideoCooldownScope.Kind && key.ScopeId is 7 or 8)
            || (key.Scope == SpecialOrderVideoCooldownScope.Box && key.ScopeId > 0));

    private static bool IsValidState(ImmutableDictionary<SpecialOrderVideoCooldownKey, long>? failures)
    {
        if (failures is null) return false;
        foreach (var pair in failures)
        {
            if (!IsValid(pair.Key) || pair.Value < FailureCooldownMs) return false;
        }
        return true;
    }

    public static SpecialOrderVideoCooldownDecision Evaluate(
        ImmutableDictionary<SpecialOrderVideoCooldownKey, long>? failures,
        SpecialOrderVideoCooldownKey? key,
        long nowMs)
    {
        if (!IsValid(key)) return new(true, null, "video-cooldown-key-invalid-conservative");
        if (nowMs < 0) return new(true, null, "video-cooldown-time-invalid-conservative");
        if (failures is null) return new(true, null, "video-cooldown-state-missing-conservative");
        if (!IsValidState(failures)) return new(true, null, "video-cooldown-state-invalid-conservative");
        if (!failures.TryGetValue(key!, out var until)) return new(false, null, "video-cooldown-no-failure-entry");
        if (until > nowMs) return new(true, until, "video-cooldown-active");
        return new(false, until, "video-cooldown-expired");
    }

    /// <summary>Returns a new state; the input dictionary is never changed. Recorded means a value update only.</summary>
    public static SpecialOrderVideoCooldownUpdate RecordExplicitFailure(
        ImmutableDictionary<SpecialOrderVideoCooldownKey, long>? failures,
        SpecialOrderVideoCooldownKey? key,
        long failedAtMs)
    {
        if (!IsValid(key)) return new(false, failures, "video-cooldown-key-invalid");
        if (failedAtMs < 0 || failedAtMs > long.MaxValue - FailureCooldownMs) return new(false, failures, "video-cooldown-time-invalid");
        var state = failures ?? ImmutableDictionary<SpecialOrderVideoCooldownKey, long>.Empty;
        if (!IsValidState(state)) return new(false, failures, "video-cooldown-state-invalid");
        return new(true, state.SetItem(key!, failedAtMs + FailureCooldownMs), "video-cooldown-failure-recorded");
    }

    /// <summary>Clears exactly one canonical key only after a caller supplies explicit confirmed-success evidence.</summary>
    public static SpecialOrderVideoCooldownUpdate ClearAfterExplicitConfirmedSuccess(
        ImmutableDictionary<SpecialOrderVideoCooldownKey, long>? failures,
        SpecialOrderVideoCooldownKey? key)
    {
        if (!IsValid(key)) return new(false, failures, "video-cooldown-key-invalid");
        if (failures is null) return new(false, null, "video-cooldown-state-missing");
        if (!IsValidState(failures)) return new(false, failures, "video-cooldown-state-invalid");
        return new(true, failures.Remove(key!), "video-cooldown-confirmed-success-cleared");
    }
}

public sealed record SpecialOrderVideoCooldownUpdate(
    bool Applied,
    ImmutableDictionary<SpecialOrderVideoCooldownKey, long>? Failures,
    string Reason);
