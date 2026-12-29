using System.Globalization;
using System.Text.Json;

namespace MyGardenWorld.Rules.WeeklyRewards;

/// <summary>Strict v1 JSON codec for one identity-bound weekly/growth failure cooldown. It is not proof of rejection.</summary>
public static class WeeklyRewardActionCooldownCodec
{
    public static string Serialize(WeeklyRewardActionCooldown? cooldown)
    {
        if (!WeeklyRewardActionCooldownRules.IsValid(cooldown)) throw new ArgumentException("Invalid weekly reward action cooldown.", nameof(cooldown));
        var until = cooldown!.BlockedUntilUnixMs is { } value ? value.ToString(CultureInfo.InvariantCulture) : "null";
        return $"{{\"version\":1,\"blockedUntilUnixMs\":{until},\"activeAction\":{IdentityJson(cooldown.Identity)}}}";
    }

    public static bool TryDeserialize(string? json, out WeeklyRewardActionCooldown? cooldown, out string? error)
    {
        cooldown = null; error = null;
        if (string.IsNullOrWhiteSpace(json)) { error = "weekly-cooldown-json-empty"; return false; }
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = false, CommentHandling = JsonCommentHandling.Disallow, MaxDepth = 8 }); var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) { error = "weekly-cooldown-schema-invalid"; return false; }
            var names = new HashSet<string>(StringComparer.Ordinal); int count = 0, version = 0; long? until = null; WeeklyRewardActionIdentity? identity = null;
            foreach (var p in root.EnumerateObject())
            {
                count++; if (!names.Add(p.Name)) return Schema(out error);
                switch (p.Name)
                {
                    case "version": if (!TryInt(p.Value, out version)) return Schema(out error); break;
                    case "blockedUntilUnixMs": if (!TryNullableLong(p.Value, out until)) return Schema(out error); break;
                    case "activeAction": if (!TryIdentity(p.Value, out identity)) return Schema(out error); break;
                    default: return Schema(out error);
                }
            }
            if (count != 3 || identity is null) return Schema(out error);
            if (version != 1) { error = "weekly-cooldown-version-unsupported"; return false; }
            var candidate = new WeeklyRewardActionCooldown(identity, until);
            if (!WeeklyRewardActionCooldownRules.IsValid(candidate)) { error = "weekly-cooldown-state-invalid"; return false; }
            cooldown = candidate; return true;
        }
        catch (JsonException) { error = "weekly-cooldown-json-invalid"; return false; }
    }

    private static bool Schema(out string? error) { error = "weekly-cooldown-schema-invalid"; return false; }

    private static string IdentityJson(WeeklyRewardActionIdentity identity) =>
        $"{{\"kind\":{(int)identity.Kind},\"accountScope\":{JsonSerializer.Serialize(identity.AccountScope)},\"weeklyTaskId\":{Long(identity.WeeklyTaskId)},\"businessWeekKey\":{JsonSerializer.Serialize(identity.BusinessWeekKey)},\"gradeIndex\":{Int(identity.GradeIndex)},\"classify\":{Long(identity.Classify)},\"level\":{Long(identity.Level)},\"roadNodeId\":{Long(identity.RoadNodeId)}}}";
    private static string Long(long? value) => value is { } v ? v.ToString(CultureInfo.InvariantCulture) : "null";
    private static string Int(int? value) => value is { } v ? v.ToString(CultureInfo.InvariantCulture) : "null";

    private static bool TryIdentity(JsonElement element, out WeeklyRewardActionIdentity? identity)
    {
        identity = null;
        if (element.ValueKind != JsonValueKind.Object) return false;
        var names = new HashSet<string>(StringComparer.Ordinal); int count = 0, kind = 0; string? account = null, week = null; long? task = null, classify = null, level = null, node = null; int? index = null;
        foreach (var p in element.EnumerateObject())
        {
            count++; if (!names.Add(p.Name)) return false;
            switch (p.Name)
            {
                case "kind": if (!TryInt(p.Value, out kind)) return false; break;
                case "accountScope": if (!TryString(p.Value, out account)) return false; break;
                case "weeklyTaskId": if (!TryNullableLong(p.Value, out task)) return false; break;
                case "businessWeekKey": if (!TryString(p.Value, out week)) return false; break;
                case "gradeIndex": if (!TryNullableInt(p.Value, out index)) return false; break;
                case "classify": if (!TryNullableLong(p.Value, out classify)) return false; break;
                case "level": if (!TryNullableLong(p.Value, out level)) return false; break;
                case "roadNodeId": if (!TryNullableLong(p.Value, out node)) return false; break;
                default: return false;
            }
        }
        if (count != 8) return false;
        var candidate = new WeeklyRewardActionIdentity((WeeklyRewardActionKind)kind, account, task, week, index, classify, level, node);
        if (!WeeklyRewardActionIdentity.IsValid(candidate)) return false;
        identity = candidate; return true;
    }

    private static bool TryInt(JsonElement e, out int v) { v = default; return e.ValueKind == JsonValueKind.Number && e.TryGetInt32(out v); }
    private static bool TryNullableInt(JsonElement e, out int? v) { v = null; if (e.ValueKind == JsonValueKind.Null) return true; if (e.ValueKind == JsonValueKind.Number && e.TryGetInt32(out var parsed)) { v = parsed; return true; } return false; }
    private static bool TryNullableLong(JsonElement e, out long? v) { v = null; if (e.ValueKind == JsonValueKind.Null) return true; if (e.ValueKind == JsonValueKind.Number && e.TryGetInt64(out var parsed)) { v = parsed; return true; } return false; }
    private static bool TryString(JsonElement e, out string? v) { v = null; if (e.ValueKind == JsonValueKind.Null) return true; if (e.ValueKind != JsonValueKind.String) return false; v = e.GetString(); return true; }
}
