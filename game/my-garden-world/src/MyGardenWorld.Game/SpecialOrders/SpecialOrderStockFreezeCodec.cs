using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Nodes;
using MyGardenWorld.Rules.SpecialOrders;

namespace MyGardenWorld.Game.SpecialOrders;

/// <summary>Strict version-1 canonical JSON codec for a single special-order stock freeze (or none).</summary>
public static class SpecialOrderStockFreezeCodec
{
    public static string Serialize(SpecialOrderStockFreeze? freeze)
    {
        if (freeze is not null && !SpecialOrderStockFreezeRules.IsValid(freeze))
            throw new ArgumentException("Invalid special-order stock freeze.", nameof(freeze));
        var obj = new JsonObject { ["version"] = 1L, ["freeze"] = freeze is null ? null : SerializeFreeze(freeze) };
        return obj.ToJsonString();
    }

    private static JsonObject SerializeFreeze(SpecialOrderStockFreeze freeze)
    {
        var fingerprint = freeze.Fingerprint;
        var ids = new JsonArray();
        foreach (var id in fingerprint.RequiredFlowerIds) ids.Add(id);
        return new JsonObject
        {
            ["npcId"] = fingerprint.NpcId,
            ["dialogId"] = fingerprint.DialogId,
            ["finishCount"] = fingerprint.FinishCount,
            ["cTimeUtcMs"] = fingerprint.CTimeUtcMs,
            ["requiredFlowerIds"] = ids,
            ["missingFlowerId"] = freeze.MissingFlowerId,
            ["observedInventoryAtError"] = freeze.ObservedInventoryAtError,
        };
    }

    public static bool TryDeserialize(string? json, out SpecialOrderStockFreeze? freeze, out string? error)
    {
        freeze = null; error = null;
        if (string.IsNullOrWhiteSpace(json)) { error = "special-stock-freeze-json-empty"; return false; }
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = false, CommentHandling = JsonCommentHandling.Disallow, MaxDepth = 8 }); var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) { error = "special-stock-freeze-schema-invalid"; return false; }
            var names = new HashSet<string>(StringComparer.Ordinal); int count = 0, version = 0; var seenFreeze = false;
            foreach (var property in root.EnumerateObject())
            {
                count++;
                if (!names.Add(property.Name)) { error = "special-stock-freeze-schema-invalid"; return false; }
                if (property.Name == "version")
                {
                    if (property.Value.ValueKind != JsonValueKind.Number || !property.Value.TryGetInt32(out version))
                    { error = "special-stock-freeze-schema-invalid"; return false; }
                }
                else if (property.Name == "freeze")
                {
                    seenFreeze = true;
                    if (property.Value.ValueKind == JsonValueKind.Null) { freeze = null; }
                    else if (property.Value.ValueKind != JsonValueKind.Object || !TryReadFreeze(property.Value, out freeze, out error)) return false;
                }
                else { error = "special-stock-freeze-schema-invalid"; return false; }
            }
            if (count != 2 || version != 1 || !seenFreeze) { error = "special-stock-freeze-schema-invalid"; return false; }
            if (freeze is not null && !SpecialOrderStockFreezeRules.IsValid(freeze)) { error = "special-stock-freeze-invalid"; return false; }
            return true;
        }
        catch (JsonException) { error = "special-stock-freeze-json-invalid"; return false; }
    }

    private static bool TryReadFreeze(JsonElement element, out SpecialOrderStockFreeze? freeze, out string? error)
    {
        freeze = null; error = null;
        long npcId = 0, dialogId = 0, finishCount = 0, cTimeUtcMs = 0, missingFlowerId = 0, observedInventoryAtError = 0;
        var ids = new List<long>(); var seen = new HashSet<string>(StringComparer.Ordinal); int count = 0;
        foreach (var property in element.EnumerateObject())
        {
            count++;
            if (!seen.Add(property.Name)) { error = "special-stock-freeze-schema-invalid"; return false; }
            switch (property.Name)
            {
                case "npcId":
                    if (property.Value.ValueKind != JsonValueKind.Number || !property.Value.TryGetInt64(out npcId)) { error = "special-stock-freeze-schema-invalid"; return false; }
                    break;
                case "dialogId":
                    if (property.Value.ValueKind != JsonValueKind.Number || !property.Value.TryGetInt64(out dialogId)) { error = "special-stock-freeze-schema-invalid"; return false; }
                    break;
                case "finishCount":
                    if (property.Value.ValueKind != JsonValueKind.Number || !property.Value.TryGetInt64(out finishCount)) { error = "special-stock-freeze-schema-invalid"; return false; }
                    break;
                case "cTimeUtcMs":
                    if (property.Value.ValueKind != JsonValueKind.Number || !property.Value.TryGetInt64(out cTimeUtcMs)) { error = "special-stock-freeze-schema-invalid"; return false; }
                    break;
                case "requiredFlowerIds":
                    if (property.Value.ValueKind != JsonValueKind.Array) { error = "special-stock-freeze-schema-invalid"; return false; }
                    foreach (var item in property.Value.EnumerateArray())
                    {
                        if (item.ValueKind != JsonValueKind.Number || !item.TryGetInt64(out var id)) { error = "special-stock-freeze-schema-invalid"; return false; }
                        ids.Add(id);
                    }
                    break;
                case "missingFlowerId":
                    if (property.Value.ValueKind != JsonValueKind.Number || !property.Value.TryGetInt64(out missingFlowerId)) { error = "special-stock-freeze-schema-invalid"; return false; }
                    break;
                case "observedInventoryAtError":
                    if (property.Value.ValueKind != JsonValueKind.Number || !property.Value.TryGetInt64(out observedInventoryAtError)) { error = "special-stock-freeze-schema-invalid"; return false; }
                    break;
                default: error = "special-stock-freeze-schema-invalid"; return false;
            }
        }
        if (count != 7 || ids.Count == 0) { error = "special-stock-freeze-schema-invalid"; return false; }
        var fingerprint = SpecialOrderStockFreezeRules.TryCreateFingerprint(npcId, dialogId, finishCount, cTimeUtcMs, ids);
        if (fingerprint is null) { error = "special-stock-freeze-fingerprint-invalid"; return false; }
        freeze = SpecialOrderStockFreezeRules.TryRecordShortage(fingerprint, missingFlowerId, observedInventoryAtError);
        if (freeze is null) { error = "special-stock-freeze-invalid"; return false; }
        return true;
    }
}