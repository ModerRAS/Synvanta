using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using MyGardenWorld.Rules.Protocol;

namespace MyGardenWorld.Rules.Configuration;

/// <summary>A decoded static game-data table: its decrypted name and normalized rows.</summary>
public sealed record DecodedGameDataTable(string Name, JsonObject RawTable, IReadOnlyList<JsonObject> Rows);

/// <summary>
/// Pure C# port of the old game-data static configuration decoder. Table names, column maps and
/// default blocks may be XOR-obfuscated char-code arrays; numeric row cells are reverse-delta encoded.
/// It only reads JSON data and never executes scripts or calls the old project.
/// </summary>
public static class GameDataTableDecoder
{
    public const string DefaultKey = GameTextCodec.DefaultKey;

    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    public static string DecryptCharCodes(string? value, string key = DefaultKey)
    {
        var raw = (value ?? string.Empty).Trim();
        if (raw.Length == 0)
        {
            return string.Empty;
        }

        var arrayText = raw.StartsWith('[') ? raw : "[" + raw + "]";
        var scrambled = new StringBuilder();
        try
        {
            using var document = JsonDocument.Parse(arrayText);
            if (document.RootElement.ValueKind != JsonValueKind.Array)
            {
                throw new FormatException("Encoded char codes must be a JSON array.");
            }

            foreach (var item in document.RootElement.EnumerateArray())
            {
                var number = item.ValueKind switch
                {
                    JsonValueKind.Number when item.TryGetDouble(out var numeric) => numeric,
                    JsonValueKind.String when double.TryParse(item.GetString()?.Trim(), NumberStyles.Float, Invariant, out var parsed) => parsed,
                    JsonValueKind.True => 1,
                    JsonValueKind.False or JsonValueKind.Null => 0,
                    _ => double.NaN,
                };
                var unit = (int)Math.Truncate(number) % 65536;
                if (unit < 0)
                {
                    unit += 65536;
                }

                scrambled.Append((char)unit);
            }
        }
        catch (JsonException exception)
        {
            throw new FormatException("Encoded char codes are not valid JSON.", exception);
        }

        var result = new StringBuilder(scrambled.Length);
        // JavaScript's for...of walks code points and the caller reads charCodeAt(0). For all BMP
        // characters this is each char; for a surrogate pair the legacy decoder only uses its lead.
        for (var index = 0; index < scrambled.Length; index++)
        {
            var code = scrambled[index];
            if (char.IsHighSurrogate(code) && index + 1 < scrambled.Length && char.IsLowSurrogate(scrambled[index + 1]))
            {
                index++;
            }

            var decoded = (int)code;
            for (var keyIndex = key.Length - 1; keyIndex >= 0; keyIndex--)
            {
                decoded ^= key[keyIndex];
            }

            result.Append((char)decoded);
        }

        return result.ToString();
    }

    public static JsonNode? MaybeDecodeJson(JsonNode? value, string? key)
    {
        if (value is null || string.IsNullOrEmpty(key) || TryReadString(value) is not { } encrypted)
        {
            return value?.DeepClone();
        }

        try
        {
            var plaintext = DecryptCharCodes(encrypted, key);
            return JsonNode.Parse(plaintext);
        }
        catch (Exception exception) when (exception is JsonException or FormatException)
        {
            return value.DeepClone();
        }
    }

    public static JsonObject? FindTable(JsonNode? config, string targetName)
    {
        if (config is not JsonObject root)
        {
            return null;
        }

        foreach (var entry in root)
        {
            if (entry.Value is not JsonObject table)
            {
                continue;
            }

            var a = GetProperty(table, "a");
            var name = IsTruthy(a) ? DecryptCharCodes(entry.Key, JsString(a)) : entry.Key;
            if (string.Equals(name, targetName, StringComparison.Ordinal))
            {
                return (JsonObject)table.DeepClone();
            }
        }

        return null;
    }

