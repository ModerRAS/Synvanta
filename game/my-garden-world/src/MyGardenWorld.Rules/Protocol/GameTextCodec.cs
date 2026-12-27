using System.Globalization;
using System.Text;
using System.Text.Json;

namespace MyGardenWorld.Rules.Protocol;

/// <summary>
/// Port of the old game's xorAll/xorRev text codec (key "smallaitt") for schema names carried in a
/// response's d field. This is data de-obfuscation only: no script or dynamic code execution.
/// </summary>
public static class GameTextCodec
{
    public const string DefaultKey = "smallaitt";

    public static string Encode(string text, string key = DefaultKey)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(key);
        // Legacy en() uses Array.from(text), i.e. code points, then charCodeAt(0). A surrogate pair
        // therefore contributes only its lead UTF-16 code unit; BMP text (ASCII/Chinese) is unchanged.
        var codes = new List<int>(text.Length);
        for (var index = 0; index < text.Length; index++)
        {
            var value = (int)text[index];
            if (char.IsHighSurrogate(text[index]) && index + 1 < text.Length && char.IsLowSurrogate(text[index + 1]))
            {
                index++;
            }

            foreach (var keyChar in key)
            {
                value ^= keyChar;
            }

            codes.Add(value);
        }

        return JsonSerializer.Serialize(codes);
    }

    public static string Decode(string encoded, string key = DefaultKey)
    {
        ArgumentNullException.ThrowIfNull(encoded);
        ArgumentNullException.ThrowIfNull(key);
        int[]? codes;
        try
        {
            codes = JsonSerializer.Deserialize<int[]>(encoded);
        }
        catch (JsonException exception)
        {
            throw new FormatException("Encoded game text is not an integer JSON array.", exception);
        }

        if (codes is null)
        {
            throw new FormatException("Encoded game text is null.");
        }

        var builder = new StringBuilder(codes.Length);
        foreach (var code in codes)
        {
            var value = code;
            for (var index = key.Length - 1; index >= 0; index--)
            {
                value ^= key[index];
            }

            builder.Append((char)value);
        }

        return builder.ToString();
    }
}
