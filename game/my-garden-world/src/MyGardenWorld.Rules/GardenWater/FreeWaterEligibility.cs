using System.Text.Json.Nodes;
using MyGardenWorld.Rules.Pearl;

namespace MyGardenWorld.Rules.GardenWater;

public sealed record FreeWaterWindow(int StartHour, int EndHour);

public sealed record FreeWaterPlannedRequest(string Interface, int Idx)
{
    public const string RecvInterface = "gs.freeWater.recv";
}

/// <summary>Default-disabled pure eligibility precheck. It never sends recv, verifies reward, or reads config tables.</summary>
public sealed record FreeWaterEligibilityReport(
    bool PreflightOnly,
    bool WritesSupported,
    string Phase,
    string? Reason,
    int? ActiveSlotIndex,
    IReadOnlyList<int> ReceivedTodayIndices,
    FreeWaterPlannedRequest? PlannedRequest);

public static class FreeWaterEligibilityPlanner
{
    public const int DefaultThreshold = 16;
    public const string PhaseBlocked = "free-water-blocked";
    public const string PhaseReady = "free-water-preflight-ready";

    public static IReadOnlyList<FreeWaterWindow> DefaultWindows { get; } = [new(11, 14), new(17, 21)];

    public static FreeWaterEligibilityReport Plan(
        JsonNode? syncValue,
        IReadOnlyList<FreeWaterWindow>? windows,
        bool enabled,
        long? authoritativeWaterCount,
        int threshold,
        long nowUnixMs,
        TimeZoneInfo timeZone)
    {
        ArgumentNullException.ThrowIfNull(timeZone);
        if (!enabled) return Blocked("free-water-disabled");
        if (threshold < 0) return Blocked("free-water-threshold-invalid");
        if (authoritativeWaterCount is not { } water || water < 0) return Blocked("free-water-authority-unknown");
        var slots = windows ?? DefaultWindows;
        if (slots.Count == 0 || slots.Any(static slot => slot.StartHour < 0 || slot.EndHour > 24 || slot.StartHour >= slot.EndHour))
            return Blocked("free-water-window-config-invalid");
        if (!TryLedger(syncValue, out var ledger, out var ledgerReason) || ledger is null) return Blocked(ledgerReason!);
        if (!TryLocalNow(nowUnixMs, timeZone, out var today, out var minuteOfDay)) return Blocked("free-water-clock-invalid");
        int? active = null;
        for (var i = 0; i < slots.Count; i++)
        {
            var slot = slots[i];
            if (minuteOfDay >= slot.StartHour * 60 && minuteOfDay < slot.EndHour * 60) { active = i; break; }
        }
        if (active is null) return Blocked("free-water-no-active-window");
        if (water >= threshold) return Blocked("free-water-water-not-low");
        if (!TryReceivedIndices(ledger, today, timeZone, out var received, out var stateReason)) return Blocked(stateReason!);
        if (received.Contains(active.Value))
            return new(true, false, PhaseBlocked, "free-water-slot-already-received-today", active, received.Order().ToArray(), null);
        return new(true, false, PhaseReady, null, active, received.Order().ToArray(),
            new FreeWaterPlannedRequest(FreeWaterPlannedRequest.RecvInterface, active.Value));
    }

    /// <summary>Only a server-authoritative trusted value may enter this precheck; client arithmetic is rejected.</summary>
    public static FreeWaterEligibilityReport PlanWithAuthority(
        JsonNode? syncValue, IReadOnlyList<FreeWaterWindow>? windows, bool enabled, WaterAuthorityState? authority,
        int threshold, long nowUnixMs, TimeZoneInfo timeZone) =>
        Plan(syncValue, windows, enabled, authority is { Kind: WaterAuthorityKind.ServerAuthoritative } ? authority.Count : null,
            threshold, nowUnixMs, timeZone);

    internal static bool TryLedger(JsonNode? syncValue, out JsonObject? ledger, out string? reason)
    {
        ledger = null; reason = null;
        if (syncValue is not JsonObject root) { reason = "free-water-ledger-missing"; return false; }
        var direct = root["freeWater"] as JsonObject;
        var nested = root["freeWaterTot"] is JsonObject total ? total["freeWater"] as JsonObject : null;
        if (root.ContainsKey("freeWater") && root["freeWater"] is not null and not JsonObject
            || root.ContainsKey("freeWaterTot") && root["freeWaterTot"] is not null and not JsonObject)
        { reason = "free-water-ledger-shape-invalid"; return false; }
        if (direct is null && nested is null) { reason = "free-water-ledger-missing"; return false; }
        if (direct is not null && nested is not null && !JsonNode.DeepEquals(direct, nested))
        { reason = "free-water-ledger-conflict"; return false; }
        ledger = direct ?? nested; return true;
    }

    internal static bool TryReceivedIndices(JsonObject ledger, DateOnly today, TimeZoneInfo timeZone, out HashSet<int> indices, out string? reason)
    {
        indices = []; reason = null;
        if (!ledger.TryGetPropertyValue("rTime", out var rTimeNode) || rTimeNode is null
            || !PearlDailyFreePlanner.TryParseExplicitDate(rTimeNode, out var rTimeMs)
            || !PearlDailyFreePlanner.TryLocalDay(rTimeMs, timeZone, out var recordedDay))
        { reason = "free-water-ledger-time-unknown"; return false; }
        if (recordedDay != today) return true;
        if (!ledger.TryGetPropertyValue("recvIdx", out var idxNode) || idxNode is null) { reason = "free-water-received-indices-invalid"; return false; }
        if (idxNode is not JsonArray array) { reason = "free-water-received-indices-invalid"; return false; }
        foreach (var node in array)
        {
            if (!TryNonNegativeInt(node, out var idx)) { reason = "free-water-received-indices-invalid"; return false; }
            indices.Add(idx);
        }
        return true;
    }

    private static bool TryNonNegativeInt(JsonNode? node, out int value)
    {
        value = 0;
        if (node is not JsonValue json) return false;
        if (json.TryGetValue<double>(out var real))
        {
            if (!double.IsFinite(real) || real < 0 || real > int.MaxValue || Math.Truncate(real) != real) return false;
            value = (int)real; return true;
        }
        if (json.TryGetValue<long>(out var l) && l >= 0 && l <= int.MaxValue) { value = (int)l; return true; }
        if (json.TryGetValue<int>(out var i) && i >= 0) { value = i; return true; }
        return false;
    }

    private static bool TryLocalNow(long nowMs, TimeZoneInfo tz, out DateOnly today, out int minuteOfDay)
    {
        today = default; minuteOfDay = 0;
        if (nowMs <= 0) return false;
        try
        {
            var local = TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeMilliseconds(nowMs), tz);
            today = DateOnly.FromDateTime(local.DateTime);
            minuteOfDay = local.Hour * 60 + local.Minute;
            return true;
        }
        catch (Exception ex) when (ex is ArgumentOutOfRangeException or ArgumentException) { return false; }
    }

    private static FreeWaterEligibilityReport Blocked(string reason) => new(true, false, PhaseBlocked, reason, null, [], null);
}
