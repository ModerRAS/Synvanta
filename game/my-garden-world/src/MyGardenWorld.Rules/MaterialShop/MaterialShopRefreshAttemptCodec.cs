using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace MyGardenWorld.Rules.MaterialShop;

/// <summary>Strict v1 canonical JSON for the material-shop refresh attempt ledger: fixed field set, enum names only, no duplicate keys.</summary>
public static class MaterialShopRefreshAttemptCodec
{
    public static string Serialize(MaterialShopRefreshAttemptLedger? ledger)
    {
        if (!MaterialShopRefreshAttemptRules.IsValid(ledger)) throw new ArgumentException("Invalid material-shop refresh attempt ledger.", nameof(ledger));
        var sb = new StringBuilder("{\"version\":1,\"entries\":[");
        var first = true;
        foreach (var entry in ledger!.Entries)
        {
            if (!first) sb.Append(',');
            first = false;
            sb.Append("{\"dayKey\":").Append(JsonSerializer.Serialize(entry.DayKey))
              .Append(",\"refreshNo\":").Append(entry.RefreshNo.ToString(CultureInfo.InvariantCulture))
              .Append(",\"expectedCostYuanbao\":").Append(entry.ExpectedCostYuanbao.ToString(CultureInfo.InvariantCulture))
              .Append(",\"expectedMrCountAfter\":").Append(entry.ExpectedMrCountAfter.ToString(CultureInfo.InvariantCulture))
              .Append(",\"phase\":").Append(JsonSerializer.Serialize(entry.Phase.ToString()))
              .Append(",\"rejection\":").Append(entry.Rejection is null ? "null" : JsonSerializer.Serialize(entry.Rejection.ToString())).Append('}');
        }
        return sb.Append("]}").ToString();
    }

    public static bool TryDeserialize(string? json, out MaterialShopRefreshAttemptLedger ledger)
    {
        ledger = MaterialShopRefreshAttemptLedger.Empty;
        if (string.IsNullOrWhiteSpace(json)) return false;
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = false, CommentHandling = JsonCommentHandling.Disallow, MaxDepth = 8 });
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return false;
            var names = new HashSet<string>(StringComparer.Ordinal);
            int count = 0, version = 0;
            var items = new List<JsonElement>();
            foreach (var p in root.EnumerateObject())
            {
                count++;
                if (!names.Add(p.Name)) return false;
                switch (p.Name)
                {
                    case "version": if (!TryInt(p.Value, out version)) return false; break;
                    case "entries":
                        if (p.Value.ValueKind != JsonValueKind.Array) return false;
                        foreach (var item in p.Value.EnumerateArray())
                        {
                            if (items.Count >= MaterialShopRefreshAttemptRules.MaxKeptAttempts) return false;
                            items.Add(item);
                        }
                        break;
                    default: return false;
                }
            }
            if (count != 2 || version != 1) return false;
            var builder = ImmutableArray.CreateBuilder<MaterialShopRefreshAttemptEntry>();
            foreach (var item in items)
            {
                if (!TryEntry(item, out var entry)) return false;
                builder.Add(entry!);
            }
            var candidate = new MaterialShopRefreshAttemptLedger(builder.ToImmutable());
            if (!MaterialShopRefreshAttemptRules.IsValid(candidate)) return false;
            ledger = candidate;
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool TryEntry(JsonElement item, out MaterialShopRefreshAttemptEntry? entry)
    {
        entry = null;
        if (item.ValueKind != JsonValueKind.Object) return false;
        var names = new HashSet<string>(StringComparer.Ordinal);
        int count = 0, refreshNo = 0, cost = 0;
        long mrCount = 0;
        string? dayKey = null, phaseText = null, rejectionText = null;
        var hasRejection = false;
        foreach (var p in item.EnumerateObject())
        {
            count++;
            if (!names.Add(p.Name)) return false;
            switch (p.Name)
            {
                case "dayKey": if (p.Value.ValueKind != JsonValueKind.String) return false; dayKey = p.Value.GetString(); break;
                case "refreshNo": if (!TryInt(p.Value, out refreshNo)) return false; break;
                case "expectedCostYuanbao": if (!TryInt(p.Value, out cost)) return false; break;
                case "expectedMrCountAfter": if (!TryLong(p.Value, out mrCount)) return false; break;
                case "phase": if (p.Value.ValueKind != JsonValueKind.String) return false; phaseText = p.Value.GetString(); break;
                case "rejection":
                    hasRejection = true;
                    if (p.Value.ValueKind == JsonValueKind.Null) rejectionText = null;
                    else if (p.Value.ValueKind == JsonValueKind.String) rejectionText = p.Value.GetString();
                    else return false;
                    break;
                default: return false;
            }
        }
        if (count != 6 || dayKey is null || phaseText is null || !hasRejection) return false;
        if (!TryParseEnumName(phaseText, out MaterialShopRefreshAttemptPhase phase)) return false;
        MaterialShopRefreshRejection? rejection = null;
        if (rejectionText is not null)
        {
            if (!TryParseEnumName(rejectionText, out MaterialShopRefreshRejection parsed)) return false;
            rejection = parsed;
        }
        entry = new(dayKey, refreshNo, cost, mrCount, phase, rejection);
        return true;
    }

    private static bool TryParseEnumName<T>(string text, out T value) where T : struct, System.Enum
    {
        value = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        if (long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out _)) return false;
        if (!Enum.TryParse(text, ignoreCase: false, out T parsed) || !Enum.IsDefined(parsed)) return false;
        value = parsed;
        return true;
    }

    private static bool TryInt(JsonElement e, out int value) { value = default; return e.ValueKind == JsonValueKind.Number && e.TryGetInt32(out value); }
    private static bool TryLong(JsonElement e, out long value) { value = default; return e.ValueKind == JsonValueKind.Number && e.TryGetInt64(out value); }
}