    public static IReadOnlyList<DecodedGameDataTable> DecodeAll(JsonNode? config)
    {
        var tables = new List<DecodedGameDataTable>();
        if (config is not JsonObject root)
        {
            return tables;
        }

        foreach (var entry in root)
        {
            if (entry.Value is not JsonObject table)
            {
                continue;
            }

            var a = GetProperty(table, "a");
            var name = IsTruthy(a) ? DecryptCharCodes(entry.Key, JsString(a)) : entry.Key;
            var clone = (JsonObject)table.DeepClone();
            tables.Add(new DecodedGameDataTable(name, clone, DecodeRows(clone, name)));
        }

        return tables;
    }

    public static IReadOnlyList<JsonObject> DecodeRows(JsonObject? table, string tableName)
    {
        if (table is null)
        {
            return Array.Empty<JsonObject>();
        }

        var aNode = GetProperty(table, "a");
        var hasA = IsTruthy(aNode);
        var key = hasA ? JsString(aNode) : string.Empty;
        var hasFormulaFlag = IsTruthy(GetProperty(table, "f"));
        var fieldMap = DecodeFieldMap(table);
        var rawA = GetProperty(table, "a");
        var aForString = rawA is null && !table.ContainsKey("a") ? "undefined" : JsString(rawA);

        var columnHashByEncodedName = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var pair in fieldMap)
        {
            if (pair.Key == "$")
            {
                continue;
            }

            var encodedName = JsString(pair.Value);
            columnHashByEncodedName[encodedName] = HashText(tableName + "#" + encodedName, 2);
        }

        var cNode = MaybeDecodeJson(GetProperty(table, "c"), key);
        var dNode = MaybeDecodeJson(GetProperty(table, "d"), key);
        var listNode = GetProperty(table, "list");
        if (!IsTruthy(listNode))
        {
            return Array.Empty<JsonObject>();
        }

        if (listNode is not JsonArray blocks)
        {
            throw new FormatException("Static config table list must be an array.");
        }

        var rows = new List<JsonObject>();
        foreach (var blockNode in blocks)
        {
            if (blockNode is not JsonObject block)
            {
                continue;
            }

            var blockDefaults = MaybeDecodeJson(GetProperty(block, "d"), key);
            var values = GetProperty(block, "v");
            foreach (var rowEntry in EnumerateEntries(values))
            {
                var id = rowEntry.Key;
                var rowObject = rowEntry.Value as JsonObject;
                var idNumber = ToNumber(id);
                var rowDelta = idNumber is null ? 0 : ParseIntPrefix(id) % 100;
                var decoded = new JsonObject();

                foreach (var field in fieldMap)
                {
                    if (field.Key == "$")
                    {
                        continue;
                    }

                    var encodedName = JsString(field.Value);
                    JsonNode? value = null;
                    if (rowObject is not null && rowObject.TryGetPropertyValue(encodedName, out var cell))
                    {
                        value = cell?.DeepClone();
                    }

                    var columnHash = columnHashByEncodedName.GetValueOrDefault(encodedName, 0L);
                    if (hasA)
                    {
                        value = DecodeDataValue(value, (rowDelta + columnHash) % 100, idNumber, hasFormulaFlag);
                    }

                    var columnType = TryGetProperty(cNode, encodedName, out var typeNode) ? TryReadNumber(typeNode) : null;
                    if (value is null)
                    {
                        value = ReadPropertyClone(blockDefaults, encodedName);
                    }
                    else if (columnType == 1 && TryReadNumber(value) is not null)
                    {
                        // The legacy code subtracts hashText(colHash, 2) from a numeric colHash.
                        // hashText on a JS number has length 0, so that expression evaluates to 0.
                    }
                    else if (columnType == 3 && hasA && TryReadString(value) is { } encryptedValue)
                    {
                        value = JsonValue.Create(DecryptCharCodes(encryptedValue, aForString));
                    }
                    else if (columnType == 4 && hasA && TryReadString(value) is { } encryptedJson)
                    {
                        value = MaybeDecodeJson(JsonValue.Create(encryptedJson), aForString);
                    }

                    if (value is not null)
                    {
                        decoded[field.Key] = value;
                    }
                }

                string? idField = fieldMap.TryGetPropertyValue("$", out var idFieldNode) ? JsString(idFieldNode) : null;
                if (!string.IsNullOrEmpty(idField) && !decoded.ContainsKey(idField))
                {
                    decoded[idField] = CreateRowKey(id);
                }
                else if (!decoded.ContainsKey("id"))
                {
                    decoded["id"] = CreateRowKey(id);
                }

                rows.Add(decoded);
            }
        }

