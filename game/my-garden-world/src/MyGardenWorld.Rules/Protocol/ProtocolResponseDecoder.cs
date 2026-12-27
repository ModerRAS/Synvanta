using System.Globalization;
using System.Text.Json.Nodes;

namespace MyGardenWorld.Rules.Protocol;

/// <summary>The decoded parts of a wire response envelope; fields mirror the old washResponse result.</summary>
public sealed record DecodedProtocolResponse(
    JsonNode? Value,
    string? SchemaName,
    string? ErrorMessage,
    long? ReceivedUnixMs,
    long? ResponseUnixMs);

/// <summary>
/// Schema-driven response decoder. Like the old decodeValue/washResponse, it renames mini keys to readable
/// field names, resolves nested schema references namespace-relative to the enclosing schema, and preserves
/// untyped/unknown fields as raw JSON rather than guessing their type.
/// </summary>
public sealed class ProtocolResponseDecoder
{
    private readonly ProtocolSchemaSet _schemas;

    public ProtocolResponseDecoder(ProtocolSchemaSet schemas)
    {
        _schemas = schemas ?? throw new ArgumentNullException(nameof(schemas));
    }

    /// <summary>Decodes an already-parsed raw response object with v/d/m/r/t fields.</summary>
    public DecodedProtocolResponse DecodeFrame(JsonNode? response)
    {
        if (response is not JsonObject envelope)
        {
            return new DecodedProtocolResponse(response?.DeepClone(), null, null, null, null);
        }

        var value = envelope["v"]?.DeepClone();
        string? schemaName = null;
        if (value is not null
            && envelope.TryGetPropertyValue("d", out var schemaNode)
            && schemaNode is JsonValue schemaValue
            && schemaValue.TryGetValue<string>(out var encodedSchema)
            && !string.IsNullOrEmpty(encodedSchema))
        {
            schemaName = GameTextCodec.Decode(encodedSchema);
            value = DecodeValue(value, schemaName);
        }

        return new DecodedProtocolResponse(
            value,
            schemaName,
            ReadErrorMessage(envelope["m"]),
            ReadUnixMilliseconds(envelope["r"]),
            ReadUnixMilliseconds(envelope["t"]));
    }

    public JsonNode? DecodeValue(JsonNode? value, string? type, string ns = "G")
    {
        if (value is null || string.IsNullOrEmpty(type))
        {
            return value?.DeepClone();
        }

        if (type == "Date")
        {
            return DecodeDate(value);
        }

        if (type == "INumMap")
        {
            return value.DeepClone();
        }

        if (type.EndsWith("[]", StringComparison.Ordinal))
        {
            var innerType = type[..^2];
            if (value is not JsonArray array)
            {
                return value.DeepClone();
            }

            var decoded = new JsonArray();
            foreach (var item in array)
            {
                decoded.Add(DecodeValue(item, ResolveType(innerType, ns), ns));
            }

            return decoded;
        }

        if (TryParseMapType(type, out var innerRaw))
        {
            if (innerRaw.StartsWith('{'))
            {
                return value.DeepClone();
            }

            var innerType = ResolveType(innerRaw, ns);
            if (value is not JsonObject map)
            {
                return value.DeepClone();
            }

            var decoded = new JsonObject();
            foreach (var pair in map)
            {
                decoded[pair.Key] = DecodeValue(pair.Value, innerType, ns);
            }

            return decoded;
        }

        if (!_schemas.TryGet(type, out var schema) || value is not JsonObject source)
        {
            return value.DeepClone();
        }

        var nextNamespace = type.LastIndexOf('.') is var dot and >= 0 ? type[..dot] : ns;
        var result = new JsonObject();
        foreach (var field in schema.Fields)
        {
            if (source.TryGetPropertyValue(field.MiniKey, out var fieldValue))
            {
                var fieldType = ResolveType(field.Type, nextNamespace);
                result[field.Name] = DecodeValue(fieldValue, fieldType, nextNamespace);
            }
        }

        return result;
    }

    public static string? ResolveType(string? type, string ns = "G")
    {
        if (string.IsNullOrEmpty(type)
            || type is "number" or "string" or "boolean" or "any" or "Date" or "INumMap"
            || (type.StartsWith('{') && type.EndsWith('}')))
        {
            return type;
        }

        if (type.EndsWith("[]", StringComparison.Ordinal))
        {
            return (ResolveType(type[..^2], ns) ?? string.Empty) + "[]";
        }

        return type.Contains('.', StringComparison.Ordinal) ? type : ns + "." + type;
    }

    private static bool TryParseMapType(string type, out string innerRaw)
    {
        innerRaw = string.Empty;
        if (type.Length < 5 || type[0] != '{' || type[1] != '[' || type[^1] != '}')
        {
            return false;
        }

        var closeBracket = type.IndexOf(']', 2);
        if (closeBracket < 2 || closeBracket + 2 >= type.Length || type[closeBracket + 1] != ':')
        {
            return false;
        }

        innerRaw = type[(closeBracket + 2)..^1].Trim();
        return innerRaw.Length > 0;
    }

    private static JsonNode? DecodeDate(JsonNode value)
    {
        if (TryReadNumber(value, out var raw) && raw >= long.MinValue && raw <= long.MaxValue)
        {
            try
            {
                var instant = DateTimeOffset.FromUnixTimeMilliseconds((long)raw);
                return JsonValue.Create(instant.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture));
            }
            catch (ArgumentOutOfRangeException)
            {
                return value.DeepClone();
            }
        }

        return value.DeepClone();
    }

    private static string? ReadErrorMessage(JsonNode? node) => node switch
    {
        null => null,
        JsonValue value when value.TryGetValue<string>(out var text) => string.IsNullOrEmpty(text) ? null : text,
        _ => node.ToJsonString(),
    };

    private static long? ReadUnixMilliseconds(JsonNode? node)
    {
        if (!TryReadNumber(node, out var number))
        {
            return null;
        }

        return number >= long.MinValue && number <= long.MaxValue ? (long)number : null;
    }

    private static bool TryReadNumber(JsonNode? node, out double number)
    {
        number = 0;
        if (node is null || node.GetValueKind() != System.Text.Json.JsonValueKind.Number)
        {
            return false;
        }

        return double.TryParse(node.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture, out number)
            && double.IsFinite(number);
    }
}
