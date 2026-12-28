using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MyGardenWorld.Rules.MaterialShop;

/// <summary>Strict v1 JSON codec for the material-shop refresh attempt ledger: fixed field set, enum names, no duplicates.</summary>
public static class MaterialShopRefreshAttemptCodec
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = false };

    public static string Serialize(MaterialShopRefreshAttemptLedger ledger)
    {
        var entries = new JsonArray();
        foreach (var entry in ledger.Entries)
        {
            entries.Add(new JsonObject
            {
                ["dayKey"] = entry.DayKey,
                ["refreshNo"] = entry.RefreshNo,
                ["expectedCostYuanbao"] = entry.ExpectedCostYuanbao,
                ["expectedMrCountAfter"] = entry.ExpectedMrCountAfter,
                ["phase"] = entry.Phase.ToString(),
                ["rejection"] = entry.Rejection?.ToString(),
            });
        }
        return JsonSerializer.Serialize(new JsonObject { ["version"] = 1, ["entries"] = entries }, Options);
    }

    public static bool TryDeserialize(string? json, out MaterialShopRefreshAttemptLedger ledger)
    {
        ledger = MaterialShopRefreshAttemptLedger.Empty;
        if (string.IsNullOrWhiteSpace(json)) return false;
        JsonNode? root;
        try
        {
            root = JsonNode.Parse(json);
        }
        catch (JsonException)
        {
            return false;
        }
        if (root is not JsonObject rootObject || !TryExactKeys(rootObject, "version", "entries")) return false;
        if (rootObject["version"] is not JsonValue versionValue || !versionValue.TryGetValue<int>(out var version) || version != 1) return false;
        if (rootObject["entries"] is not JsonArray entriesNode) return false;
        var entries = ImmutableArray.CreateBuilder<MaterialShopRefreshAttemptEntry>();
        foreach (var node in entriesNode)
        {
            if (node is not JsonObject entryObject || !TryExactKeys(entryObject, "dayKey", "refreshNo", "expectedCostYuanbao", "expectedMrCountAfter", "phase", "rejection")) return false;
            if (entryObject["dayKey"] is not JsonValue dayValue || !dayValue.TryGetValue<string>(out var dayKey) || string.IsNullOrWhiteSpace(dayKey)) return false;
            if (entryObject["refreshNo"] is not JsonValue noValue || !noValue.TryGetValue<int>(out var refreshNo) || refreshNo < 1) return false;
            if (entryObject["expectedCostYuanbao"] is not JsonValue costValue || !costValue.TryGetValue<int>(out var cost) || cost < 0) return false;
            if (entryObject["expectedMrCountAfter"] is not JsonValue mrValue || !mrValue.TryGetValue<long>(out var mrCount) || mrCount < 0) return false;
            if (entryObject["phase"] is not JsonValue phaseValue || !phaseValue.TryGetValue<string>(out var phaseText) || !Enum.TryParse(phaseText, out MaterialShopRefreshAttemptPhase phase)) return false;
            MaterialShopRefreshRejection? rejection = null;
            if (entryObject["rejection"] is JsonValue rejectionValue)
            {
                if (!rejectionValue.TryGetValue<string>(out var rejectionText) || !Enum.TryParse(rejectionText, out MaterialShopRefreshRejection parsed)) return false;
                rejection = parsed;
            }
            else if (entryObject["rejection"] is not null)
            {
                return false;
            }
            entries.Add(new MaterialShopRefreshAttemptEntry(dayKey, refreshNo, cost, mrCount, phase, rejection));
        }
        ledger = new MaterialShopRefreshAttemptLedger(entries.ToImmutable());
        return true;
    }

    private static bool TryExactKeys(JsonObject obj, params string[] expected)
    {
        if (obj.Count != expected.Length) return false;
        foreach (var key in expected)
        {
            if (!obj.ContainsKey(key)) return false;
        }
        return true;
    }
}
