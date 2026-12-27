using System.Text.Json.Nodes;

namespace MyGardenWorld.Rules.GardenWater;

/// <summary>A complete server waterwheel state; advList entries are positive bucket ordinals.</summary>
public sealed record WaterwheelServerSnapshot(long ClaimedCount, IReadOnlyList<int> VideoBucketNumbers);

public sealed record WaterwheelServerStateRead(bool Known, string? Error, WaterwheelServerSnapshot? Snapshot)
{
    public static WaterwheelServerStateRead Unknown(string error) => new(false, error, null);
}

/// <summary>Read-only server count/video ordinals. It never generates, claims, or skips a bucket.</summary>
public static class WaterwheelServerStateReader
{
    public static WaterwheelServerStateRead Read(JsonNode? syncValue)
    {
        if (syncValue is not JsonObject root) return WaterwheelServerStateRead.Unknown("waterwheel-state-missing");
        var hasDirect = root.TryGetPropertyValue("waterwheel", out var directNode);
        var hasTotal = root.TryGetPropertyValue("waterwheelTot", out var totalNode);
        JsonObject? direct = null; JsonObject? nested = null;
        if (hasDirect && directNode is not null)
        {
            if (directNode is not JsonObject d) return WaterwheelServerStateRead.Unknown("waterwheel-state-shape-invalid");
            direct = d;
        }
        if (hasTotal && totalNode is not null)
        {
            if (totalNode is not JsonObject total) return WaterwheelServerStateRead.Unknown("waterwheel-state-shape-invalid");
            if (total.TryGetPropertyValue("waterwheel", out var inner) && inner is not null)
            {
                if (inner is not JsonObject n) return WaterwheelServerStateRead.Unknown("waterwheel-state-shape-invalid");
                nested = n;
            }
        }
        if (direct is null && nested is null) return WaterwheelServerStateRead.Unknown("waterwheel-state-missing");
        if (direct is not null && nested is not null && !JsonNode.DeepEquals(direct, nested))
            return WaterwheelServerStateRead.Unknown("waterwheel-state-conflict");
        var state = direct ?? nested!;
        if (!state.TryGetPropertyValue("count", out var countNode) || countNode is null
            || !TryLong(countNode, out var count) || count < 0)
            return WaterwheelServerStateRead.Unknown("waterwheel-state-count-invalid");
        if (!state.TryGetPropertyValue("advList", out var videoNode) || videoNode is not JsonArray videos)
            return WaterwheelServerStateRead.Unknown("waterwheel-state-video-list-invalid");
        var ordinals = new SortedSet<int>();
        foreach (var node in videos)
        {
            if (node is null || !TryLong(node, out var ordinal) || ordinal <= 0 || ordinal > int.MaxValue)
                return WaterwheelServerStateRead.Unknown("waterwheel-state-video-list-invalid");
            ordinals.Add((int)ordinal);
        }
        return new(true, null, new(count, ordinals.ToArray()));
    }

    private static bool TryLong(JsonNode? node, out long number)
    {
        number = 0;
        if (node is not JsonValue value) return false;
        if (value.TryGetValue<double>(out var real))
        {
            if (!double.IsFinite(real) || Math.Truncate(real) != real || real < long.MinValue || real > long.MaxValue) return false;
            number = (long)real; return true;
        }
        if (value.TryGetValue<long>(out number)) return true;
        if (value.TryGetValue<int>(out var small)) { number = small; return true; }
        return false;
    }
}

/// <summary>Server quota and next ordinal hint only. Local stored bucket existence is deliberately unknown.</summary>
public sealed record WaterwheelQuotaProjection(
    bool PreflightOnly,
    bool WritesSupported,
    bool Known,
    string? Reason,
    long ClaimedBucketCount,
    long DailyLimit,
    long RemainingClaimCount,
    long? NextClaimOrdinalCandidate,
    bool NextCandidateMarkedVideo,
    bool LocalStoredBucketKnown);

public static class WaterwheelQuotaPlanner
{
    public static WaterwheelQuotaProjection Evaluate(WaterwheelServerStateRead? server, WaterwheelStaticConfig? config)
    {
        if (config is null || !config.Available)
            return Unknown("waterwheel-config-unavailable", server, config);
        if (server is null || !server.Known || server.Snapshot is null)
            return Unknown("waterwheel-server-state-unknown", server, config);
        var snapshot = server.Snapshot;
        var remaining = snapshot.ClaimedCount >= config.BucketGetMax ? 0 : config.BucketGetMax - snapshot.ClaimedCount;
        long? next = remaining > 0 ? snapshot.ClaimedCount + 1 : null;
        var markedVideo = next is <= int.MaxValue && snapshot.VideoBucketNumbers.Contains((int)next.Value);
        return new(true, false, true, null, snapshot.ClaimedCount, config.BucketGetMax, remaining, next, markedVideo, false);
    }

    private static WaterwheelQuotaProjection Unknown(string reason, WaterwheelServerStateRead? server, WaterwheelStaticConfig? config) =>
        new(true, false, false, reason, server?.Snapshot?.ClaimedCount ?? 0, config?.Available == true ? config.BucketGetMax : 0,
            0, null, false, false);
}
