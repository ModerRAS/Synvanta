using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MyGardenWorld.Rules.Protocol;

/// <summary>Wire parameter for one game interface: obfuscated payload and its legacy MD5 marker.</summary>
public sealed record GameRequestParam(string Sign, string A);

/// <summary>
/// Pure C# port of the legacy gameParam / GameWs request framing. It only constructs data; it has no
/// network access, no retries, no credentials and must not be treated as authorization to send a write.
/// The MD5 value is required by the legacy wire protocol for compatibility and is not a security claim.
/// </summary>
public static class GameRequestSigner
{
    public const string MessageSplit = "$#|#$";
    public const string CryptoKey = GameTextCodec.DefaultKey;

    public static GameRequestParam CreateParam(string iface, JsonNode? arg, string? token)
    {
        ArgumentNullException.ThrowIfNull(iface);
        var dot = iface.IndexOf('.', StringComparison.Ordinal);
        var action = dot >= 0 ? iface[(dot + 1)..] : iface;
        var normalizedArg = IsTruthy(arg) ? arg : new JsonObject();

        var arrayText = new StringBuilder();
        arrayText.Append('[');
        LegacyJsonStringify.AppendString(arrayText, action);
        arrayText.Append(',');
        LegacyJsonStringify.Append(arrayText, normalizedArg);
        arrayText.Append(',');
        if (token is null)
        {
            arrayText.Append("null");
        }
        else
        {
            LegacyJsonStringify.AppendString(arrayText, token);
        }

        arrayText.Append(']');
        var encoded = GameTextCodec.Encode(arrayText.ToString(), CryptoKey);
        return new GameRequestParam(Md5Hex(encoded + CryptoKey), encoded);
    }

    /// <summary>Builds the split-prefixed JSON text the legacy GameWs sends for one request.</summary>
    public static string CreateWebSocketRequest(string requestKey, string iface, JsonNode? arg, string? token)
    {
        ArgumentNullException.ThrowIfNull(requestKey);
        ArgumentNullException.ThrowIfNull(iface);
        var parameter = CreateParam(iface, arg, token);
        var dot = iface.IndexOf('.', StringComparison.Ordinal);
        var route = dot >= 0 ? iface[..dot] : iface;
        var envelope = new JsonObject
        {
            ["e"] = "request",
            ["d"] = new JsonObject
            {
                ["r"] = route,
                ["p"] = new JsonObject
                {
                    ["sign"] = parameter.Sign,
                    ["a"] = parameter.A,
                },
                ["k"] = requestKey,
            },
        };
        var builder = new StringBuilder(MessageSplit);
        LegacyJsonStringify.Append(builder, envelope);
        return builder.ToString();
    }

    [SuppressMessage("Security", "CA5351:Do not use broken cryptographic algorithms", Justification = "The legacy game wire protocol uses MD5 as a request marker; this is compatibility data, not a security primitive.")]
    private static string Md5Hex(string text)
    {
        var digest = MD5.HashData(Encoding.UTF8.GetBytes(text));
        return Convert.ToHexStringLower(digest);
    }

    private static bool IsTruthy(JsonNode? node)
    {
        if (node is null)
        {
            return false;
        }

        return node.GetValueKind() switch
        {
            JsonValueKind.Null or JsonValueKind.False => false,
            JsonValueKind.True => true,
            JsonValueKind.String => node.GetValue<string>().Length > 0,
            JsonValueKind.Number => double.TryParse(node.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && number != 0 && !double.IsNaN(number),
            _ => true,
        };
    }
}

/// <summary>Minimal JSON.stringify-compatible writer for request payload field ordering and escaping.</summary>
internal static class LegacyJsonStringify
{
    public static string Serialize(JsonNode? node)
    {
        var builder = new StringBuilder();
        Append(builder, node);
        return builder.ToString();
    }

