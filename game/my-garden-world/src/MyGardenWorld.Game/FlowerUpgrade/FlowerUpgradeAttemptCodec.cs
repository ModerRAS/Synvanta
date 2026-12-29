using System.Text.Json;
using System.Text.Json.Nodes;
using MyGardenWorld.Rules.FlowerUpgrade;

namespace MyGardenWorld.Game.FlowerUpgrade;

/// <summary>Strict version-1 canonical JSON codec for one flower upgrade attempt (or none).</summary>
public static class FlowerUpgradeAttemptCodec
{
    public static string Serialize(FlowerUpgradeAttempt? attempt)
    {
        if (attempt is not null && !IsValidAttempt(attempt))
            throw new ArgumentException("Invalid flower upgrade attempt.", nameof(attempt));
        var obj = new JsonObject
        {
            ["version"] = 1L,
            ["attempt"] = attempt is null ? null : new JsonObject
            {
                ["attemptId"] = attempt.AttemptId,
                ["flowerId"] = attempt.FlowerId,
                ["fromLevel"] = attempt.FromLevel,
                ["cost"] = new JsonObject
                {
                    ["flowerId"] = attempt.Cost.FlowerId,
                    ["currentLevel"] = attempt.Cost.CurrentLevel,
                    ["goldCost"] = attempt.Cost.GoldCost,
                    ["eliteItemId"] = attempt.Cost.EliteItemId,
                    ["eliteCost"] = attempt.Cost.EliteCost,
                },
                ["phase"] = (int)attempt.Phase,
                ["dispatchedAtUnixMs"] = attempt.DispatchedAtUnixMs,
            },
        };
        return obj.ToJsonString();
    }

    internal static bool IsValidAttempt(FlowerUpgradeAttempt? attempt)
    {
        if (attempt is null || attempt.AttemptId <= 0 || attempt.FlowerId <= 0 || attempt.FromLevel < 1
            || attempt.Cost.FlowerId != attempt.FlowerId || attempt.Cost.CurrentLevel != attempt.FromLevel
            || attempt.Cost.GoldCost <= 0 || attempt.Cost.EliteItemId <= 0 || attempt.Cost.EliteCost <= 0
            || !Enum.IsDefined(attempt.Phase)) return false;
        return attempt.Phase == FlowerUpgradeAttemptPhase.Pending
            ? attempt.DispatchedAtUnixMs is null
            : attempt.DispatchedAtUnixMs is > 0;
    }

