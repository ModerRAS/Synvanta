using System.Globalization;
using System.Text.Json.Nodes;

namespace MyGardenWorld.Rules.GardenWater;

/// <summary>Server-snapshot water balance only. Client-computed baselines are deliberately not accepted by this reader.</summary>
public sealed record WaterDropAuthorityReport(bool Known, long? Count, string? SourcePath, string? Issue);

public static class WaterDropAuthorityReader
{
    public const string WaterItemKey = "7";

    private static readonly string[][] CandidatePaths =
    [
        ["$usrTot", "data", "bag"], ["$usrTot", "data", "itemMap"],
        ["$usrTot", "usr", "bag"], ["$usrTot", "usr", "itemMap"],
        ["$usrTot", "bag"], ["$usrTot", "itemMap"], ["$usrTot", "oi", "bd"], ["oi", "bd"],
    ];

    public static WaterDropAuthorityReport Read(JsonNode? syncValue)
    {
        if (syncValue is not JsonObject root) return Unknown("water-drop-authority-unavailable");
        foreach (var segments in CandidatePaths)
        {
            var traverse = Traverse(root, segments, out var map, out var path);
            if (traverse == TraverseResult.InvalidShape) return Unknown("water-drop-map-shape-invalid:" + path);
            if (traverse == TraverseResult.Missing || map is not JsonObject bag || !bag.TryGetPropertyValue(WaterItemKey, out var value)) continue;
            var source = FormatPath(segments);
            if (value is null || !TryNonNegativeInteger(value, out var count)) return Unknown("water-drop-balance-invalid:" + source);
            return new(true, count, source, null);
        }
        return Unknown("water-drop-authority-unavailable");
    }

    private enum TraverseResult { Found, Missing, InvalidShape }

    private static TraverseResult Traverse(JsonObject root, string[] segments, out JsonObject? map, out string path)
    {
        map = null; path = "";
        JsonNode? current = root;
        foreach (var segment in segments)
        {
            path = path.Length == 0 ? segment : path + "." + segment;
            if (current is null) return TraverseResult.Missing;
            if (current is not JsonObject obj) return TraverseResult.InvalidShape;
            if (!obj.TryGetPropertyValue(segment, out current)) return TraverseResult.Missing;
            if (current is null) return TraverseResult.Missing;
        }
        if (current is not JsonObject final) return TraverseResult.InvalidShape;
        map = final;
        return TraverseResult.Found;
    }

    private static string FormatPath(string[] segments)
    {
        var path = segments[0];
        for (var i = 1; i < segments.Length; i++) path += "." + segments[i];
        return path + "[7]";
    }

    private static bool TryNonNegativeInteger(JsonNode node, out long value)
    {
        value = 0;
        if (node is not JsonValue json) return false;
        if (json.TryGetValue<double>(out var real))
        {
            if (!double.IsFinite(real) || real < 0 || Math.Truncate(real) != real || real > long.MaxValue) return false;
            value = (long)real; return true;
        }
        if (json.TryGetValue<string>(out var text))
            return long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);
        if (json.TryGetValue<long>(out value)) return value >= 0;
        if (json.TryGetValue<int>(out var small)) { value = small; return small >= 0; }
        return false;
    }

    private static WaterDropAuthorityReport Unknown(string issue) => new(false, null, null, issue);
}
