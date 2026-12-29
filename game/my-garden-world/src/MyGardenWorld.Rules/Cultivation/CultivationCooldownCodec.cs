using System.Globalization;
using System.Text.Json;

namespace MyGardenWorld.Rules.Cultivation;

public sealed record CultivationCooldownLedger(CultivationFailureCooldown Start, CultivationFailureCooldown Recv);

/// <summary>
/// Strict version-1 JSON shape for independent Start and Recv cooldown values. This proves neither authentic
/// rejection nor successful recovery and performs no clock access, persistence or dispatch.
/// </summary>
public static class CultivationCooldownCodec
{
    public static bool IsValid(CultivationCooldownLedger? ledger) =>
        ledger is not null && CultivationFailureCooldownRules.IsValid(ledger.Start) && CultivationFailureCooldownRules.IsValid(ledger.Recv);

    public static string Serialize(CultivationCooldownLedger? ledger)
    {
        if (!IsValid(ledger)) throw new ArgumentException("Invalid cultivation cooldown ledger.", nameof(ledger));
        var l = ledger!;
        return FormattableString.Invariant(
            $"{{\"version\":1,\"startBlockedUntilUnixMs\":{Until(l.Start)},\"recvBlockedUntilUnixMs\":{Until(l.Recv)}}}");
    }

    public static bool TryDeserialize(string? json, out CultivationCooldownLedger? ledger, out string? error)
    {
        ledger = null; error = null;
        if (string.IsNullOrWhiteSpace(json)) { error = "cultivation-cooldown-json-empty"; return false; }
        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = false, CommentHandling = JsonCommentHandling.Disallow, MaxDepth = 8 });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) { error = "cultivation-cooldown-schema-invalid"; return false; }
            var names = new HashSet<string>(StringComparer.Ordinal); int count = 0; int? version = null;
            JsonElement start = default, recv = default;
            foreach (var property in root.EnumerateObject())
            {
                count++;
                if (!names.Add(property.Name)) { error = "cultivation-cooldown-schema-invalid"; return false; }
                switch (property.Name)
                {
                    case "version":
                        if (property.Value.ValueKind != JsonValueKind.Number || !property.Value.TryGetInt32(out var parsedVersion)) { error = "cultivation-cooldown-schema-invalid"; return false; }
                        version = parsedVersion; break;
                    case "startBlockedUntilUnixMs": start = property.Value; break;
                    case "recvBlockedUntilUnixMs": recv = property.Value; break;
                    default: error = "cultivation-cooldown-schema-invalid"; return false;
                }
            }
            if (count != 3 || version is null) { error = "cultivation-cooldown-schema-invalid"; return false; }
            if (version != 1) { error = "cultivation-cooldown-version-unsupported"; return false; }
            if (!TryTarget(start, out var startUntil) || !TryTarget(recv, out var recvUntil)) { error = "cultivation-cooldown-schema-invalid"; return false; }
            var candidate = new CultivationCooldownLedger(new(startUntil), new(recvUntil));
            if (!IsValid(candidate)) { error = "cultivation-cooldown-state-invalid"; return false; }
            ledger = candidate; return true;
        }
        catch (JsonException) { error = "cultivation-cooldown-json-invalid"; return false; }
    }

    private static string Until(CultivationFailureCooldown cooldown) => cooldown.BlockedUntilUnixMs is { } value ? value.ToString(CultureInfo.InvariantCulture) : "null";

    private static bool TryTarget(JsonElement element, out long? value)
    {
        value = null;
        if (element.ValueKind == JsonValueKind.Null) return true;
        if (element.ValueKind == JsonValueKind.Number && element.TryGetInt64(out var parsed)) { value = parsed; return true; }
        return false;
    }
}
