using System.Globalization;
using System.Text.Json;

namespace MyGardenWorld.Rules.WeeklyRewards;

/// <summary>
/// Strict v1 JSON codec for one in-memory round budget. Shape and invariants do not prove a real account, round,
/// settlement or permission. Unknown keys, duplicates and malformed nested identities are rejected.
/// </summary>
public static class WeeklyRewardRoundBudgetCodec
{
    public static string Serialize(WeeklyRewardRoundState? state)
    {
        if (!WeeklyRewardRoundBudgetRules.IsValid(state)) throw new ArgumentException("Invalid weekly reward round state.", nameof(state));
        var s = state!;
        return FormattableString.Invariant(
            $"{{\"version\":1,\"attemptsStarted\":{s.AttemptsStarted},\"phase\":{(int)s.Phase},\"activeAction\":{IdentityJson(s.ActiveAction)}}}");
    }

    public static bool TryDeserialize(string? json, out WeeklyRewardRoundState? state, out string? error)
    {
        state = null; error = null;
        if (string.IsNullOrWhiteSpace(json)) { error = "weekly-round-json-empty"; return false; }
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = false, CommentHandling = JsonCommentHandling.Disallow, MaxDepth = 8 }); var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) { error = "weekly-round-schema-invalid"; return false; }
            var names = new HashSet<string>(StringComparer.Ordinal); int count = 0, version = 0, attempts = 0, phase = 0; WeeklyRewardActionIdentity? action = null;
            foreach (var p in root.EnumerateObject())
            {
                count++;
                if (!names.Add(p.Name)) { error = "weekly-round-schema-invalid"; return false; }
                switch (p.Name)
                {
                    case "version": if (!TryInt(p.Value, out var v)) return Schema(out error); version = v; break;
                    case "attemptsStarted": if (!TryInt(p.Value, out var a)) return Schema(out error); attempts = a; break;
                    case "phase": if (!TryInt(p.Value, out var ph)) return Schema(out error); phase = ph; break;
                    case "activeAction":
                        if (p.Value.ValueKind == JsonValueKind.Null) action = null;
                        else if (!TryIdentity(p.Value, out action)) return Schema(out error);
                        break;
                    default: return Schema(out error);
                }
            }
            if (count != 4) return Schema(out error);
            if (version != 1) { error = "weekly-round-version-unsupported"; return false; }
            if (phase is < 0 or > 3) return Schema(out error);
            var candidate = new WeeklyRewardRoundState(attempts, action, (WeeklyRewardRoundPhase)phase);
            if (!WeeklyRewardRoundBudgetRules.IsValid(candidate)) { error = "weekly-round-state-invalid"; return false; }
            state = candidate; return true;
        }
        catch (JsonException) { error = "weekly-round-json-invalid"; return false; }
    }

    private static bool Schema(out string? error) { error = "weekly-round-schema-invalid"; return false; }

    private static string IdentityJson(WeeklyRewardActionIdentity? identity)
    {
        if (identity is null) return "null";
        return $"{{\"kind\":{(int)identity.Kind},\"accountScope\":{JsonSerializer.Serialize(identity.AccountScope)},\"weeklyTaskId\":{Long(identity.WeeklyTaskId)},\"businessWeekKey\":{JsonSerializer.Serialize(identity.BusinessWeekKey)},\"gradeIndex\":{Int(identity.GradeIndex)},\"classify\":{Long(identity.Classify)},\"level\":{Long(identity.Level)},\"roadNodeId\":{Long(identity.RoadNodeId)}}}";
    }

    private static string Long(long? value) => value is { } v ? v.ToString(CultureInfo.InvariantCulture) : "null";
    private static string Int(int? value) => value is { } v ? v.ToString(CultureInfo.InvariantCulture) : "null";

    private static bool TryIdentity(JsonElement element, out WeeklyRewardActionIdentity? identity)
    {
        identity = null;
        if (element.ValueKind != JsonValueKind.Object) return false;
        var names = new HashSet<string>(StringComparer.Ordinal); int count = 0; int kind = 0; string? account = null, week = null; long? task = null, classify = null, level = null, node = null; int? index = null;
        foreach (var p in element.EnumerateObject())
        {
            count++;
            if (!names.Add(p.Name)) return false;
            switch (p.Name)
            {
                case "kind": if (!TryInt(p.Value, out var k)) return false; kind = k; break;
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

    private static bool TryInt(JsonElement e, out int v)
    { v = default; return e.ValueKind == JsonValueKind.Number && e.TryGetInt32(out v); }
    private static bool TryNullableInt(JsonElement e, out int? v)
    { v = null; if (e.ValueKind == JsonValueKind.Null) return true; if (e.ValueKind == JsonValueKind.Number && e.TryGetInt32(out var parsed)) { v = parsed; return true; } return false; }
    private static bool TryNullableLong(JsonElement e, out long? v)
    { v = null; if (e.ValueKind == JsonValueKind.Null) return true; if (e.ValueKind == JsonValueKind.Number && e.TryGetInt64(out var parsed)) { v = parsed; return true; } return false; }
    private static bool TryString(JsonElement e, out string? v)
    { v = null; if (e.ValueKind == JsonValueKind.Null) return true; if (e.ValueKind != JsonValueKind.String) return false; v = e.GetString(); return true; }
}
