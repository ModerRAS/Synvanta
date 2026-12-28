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
        JsonNode? root;
        try { root = JsonNode.Parse(json); }
        catch (JsonException) { error = "experience-guard-follow-json-invalid"; return false; }
        if (root is not JsonObject obj || obj.Count != 6) { error = "experience-guard-follow-schema-invalid"; return false; }
        if (!obj.TryGetPropertyValue("version", out var versionNode) || versionNode is not JsonValue versionValue
            || !versionValue.TryGetValue<long>(out var version) || version != 1)
        { error = "experience-guard-follow-version-unsupported"; return false; }
        if (!TryReadNullableLong(obj, "ceilingLevel", out var ceiling) || !TryReadNullableLong(obj, "lastAuthoritativeLevel", out var lastLevel)
            || !TryReadNullableDecimal(obj, "lastAuthoritativeExp", out var lastExp)
            || !TryReadNullableText(obj, "breachReason", out var breachReason)
            || !obj.TryGetPropertyValue("breached", out var breachedNode) || breachedNode is not JsonValue breachedValue
            || !breachedValue.TryGetValue<bool>(out var breached))
        { error = "experience-guard-follow-schema-invalid"; return false; }
        if (ceiling is < 0 || lastLevel is < 0 || lastExp is < 0m || (breached && string.IsNullOrWhiteSpace(breachReason)))
        { error = "experience-guard-follow-state-invalid"; return false; }
        state = new ExperienceGuardFollowState(ceiling, breached, breachReason, lastLevel, lastExp);
        return true;
    }

    private static bool TryReadNullableLong(JsonObject obj, string name, out long? value)
    {
        value = null;
        if (!obj.TryGetPropertyValue(name, out var node)) return false;
        if (node is null) return true;
        if (node is not JsonValue jsonValue || !jsonValue.TryGetValue<long>(out var parsed)) return false;
        value = parsed;
        return true;
    }

    private static bool TryReadNullableDecimal(JsonObject obj, string name, out decimal? value)
    {
        value = null;
        if (!obj.TryGetPropertyValue(name, out var node)) return false;
        if (node is null) return true;
        if (node is not JsonValue jsonValue || !jsonValue.TryGetValue<decimal>(out var parsed)) return false;
        value = parsed;
        return true;
    }

    private static bool TryReadNullableText(JsonObject obj, string name, out string? value)
    {
        value = null;
        if (!obj.TryGetPropertyValue(name, out var node)) return false;
        if (node is null) return true;
        if (node is not JsonValue jsonValue || !jsonValue.TryGetValue<string>(out var parsed) || string.IsNullOrWhiteSpace(parsed)) return false;
        value = parsed;
        return true;
    }
}
