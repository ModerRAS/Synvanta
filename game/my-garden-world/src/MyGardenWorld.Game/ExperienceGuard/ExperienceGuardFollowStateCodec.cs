using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using MyGardenWorld.Rules.ExperienceGuard;

namespace MyGardenWorld.Game.ExperienceGuard;

/// <summary>Strict version-1 canonical JSON codec for the immutable follow-mode guard state.</summary>
public static class ExperienceGuardFollowStateCodec
{
    public static string Serialize(ExperienceGuardFollowState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.CeilingLevel is < 0 || state.LastAuthoritativeLevel is < 0 || state.LastAuthoritativeExp is < 0m
            || (state.Breached && string.IsNullOrWhiteSpace(state.BreachReason)))
            throw new ArgumentException("Follow state values are out of range for persistence.", nameof(state));
        var obj = new JsonObject
        {
            ["version"] = 1L,
            ["ceilingLevel"] = state.CeilingLevel is { } c ? JsonValue.Create(c) : null,
            ["breached"] = state.Breached,
            ["breachReason"] = state.BreachReason is { } r ? JsonValue.Create(r) : null,
            ["lastAuthoritativeLevel"] = state.LastAuthoritativeLevel is { } l ? JsonValue.Create(l) : null,
            ["lastAuthoritativeExp"] = state.LastAuthoritativeExp is { } e ? JsonValue.Create(e) : null,
        };
        return obj.ToJsonString();
    }

    public static bool TryDeserialize(string? json, out ExperienceGuardFollowState? state, out string? error)
    {
        state = null;
        error = null;
        if (string.IsNullOrWhiteSpace(json)) { error = "experience-guard-follow-json-empty"; return false; }
        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = false, CommentHandling = JsonCommentHandling.Disallow, MaxDepth = 8 });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) { error = "experience-guard-follow-schema-invalid"; return false; }
            var names = new HashSet<string>(StringComparer.Ordinal);
            int count = 0;
            JsonElement versionElement = default, ceilingElement = default, breachedElement = default,
                breachReasonElement = default, lastLevelElement = default, lastExpElement = default;
            bool versionSeen = false, ceilingSeen = false, breachedSeen = false, breachReasonSeen = false,
                lastLevelSeen = false, lastExpSeen = false;
            foreach (var property in root.EnumerateObject())
            {
                count++;
                if (!names.Add(property.Name)) { error = "experience-guard-follow-schema-invalid"; return false; }
                switch (property.Name)
                {
                    case "version": versionElement = property.Value; versionSeen = true; break;
                    case "ceilingLevel": ceilingElement = property.Value; ceilingSeen = true; break;
                    case "breached": breachedElement = property.Value; breachedSeen = true; break;
                    case "breachReason": breachReasonElement = property.Value; breachReasonSeen = true; break;
                    case "lastAuthoritativeLevel": lastLevelElement = property.Value; lastLevelSeen = true; break;
                    case "lastAuthoritativeExp": lastExpElement = property.Value; lastExpSeen = true; break;
                    default: error = "experience-guard-follow-schema-invalid"; return false;
                }
            }
            if (!versionSeen || versionElement.ValueKind != JsonValueKind.Number
                || !versionElement.TryGetInt64(out var version) || version != 1)
            { error = "experience-guard-follow-version-unsupported"; return false; }
            if (count != 6 || !ceilingSeen || !breachedSeen || !breachReasonSeen || !lastLevelSeen || !lastExpSeen)
            { error = "experience-guard-follow-schema-invalid"; return false; }
            if (!TryReadNullableLong(ceilingElement, out var ceiling) || !TryReadNullableLong(lastLevelElement, out var lastLevel)
                || !TryReadNullableDecimal(lastExpElement, out var lastExp)
                || !TryReadNullableText(breachReasonElement, out var breachReason)
                || (breachedElement.ValueKind != JsonValueKind.True && breachedElement.ValueKind != JsonValueKind.False))
            { error = "experience-guard-follow-schema-invalid"; return false; }
            var breached = breachedElement.ValueKind == JsonValueKind.True;
            if (ceiling is < 0 || lastLevel is < 0 || lastExp is < 0m || (breached && string.IsNullOrWhiteSpace(breachReason)))
            { error = "experience-guard-follow-state-invalid"; return false; }
            state = new ExperienceGuardFollowState(ceiling, breached, breachReason, lastLevel, lastExp);
            return true;
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException or FormatException or InvalidOperationException)
        { error = "experience-guard-follow-json-invalid"; return false; }
    }

    private static bool TryReadNullableLong(JsonElement element, out long? value)
    {
        value = null;
        if (element.ValueKind == JsonValueKind.Null) return true;
        if (element.ValueKind != JsonValueKind.Number || !element.TryGetInt64(out var parsed)) return false;
        value = parsed;
        return true;
    }

    private static bool TryReadNullableDecimal(JsonElement element, out decimal? value)
    {
        value = null;
        if (element.ValueKind == JsonValueKind.Null) return true;
        if (element.ValueKind != JsonValueKind.Number || !element.TryGetDecimal(out var parsed)) return false;
        value = parsed;
        return true;
    }

    private static bool TryReadNullableText(JsonElement element, out string? value)
    {
        value = null;
        if (element.ValueKind == JsonValueKind.Null) return true;
        if (element.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(element.GetString())) return false;
        value = element.GetString();
        return true;
    }
}
