using System.Globalization;
using System.Text;
using System.Text.Json;

namespace MyGardenWorld.Rules.CustomerOrders;

/// <summary>
/// Strict v1 canonical JSON for a customer-order auto-reject failure cooldown snapshot.
/// Output is sorted by NpcId. It proves structure only, not that any rejection failed or was dispatched.
/// </summary>
public static class CustomerOrderRejectCooldownCodec
{
    public static string Serialize(CustomerOrderRejectCooldownSnapshot? snapshot)
    {
        if (!CustomerOrderRejectCooldownRules.IsValid(snapshot)) throw new ArgumentException("Invalid customer-order reject cooldown snapshot.", nameof(snapshot));
        var sb = new StringBuilder("{\"version\":1,\"entries\":[");
        var first = true;
        foreach (var entry in snapshot!.Entries.OrderBy(e => e.NpcId))
        {
            if (!first) sb.Append(',');
            first = false;
            sb.Append("{\"npcId\":").Append(entry.NpcId.ToString(CultureInfo.InvariantCulture))
              .Append(",\"blockedUntilUnixMs\":").Append(entry.BlockedUntilUnixMs.ToString(CultureInfo.InvariantCulture)).Append('}');
        }
        return sb.Append("]}").ToString();
    }

    public static bool TryDeserialize(string? json, out CustomerOrderRejectCooldownSnapshot? snapshot, out string? error)
    {
        snapshot = null; error = null;
        if (string.IsNullOrWhiteSpace(json)) { error = "customer-order-cooldown-json-empty"; return false; }
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = false, CommentHandling = JsonCommentHandling.Disallow, MaxDepth = 8 }); var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) { error = "customer-order-cooldown-schema-invalid"; return false; }
            var names = new HashSet<string>(StringComparer.Ordinal); int count = 0, version = 0; var items = new List<JsonElement>();
            foreach (var p in root.EnumerateObject())
            {
                count++; if (!names.Add(p.Name)) { error = "customer-order-cooldown-schema-invalid"; return false; }
                switch (p.Name)
                {
                    case "version": if (!TryInt(p.Value, out version)) { error = "customer-order-cooldown-schema-invalid"; return false; } break;
                    case "entries": if (p.Value.ValueKind != JsonValueKind.Array) { error = "customer-order-cooldown-schema-invalid"; return false; } foreach (var item in p.Value.EnumerateArray()) items.Add(item); break;
                    default: error = "customer-order-cooldown-schema-invalid"; return false;
                }
            }
            if (count != 2) { error = "customer-order-cooldown-schema-invalid"; return false; }
            if (version != 1) { error = "customer-order-cooldown-version-unsupported"; return false; }
            var entries = new List<CustomerOrderRejectCooldownEntry>();
            foreach (var item in items)
            {
                if (!TryEntry(item, out var entry)) { error = "customer-order-cooldown-schema-invalid"; return false; }
                entries.Add(entry!);
            }
            var candidate = new CustomerOrderRejectCooldownSnapshot(entries.OrderBy(e => e.NpcId).ToArray());
            if (!CustomerOrderRejectCooldownRules.IsValid(candidate)) { error = "customer-order-cooldown-state-invalid"; return false; }
            snapshot = candidate; return true;
        }
        catch (JsonException) { error = "customer-order-cooldown-json-invalid"; return false; }
    }

    private static bool TryEntry(JsonElement item, out CustomerOrderRejectCooldownEntry? entry)
    {
        entry = null;
        if (item.ValueKind != JsonValueKind.Object) return false;
        var names = new HashSet<string>(StringComparer.Ordinal); int count = 0; long npcId = 0, until = 0;
        foreach (var p in item.EnumerateObject())
        {
            count++; if (!names.Add(p.Name)) return false;
            switch (p.Name)
            {
                case "npcId": if (!TryLong(p.Value, out npcId)) return false; break;
                case "blockedUntilUnixMs": if (!TryLong(p.Value, out until)) return false; break;
                default: return false;
            }
        }
        if (count != 2) return false;
        entry = new CustomerOrderRejectCooldownEntry(npcId, until); return true;
    }

    private static bool TryInt(JsonElement e, out int value) { value = default; return e.ValueKind == JsonValueKind.Number && e.TryGetInt32(out value); }
    private static bool TryLong(JsonElement e, out long value) { value = default; return e.ValueKind == JsonValueKind.Number && e.TryGetInt64(out value); }
}
