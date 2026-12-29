using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace MyGardenWorld.Rules.SpecialOrders;

/// <summary>
/// Strict v1 JSON codec for the pure video failure cooldown dictionary. It proves only structural roundtrip,
/// not that any failure happened, and does not implement a video action, reward or transport.</summary>
public static class SpecialOrderVideoFailureCooldownCodec
{
    public static string Serialize(ImmutableDictionary<SpecialOrderVideoCooldownKey, long>? failures)
    {
        if (failures is null) throw new ArgumentException("Missing video cooldown state.", nameof(failures));
        foreach (var pair in failures)
        {
            if (!SpecialOrderVideoFailureCooldownRules.IsValid(pair.Key) || pair.Value < SpecialOrderVideoFailureCooldownRules.FailureCooldownMs)
                throw new ArgumentException("Invalid video cooldown entry.", nameof(failures));
        }
        var sb = new StringBuilder("{\"version\":1,\"entries\":[");
        var first = true;
        foreach (var pair in failures.OrderBy(p => p.Key.ShareId).ThenBy(p => (int)p.Key.Scope).ThenBy(p => p.Key.ScopeId))
        {
            if (!first) sb.Append(',');
            first = false;
            sb.Append("{\"shareId\":").Append(pair.Key.ShareId.ToString(CultureInfo.InvariantCulture))
              .Append(",\"scope\":").Append(((int)pair.Key.Scope).ToString(CultureInfo.InvariantCulture))
              .Append(",\"scopeId\":").Append(pair.Key.ScopeId.ToString(CultureInfo.InvariantCulture))
              .Append(",\"untilUnixMs\":").Append(pair.Value.ToString(CultureInfo.InvariantCulture)).Append('}');
        }
        return sb.Append("]}").ToString();
    }

    public static bool TryDeserialize(string? json, out ImmutableDictionary<SpecialOrderVideoCooldownKey, long>? failures, out string? error)
    {
        failures = null; error = null;
        if (string.IsNullOrWhiteSpace(json)) { error = "special-video-cooldown-json-empty"; return false; }
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = false, CommentHandling = JsonCommentHandling.Disallow, MaxDepth = 8 }); var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) { error = "special-video-cooldown-schema-invalid"; return false; }
            var names = new HashSet<string>(StringComparer.Ordinal); int count = 0, version = 0; var rawEntries = new List<JsonElement>();
            foreach (var p in root.EnumerateObject())
            {
                count++; if (!names.Add(p.Name)) { error = "special-video-cooldown-schema-invalid"; return false; }
                switch (p.Name)
                {
                    case "version": if (!TryInt(p.Value, out version)) { error = "special-video-cooldown-schema-invalid"; return false; } break;
                    case "entries": if (p.Value.ValueKind != JsonValueKind.Array || rawEntries.Count != 0) { error = "special-video-cooldown-schema-invalid"; return false; } foreach (var item in p.Value.EnumerateArray()) rawEntries.Add(item); break;
                    default: error = "special-video-cooldown-schema-invalid"; return false;
                }
            }
            if (count != 2) { error = "special-video-cooldown-schema-invalid"; return false; }
            if (version != 1) { error = "special-video-cooldown-version-unsupported"; return false; }
            var builder = ImmutableDictionary.CreateBuilder<SpecialOrderVideoCooldownKey, long>();
            foreach (var item in rawEntries)
            {
                if (!TryEntry(item, out var key, out var until)) { error = "special-video-cooldown-schema-invalid"; return false; }
                if (!SpecialOrderVideoFailureCooldownRules.IsValid(key) || until < SpecialOrderVideoFailureCooldownRules.FailureCooldownMs || builder.ContainsKey(key!))
                { error = "special-video-cooldown-state-invalid"; return false; }
                builder.Add(key!, until);
            }
            failures = builder.ToImmutable(); return true;
        }
        catch (JsonException) { error = "special-video-cooldown-json-invalid"; return false; }
    }

    private static bool TryEntry(JsonElement item, out SpecialOrderVideoCooldownKey? key, out long until)
    {
        key = null; until = 0;
        if (item.ValueKind != JsonValueKind.Object) return false;
        var names = new HashSet<string>(StringComparer.Ordinal); int count = 0, scope = 0; long shareId = 0, scopeId = 0, untilRaw = 0;
        foreach (var p in item.EnumerateObject())
        {
            count++; if (!names.Add(p.Name)) return false;
            switch (p.Name)
            {
                case "shareId": if (p.Value.ValueKind != JsonValueKind.Number || !p.Value.TryGetInt64(out shareId)) return false; break;
                case "scope": if (p.Value.ValueKind != JsonValueKind.Number || !p.Value.TryGetInt32(out scope)) return false; break;
                case "scopeId": if (p.Value.ValueKind != JsonValueKind.Number || !p.Value.TryGetInt64(out scopeId)) return false; break;
                case "untilUnixMs": if (p.Value.ValueKind != JsonValueKind.Number || !p.Value.TryGetInt64(out untilRaw)) return false; break;
                default: return false;
            }
        }
        if (count != 4) return false;
        until = untilRaw; key = new(shareId, (SpecialOrderVideoCooldownScope)scope, scopeId); return true;
    }

    private static bool TryInt(JsonElement e, out int v) { v = default; return e.ValueKind == JsonValueKind.Number && e.TryGetInt32(out v); }
}