        return rows;
    }

    private static JsonObject DecodeFieldMap(JsonObject table)
    {
        var encodedMap = GetProperty(table, "m");
        if (!IsTruthy(encodedMap))
        {
            return GetProperty(table, "colMap") is JsonObject colMap ? (JsonObject)colMap.DeepClone() : new JsonObject();
        }

        var key = ReadJsStringProperty(table, "a", "undefined");
        return MaybeDecodeJson(encodedMap, key) is JsonObject decoded ? decoded : new JsonObject();
    }

    private static JsonNode? DecodeDataValue(JsonNode? value, long delta, double? rowKey, bool hasFormulaFlag)
    {
        var normalizedDelta = delta;
        if (rowKey < 0 && hasFormulaFlag && normalizedDelta != 0 && normalizedDelta < 0)
        {
            normalizedDelta = -normalizedDelta;
        }

        if (normalizedDelta == 0 || value is null)
        {
            return value?.DeepClone();
        }

        if (value is JsonArray array)
        {
            var decoded = new JsonArray();
            foreach (var item in array)
            {
                decoded.Add(DecodeDataValue(item, normalizedDelta, rowKey, hasFormulaFlag));
            }

            return decoded;
        }

        if (value is JsonObject obj)
        {
            var decoded = new JsonObject();
            foreach (var pair in obj)
            {
                decoded[pair.Key] = DecodeDataValue(pair.Value, normalizedDelta, rowKey, hasFormulaFlag);
            }

            return decoded;
        }

        if (TryReadNumber(value) is { } number && number >= 10)
        {
            var result = number - normalizedDelta;
            if (result < 1e8 && result % 1 != 0)
            {
                result = Math.Floor(1e4 * result + 0.5) / 1e4;
            }

            return JsonValue.Create(result);
        }

        return value.DeepClone();
    }

    private static JsonValue CreateRowKey(string id)
    {
        if (IsNumericString(id) && double.TryParse(id, NumberStyles.Float, Invariant, out var number) && double.IsFinite(number))
        {
            return JsonValue.Create(number);
        }

        return JsonValue.Create(id)!;
    }

    private static bool IsNumericString(string text)
    {
        var index = 0;
        if (index < text.Length && text[index] == '-')
        {
            index++;
        }

        var digits = 0;
        while (index < text.Length && char.IsAsciiDigit(text[index]))
        {
            index++;
            digits++;
        }

        if (digits == 0)
        {
            return false;
        }

        if (index == text.Length)
        {
            return true;
        }

        if (text[index] != '.')
        {
            return false;
        }

        index++;
        var fractionDigits = 0;
        while (index < text.Length && char.IsAsciiDigit(text[index]))
        {
            index++;
            fractionDigits++;
        }

        return fractionDigits > 0 && index == text.Length;
    }

    private static long ParseIntPrefix(string text)
    {
        var index = 0;
        while (index < text.Length && char.IsWhiteSpace(text[index]))
        {
            index++;
        }

        var sign = 1L;
        if (index < text.Length && (text[index] == '+' || text[index] == '-'))
        {
            sign = text[index] == '-' ? -1L : 1L;
            index++;
        }

        var start = index;
        long result = 0;
        while (index < text.Length && char.IsAsciiDigit(text[index]))
        {
            if (result < (long.MaxValue - 9) / 10)
            {
                result = result * 10 + (text[index] - '0');
            }

            index++;
        }

        return index == start ? 0 : sign * result;
    }

    private static double? ToNumber(string nodeText)
    {
        if (string.IsNullOrEmpty(nodeText))
        {
            return 0;
        }

        return double.TryParse(nodeText.Trim(), NumberStyles.Float, Invariant, out var number) && double.IsFinite(number)
            ? number
            : null;
    }

    private static long HashText(string value, int modDigits = 2)
    {
        long sum = 0;
        foreach (var character in value)
        {
            sum += character;
        }

        var modulus = 1L;
        for (var index = 0; index < Math.Min(modDigits, 5); index++)
        {
            modulus *= 10;
        }

        return modDigits > 0 ? sum % modulus : sum;
    }

    private static IEnumerable<KeyValuePair<string, JsonNode?>> EnumerateEntries(JsonNode? node)
    {
        if (node is JsonObject obj)
        {
            foreach (var pair in obj)
            {
                yield return pair;
            }
        }
        else if (node is JsonArray array)
        {
            for (var index = 0; index < array.Count; index++)
            {
                yield return new KeyValuePair<string, JsonNode?>(index.ToString(Invariant), array[index]);
            }
        }
    }

    private static bool IsTruthy(JsonNode? node)
    {
        if (node is null)
        {
            return false;
        }

        if (node is JsonArray or JsonObject)
        {
            return true;
        }

        return node.GetValueKind() switch
        {
            JsonValueKind.Null or JsonValueKind.False => false,
            JsonValueKind.True => true,
            JsonValueKind.String => TryReadString(node) is { Length: > 0 },
            JsonValueKind.Number => TryReadNumber(node) is { } number && number != 0,
            _ => false,
        };
    }

    private static string JsString(JsonNode? node)
    {
        if (node is null)
        {
            return "null";
        }

        return node.GetValueKind() switch
        {
            JsonValueKind.String => TryReadString(node) ?? string.Empty,
            JsonValueKind.Number when TryReadNumber(node) is { } number => JsNumberString(number),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            JsonValueKind.Null => "null",
            JsonValueKind.Array => string.Join(",", node.AsArray().Select(item => item is null ? string.Empty : JsString(item))),
            _ => "[object Object]",
        };
    }

    private static string JsNumberString(double number)
    {
        if (number == Math.Truncate(number) && Math.Abs(number) < 1e15)
        {
            return ((long)number).ToString(Invariant);
        }

        return number.ToString("R", Invariant);
    }

    private static string ReadJsStringProperty(JsonObject obj, string name, string missingText)
    {
        return obj.TryGetPropertyValue(name, out var node) ? JsString(node) : missingText;
    }

    private static string? TryReadString(JsonNode? node)
    {
        return node is JsonValue value && value.GetValueKind() == JsonValueKind.String
            ? value.GetValue<string>()
            : null;
    }

    private static double? TryReadNumber(JsonNode? node)
    {
        if (node is null || node.GetValueKind() != JsonValueKind.Number)
        {
            return null;
        }

        return double.TryParse(node.ToJsonString(), NumberStyles.Float, Invariant, out var number) && double.IsFinite(number)
            ? number
            : null;
    }

    private static JsonNode? GetProperty(JsonNode? node, string name)
    {
        return node is JsonObject obj && obj.TryGetPropertyValue(name, out var value) ? value : null;
    }

    private static JsonNode? ReadPropertyClone(JsonNode? node, string name)
    {
        return node is JsonObject obj && obj.TryGetPropertyValue(name, out var value) ? value?.DeepClone() : null;
    }

    private static bool TryGetProperty(JsonNode? node, string name, out JsonNode? value)
    {
        if (node is JsonObject obj && obj.TryGetPropertyValue(name, out value))
        {
            return true;
        }

        value = null;
        return false;
    }
}
