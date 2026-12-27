using System.Globalization;

namespace MyGardenWorld.Rules.Protocol;

/// <summary>
/// Compiles mo.DS.setSingle schema declarations directly from the official script text with a literal-only
/// parser. It neither executes JavaScript nor requires Node; malformed declarations are skipped as failures.
/// </summary>
public static class ProtocolSchemaCompiler
{
    public const string DeclarationNeedle = "mo.DS.setSingle(\"";

    public static ProtocolSchemaSet Compile(string gameScriptText)
    {
        ArgumentNullException.ThrowIfNull(gameScriptText);
        var schemas = new Dictionary<string, ProtocolSchema>(StringComparer.Ordinal);
        var position = 0;
        while ((position = gameScriptText.IndexOf(DeclarationNeedle, position, StringComparison.Ordinal)) >= 0)
        {
            var nameStart = position + DeclarationNeedle.Length;
            var nameEnd = gameScriptText.IndexOf('"', nameStart);
            if (nameEnd < 0)
            {
                break;
            }

            var name = gameScriptText[nameStart..nameEnd];
            var objectStart = gameScriptText.IndexOf('{', nameEnd);
            if (objectStart < 0)
            {
                position = nameEnd + 1;
                continue;
            }

            var objectEnd = FindMatchingBrace(gameScriptText, objectStart);
            if (objectEnd <= objectStart)
            {
                position = nameEnd + 1;
                continue;
            }

            var literal = gameScriptText[objectStart..(objectEnd + 1)];
            try
            {
                if (ProtocolSchemaLiteralParser.Parse(literal) is Dictionary<string, object?> fields
                    && TryCreateSchema(name, fields, out var schema))
                {
                    schemas[name] = schema;
                }
            }
            catch (FormatException)
            {
                // Old collector ignored schema literals that were not standalone. Keep the same fail-closed behavior.
            }

            position = objectEnd + 1;
        }

        return new ProtocolSchemaSet(schemas);
    }

    private static int FindMatchingBrace(string text, int objectStart)
    {
        var depth = 0;
        char quote = default;
        var quoteOpen = false;
        var escaped = false;
        for (var index = objectStart; index < text.Length; index++)
        {
            var current = text[index];
            if (quoteOpen)
            {
                if (escaped)
                {
                    escaped = false;
                }
                else if (current == '\\')
                {
                    escaped = true;
                }
                else if (current == quote)
                {
                    quoteOpen = false;
                }

                continue;
            }

            if (current is '"' or '\'')
            {
                quote = current;
                quoteOpen = true;
                continue;
            }

            if (current == '{')
            {
                depth++;
            }
            else if (current == '}')
            {
                depth--;
                if (depth == 0)
                {
                    return index;
                }
            }
        }

        return -1;
    }

    private static bool TryCreateSchema(string name, Dictionary<string, object?> fields, out ProtocolSchema schema)
    {
        var compiledFields = new List<ProtocolSchemaField>(fields.Count);
        foreach (var pair in fields)
        {
            if (!TryCreateField(pair.Key, pair.Value, out var field))
            {
                schema = null!;
                return false;
            }

            compiledFields.Add(field);
        }

        schema = new ProtocolSchema(name, compiledFields);
        return true;
    }

    private static bool TryCreateField(string name, object? rawSpec, out ProtocolSchemaField field)
    {
        string miniKey;
        string? type = null;
        switch (rawSpec)
        {
            case long integer:
                miniKey = integer.ToString(CultureInfo.InvariantCulture);
                break;
            case double number:
                miniKey = number.ToString("R", CultureInfo.InvariantCulture);
                break;
            case string text:
                var separator = text.IndexOf(':', StringComparison.Ordinal);
                if (separator < 0)
                {
                    miniKey = text;
                }
                else
                {
                    miniKey = text[..separator];
                    type = text[(separator + 1)..].Trim();
                }

                break;
            case bool boolean:
                miniKey = boolean ? "true" : "false";
                break;
            case null:
                miniKey = "null";
                break;
            default:
                field = null!;
                return false;
        }

        field = new ProtocolSchemaField(name, miniKey, type);
        return true;
    }
}