    public static bool TryDeserialize(string? json, out FlowerUpgradeAttempt? attempt, out string? error)
    {
        attempt = null; error = null;
        if (string.IsNullOrWhiteSpace(json)) { error = "flower-upgrade-attempt-json-empty"; return false; }
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = false, CommentHandling = JsonCommentHandling.Disallow, MaxDepth = 8 }); var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) { error = "flower-upgrade-attempt-schema-invalid"; return false; }
            var names = new HashSet<string>(StringComparer.Ordinal); int count = 0, version = 0; var seenAttempt = false;
            foreach (var property in root.EnumerateObject())
            {
                count++;
                if (!names.Add(property.Name)) { error = "flower-upgrade-attempt-schema-invalid"; return false; }
                if (property.Name == "version")
                {
                    if (property.Value.ValueKind != JsonValueKind.Number || !property.Value.TryGetInt32(out version))
                    { error = "flower-upgrade-attempt-schema-invalid"; return false; }
                }
                else if (property.Name == "attempt")
                {
                    seenAttempt = true;
                    if (property.Value.ValueKind == JsonValueKind.Null) { attempt = null; }
                    else if (property.Value.ValueKind != JsonValueKind.Object || !TryReadAttempt(property.Value, out attempt, out error)) return false;
                }
                else { error = "flower-upgrade-attempt-schema-invalid"; return false; }
            }
            if (count != 2 || version != 1 || !seenAttempt) { error = "flower-upgrade-attempt-schema-invalid"; return false; }
            if (attempt is not null && !IsValidAttempt(attempt)) { error = "flower-upgrade-attempt-invalid"; return false; }
            return true;
        }
        catch (JsonException) { error = "flower-upgrade-attempt-json-invalid"; return false; }
    }

    private static bool TryReadAttempt(JsonElement element, out FlowerUpgradeAttempt? attempt, out string? error)
    {
        attempt = null; error = null;
        long attemptId = 0, flowerId = 0, dispatchedAt = 0; int fromLevel = 0, phase = -1; var seenDispatched = false; FlowerUpgradeCostRow? cost = null;
        var seen = new HashSet<string>(StringComparer.Ordinal); int count = 0;
        foreach (var property in element.EnumerateObject())
        {
            count++;
            if (!seen.Add(property.Name)) { error = "flower-upgrade-attempt-schema-invalid"; return false; }
            switch (property.Name)
            {
                case "attemptId":
                    if (property.Value.ValueKind != JsonValueKind.Number || !property.Value.TryGetInt64(out attemptId)) { error = "flower-upgrade-attempt-schema-invalid"; return false; }
                    break;
                case "flowerId":
                    if (property.Value.ValueKind != JsonValueKind.Number || !property.Value.TryGetInt64(out flowerId)) { error = "flower-upgrade-attempt-schema-invalid"; return false; }
                    break;
                case "fromLevel":
                    if (property.Value.ValueKind != JsonValueKind.Number || !property.Value.TryGetInt32(out fromLevel)) { error = "flower-upgrade-attempt-schema-invalid"; return false; }
                    break;
                case "cost":
                    if (property.Value.ValueKind != JsonValueKind.Object || !TryReadCost(property.Value, out cost, out error)) return false;
                    break;
                case "phase":
                    if (property.Value.ValueKind != JsonValueKind.Number || !property.Value.TryGetInt32(out phase)) { error = "flower-upgrade-attempt-schema-invalid"; return false; }
                    break;
                case "dispatchedAtUnixMs":
                    seenDispatched = true;
                    if (property.Value.ValueKind == JsonValueKind.Null) { dispatchedAt = 0; }
                    else if (property.Value.ValueKind != JsonValueKind.Number || !property.Value.TryGetInt64(out dispatchedAt)) { error = "flower-upgrade-attempt-schema-invalid"; return false; }
                    break;
                default: error = "flower-upgrade-attempt-schema-invalid"; return false;
            }
        }
        if (count != 6 || !seenDispatched || cost is null || phase < 0 || phase > 4) { error = "flower-upgrade-attempt-schema-invalid"; return false; }
        attempt = new FlowerUpgradeAttempt(attemptId, flowerId, fromLevel, cost, (FlowerUpgradeAttemptPhase)phase,
            dispatchedAt == 0 ? null : dispatchedAt);
        return true;
    }

    private static bool TryReadCost(JsonElement element, out FlowerUpgradeCostRow? cost, out string? error)
    {
        cost = null; error = null;
        long flowerId = 0, goldCost = 0, eliteItemId = 0, eliteCost = 0; int currentLevel = 0;
        var seen = new HashSet<string>(StringComparer.Ordinal); int count = 0;
        foreach (var property in element.EnumerateObject())
        {
            count++;
            if (!seen.Add(property.Name)) { error = "flower-upgrade-attempt-schema-invalid"; return false; }
            switch (property.Name)
            {
                case "flowerId":
                    if (property.Value.ValueKind != JsonValueKind.Number || !property.Value.TryGetInt64(out flowerId)) { error = "flower-upgrade-attempt-schema-invalid"; return false; }
                    break;
                case "currentLevel":
                    if (property.Value.ValueKind != JsonValueKind.Number || !property.Value.TryGetInt32(out currentLevel)) { error = "flower-upgrade-attempt-schema-invalid"; return false; }
                    break;
                case "goldCost":
                    if (property.Value.ValueKind != JsonValueKind.Number || !property.Value.TryGetInt64(out goldCost)) { error = "flower-upgrade-attempt-schema-invalid"; return false; }
                    break;
                case "eliteItemId":
                    if (property.Value.ValueKind != JsonValueKind.Number || !property.Value.TryGetInt64(out eliteItemId)) { error = "flower-upgrade-attempt-schema-invalid"; return false; }
                    break;
                case "eliteCost":
                    if (property.Value.ValueKind != JsonValueKind.Number || !property.Value.TryGetInt64(out eliteCost)) { error = "flower-upgrade-attempt-schema-invalid"; return false; }
                    break;
                default: error = "flower-upgrade-attempt-schema-invalid"; return false;
            }
        }
        if (count != 5) { error = "flower-upgrade-attempt-schema-invalid"; return false; }
        cost = new FlowerUpgradeCostRow(flowerId, currentLevel, goldCost, eliteItemId, eliteCost);
        return true;
    }
}