    public static void Append(StringBuilder builder, JsonNode? node)
    {
        if (node is null)
        {
            builder.Append("null");
            return;
        }

        switch (node.GetValueKind())
        {
            case JsonValueKind.Object:
                AppendObject(builder, node.AsObject());
                break;
            case JsonValueKind.Array:
                AppendArray(builder, node.AsArray());
                break;
            case JsonValueKind.String:
                AppendString(builder, node.GetValue<string>());
                break;
            case JsonValueKind.Number:
                builder.Append(FormatNumber(node));
                break;
            case JsonValueKind.True:
                builder.Append("true");
                break;
            case JsonValueKind.False:
                builder.Append("false");
                break;
            default:
                builder.Append("null");
                break;
        }
    }

    private static void AppendObject(StringBuilder builder, JsonObject obj)
    {
        builder.Append('{');
        var first = true;
        foreach (var pair in EnumerateProperties(obj))
        {
            if (!first)
            {
                builder.Append(',');
            }

            first = false;
            AppendString(builder, pair.Key);
            builder.Append(':');
            Append(builder, pair.Value);
        }

        builder.Append('}');
    }

    private static void AppendArray(StringBuilder builder, JsonArray array)
    {
        builder.Append('[');
        for (var index = 0; index < array.Count; index++)
        {
            if (index > 0)
            {
                builder.Append(',');
            }

            Append(builder, array[index]);
        }

        builder.Append(']');
    }

    private static IEnumerable<KeyValuePair<string, JsonNode?>> EnumerateProperties(JsonObject obj)
    {
        var indexed = new List<(uint Index, KeyValuePair<string, JsonNode?> Pair)>();
        var others = new List<KeyValuePair<string, JsonNode?>>();
        foreach (var pair in obj)
        {
            if (TryArrayIndex(pair.Key, out var index))
            {
                indexed.Add((index, pair));
            }
            else
            {
                others.Add(pair);
            }
        }

        indexed.Sort(static (left, right) => left.Index.CompareTo(right.Index));
        foreach (var entry in indexed)
        {
            yield return entry.Pair;
        }

        foreach (var pair in others)
        {
            yield return pair;
        }
    }

    private static bool TryArrayIndex(string key, out uint index)
    {
        index = 0;
        if (key.Length == 0 || key.Length > 10 || (key.Length > 1 && key[0] == '0'))
        {
            return false;
        }

        if (!uint.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) || parsed == uint.MaxValue)
        {
            return false;
        }

        index = parsed;
        return true;
    }

    private static string FormatNumber(JsonNode node)
    {
        var raw = node.ToJsonString();
        if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) || !double.IsFinite(number))
        {
            return "null";
        }

        if (number == 0)
        {
            return "0";
        }

        if (number == Math.Truncate(number) && Math.Abs(number) < 1e21)
        {
            return number.ToString("F0", CultureInfo.InvariantCulture);
        }

        return number.ToString("R", CultureInfo.InvariantCulture).Replace("E", "e", StringComparison.Ordinal);
    }

    internal static void AppendString(StringBuilder builder, string text)
    {
        builder.Append('"');
        for (var index = 0; index < text.Length; index++)
        {
            var character = text[index];
            switch (character)
            {
                case '"':
                    builder.Append("\\\"");
                    break;
                case '\\':
                    builder.Append("\\\\");
                    break;
                case '\b':
                    builder.Append("\\b");
                    break;
                case '\f':
                    builder.Append("\\f");
                    break;
                case '\n':
                    builder.Append("\\n");
                    break;
                case '\r':
                    builder.Append("\\r");
                    break;
                case '\t':
                    builder.Append("\\t");
                    break;
                default:
                    if (character < 0x20)
                    {
                        AppendUnicodeEscape(builder, character);
                    }
                    else if (char.IsHighSurrogate(character))
                    {
                        if (index + 1 < text.Length && char.IsLowSurrogate(text[index + 1]))
                        {
                            builder.Append(character);
                            builder.Append(text[++index]);
                        }
                        else
                        {
                            AppendUnicodeEscape(builder, character);
                        }
                    }
                    else if (char.IsLowSurrogate(character))
                    {
                        AppendUnicodeEscape(builder, character);
                    }
                    else
                    {
                        builder.Append(character);
                    }

                    break;
            }
        }

        builder.Append('"');
    }

    private static void AppendUnicodeEscape(StringBuilder builder, char character)
    {
        builder.Append("\\u");
        builder.Append(((int)character).ToString("x4", CultureInfo.InvariantCulture));
    }
}
