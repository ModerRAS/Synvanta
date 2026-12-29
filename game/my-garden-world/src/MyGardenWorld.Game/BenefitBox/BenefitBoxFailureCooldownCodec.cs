using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using MyGardenWorld.Rules.BenefitBox;

namespace MyGardenWorld.Game.BenefitBox;

/// <summary>Strict version-1 canonical JSON codec for the immutable benefit-box failure cooldown value.</summary>
public static class BenefitBoxFailureCooldownCodec
{
    public static string Serialize(BenefitBoxFailureCooldown cooldown)
    {
        ArgumentNullException.ThrowIfNull(cooldown);
        if (cooldown.BlockedUntilUnixMs is < 0)
            throw new ArgumentException("Cooldown deadline must not be negative.", nameof(cooldown));
        var obj = new JsonObject
        {
            ["version"] = 1L,
            ["blockedUntilUnixMs"] = cooldown.BlockedUntilUnixMs is { } until ? JsonValue.Create(until) : null,
        };
        return obj.ToJsonString();
    }

    public static bool TryDeserialize(string? json, out BenefitBoxFailureCooldown? cooldown, out string? error)
    {
        cooldown = null; error = null;
        if (string.IsNullOrWhiteSpace(json)) { error = "benefit-box-cooldown-json-empty"; return false; }
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = false, CommentHandling = JsonCommentHandling.Disallow, MaxDepth = 8 }); var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) { error = "benefit-box-cooldown-schema-invalid"; return false; }
            var names = new HashSet<string>(StringComparer.Ordinal); int count = 0, version = 0; long? blockedUntil = null;
            foreach (var property in root.EnumerateObject())
            {
                count++;
                if (!names.Add(property.Name)) { error = "benefit-box-cooldown-schema-invalid"; return false; }
                switch (property.Name)
                {
                    case "version":
                        if (property.Value.ValueKind != JsonValueKind.Number || !property.Value.TryGetInt32(out version))
                        { error = "benefit-box-cooldown-schema-invalid"; return false; }
                        break;
                    case "blockedUntilUnixMs":
                        if (property.Value.ValueKind == JsonValueKind.Null) { blockedUntil = null; }
                        else if (property.Value.ValueKind == JsonValueKind.Number && property.Value.TryGetInt64(out var until) && until >= 0)
                        { blockedUntil = until; }
                        else { error = "benefit-box-cooldown-schema-invalid"; return false; }
                        break;
                    default: error = "benefit-box-cooldown-schema-invalid"; return false;
                }
            }
            if (count != 2) { error = "benefit-box-cooldown-schema-invalid"; return false; }
            if (version != 1) { error = "benefit-box-cooldown-version-unsupported"; return false; }
            cooldown = new BenefitBoxFailureCooldown(blockedUntil);
            return true;
        }
        catch (JsonException) { error = "benefit-box-cooldown-json-invalid"; return false; }
    }
}