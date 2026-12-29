using System.Text.Json;
using System.Text.Json.Nodes;
using MyGardenWorld.Rules.PalaceOrders;

namespace MyGardenWorld.Game.PalaceOrders;

/// <summary>Strict version-1 canonical JSON codec for one palace order shortage record (or none).</summary>
public static class PalaceOrderShortageCodec
{
    public static string Serialize(PalaceOrderShortageRecord? record)
    {
        if (record is not null && !PalaceOrderShortageRecoveryRules.IsValid(record))
            throw new ArgumentException("Invalid palace order shortage record.", nameof(record));
        var obj = new JsonObject
        {
            ["version"] = 1L,
            ["record"] = record is null ? null : new JsonObject { ["orderId"] = record.OrderId, ["inventoryAtShortage"] = record.InventoryAtShortage },
        };
        return obj.ToJsonString();
    }

    public static bool TryDeserialize(string? json, out PalaceOrderShortageRecord? record, out string? error)
    {
        record = null; error = null;
        if (string.IsNullOrWhiteSpace(json)) { error = "palace-shortage-json-empty"; return false; }
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = false, CommentHandling = JsonCommentHandling.Disallow, MaxDepth = 8 }); var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) { error = "palace-shortage-schema-invalid"; return false; }
            var names = new HashSet<string>(StringComparer.Ordinal); int count = 0, version = 0; var seenRecord = false;
            foreach (var property in root.EnumerateObject())
            {
                count++;
                if (!names.Add(property.Name)) { error = "palace-shortage-schema-invalid"; return false; }
                if (property.Name == "version")
                {
                    if (property.Value.ValueKind != JsonValueKind.Number || !property.Value.TryGetInt32(out version))
                    { error = "palace-shortage-schema-invalid"; return false; }
                }
                else if (property.Name == "record")
                {
                    seenRecord = true;
                    if (property.Value.ValueKind == JsonValueKind.Null) { record = null; }
                    else if (property.Value.ValueKind != JsonValueKind.Object || !TryReadRecord(property.Value, out record, out error)) return false;
                }
                else { error = "palace-shortage-schema-invalid"; return false; }
            }
            if (count != 2 || version != 1 || !seenRecord) { error = "palace-shortage-schema-invalid"; return false; }
            if (record is not null && !PalaceOrderShortageRecoveryRules.IsValid(record)) { error = "palace-shortage-record-invalid"; return false; }
            return true;
        }
        catch (JsonException) { error = "palace-shortage-json-invalid"; return false; }
    }

    private static bool TryReadRecord(JsonElement element, out PalaceOrderShortageRecord? record, out string? error)
    {
        record = null; error = null;
        long orderId = 0, inventoryAtShortage = 0; var seen = new HashSet<string>(StringComparer.Ordinal); int count = 0;
        foreach (var property in element.EnumerateObject())
        {
            count++;
            if (!seen.Add(property.Name)) { error = "palace-shortage-schema-invalid"; return false; }
            switch (property.Name)
            {
                case "orderId":
                    if (property.Value.ValueKind != JsonValueKind.Number || !property.Value.TryGetInt64(out orderId)) { error = "palace-shortage-schema-invalid"; return false; }
                    break;
                case "inventoryAtShortage":
                    if (property.Value.ValueKind != JsonValueKind.Number || !property.Value.TryGetInt64(out inventoryAtShortage)) { error = "palace-shortage-schema-invalid"; return false; }
                    break;
                default: error = "palace-shortage-schema-invalid"; return false;
            }
        }
        if (count != 2) { error = "palace-shortage-schema-invalid"; return false; }
        record = PalaceOrderShortageRecoveryRules.TryRecordShortage(orderId, inventoryAtShortage);
        if (record is null) { error = "palace-shortage-record-invalid"; return false; }
        return true;
    }
}