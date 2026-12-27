using System.Globalization;
using System.Text;

namespace MyGardenWorld.Rules.Protocol;

/// <summary>
/// Parser for the small JavaScript object-literal subset used by mo.DS.setSingle schema declarations.
/// It never evaluates code: only literals (objects, arrays, strings, numbers, booleans and null) are accepted.
/// Unsupported syntax throws FormatException so the caller can skip that declaration like the old collector.
/// </summary>
internal sealed class ProtocolSchemaLiteralParser
{
    private readonly string _text;
    private int _position;

    private ProtocolSchemaLiteralParser(string text)
    {
        _text = text;
    }

    public static object? Parse(string text)
    {
        var parser = new ProtocolSchemaLiteralParser(text);
        var value = parser.ParseValue();
        parser.SkipTrivia();
        if (parser._position != text.Length)
        {
            throw new FormatException("Unexpected content after schema literal.");
        }

        return value;
    }

    private object? ParseValue()
    {
        SkipTrivia();
        if (_position >= _text.Length)
        {
            throw new FormatException("Unexpected end of schema literal.");
        }

        var current = _text[_position];
        if (current == '{')
        {
            return ParseObject();
        }

        if (current == '[')
        {
            return ParseArray();
        }

        if (current is '\'' or '"')
        {
            return ParseString();
        }

        if (current == '-' || char.IsAsciiDigit(current) || current == '.')
        {
            return ParseNumber();
        }

        if (IsIdentifierStart(current))
        {
            return ParseKeyword();
        }

        throw new FormatException("Unsupported token in schema literal.");
    }

    private Dictionary<string, object?> ParseObject()
    {
        _position++;
        var result = new Dictionary<string, object?>(StringComparer.Ordinal);
        SkipTrivia();
        if (TryConsume('}'))
        {
            return result;
        }

        while (true)
        {
            SkipTrivia();
            string key;
            if (_position < _text.Length && (_text[_position] is '\'' or '"'))
            {
                key = ParseString();
            }
            else
            {
                key = ParseIdentifier();
            }

            SkipTrivia();
            Require(':');
            var value = ParseValue();
            result[key] = value;
            SkipTrivia();
            if (TryConsume(','))
            {
                SkipTrivia();
                if (TryConsume('}'))
                {
                    return result;
                }

                continue;
            }

            Require('}');
            return result;
        }
    }

    private List<object?> ParseArray()
    {
        _position++;
        var result = new List<object?>();
        SkipTrivia();
        if (TryConsume(']'))
        {
            return result;
        }

        while (true)
        {
            result.Add(ParseValue());
            SkipTrivia();
            if (TryConsume(','))
            {
                SkipTrivia();
                if (TryConsume(']'))
                {
                    return result;
                }

                continue;
            }

            Require(']');
            return result;
        }
    }

    private string ParseString()
    {
        var quote = _text[_position++];
        var builder = new StringBuilder();
        while (_position < _text.Length)
        {
            var current = _text[_position++];
            if (current == quote)
            {
                return builder.ToString();
            }

            if (current != '\\')
            {
                builder.Append(current);
                continue;
            }

            if (_position >= _text.Length)
            {
                throw new FormatException("Unterminated string escape.");
            }

            var escaped = _text[_position++];
            switch (escaped)
            {
                case 'n': builder.Append('\n'); break;
                case 'r': builder.Append('\r'); break;
                case 't': builder.Append('\t'); break;
                case 'b': builder.Append('\b'); break;
                case 'f': builder.Append('\f'); break;
                case 'v': builder.Append('\v'); break;
                case '0': builder.Append('\0'); break;
                case 'u':
                    builder.Append(ParseHexCodePoint(4));
                    break;
                case 'x':
                    builder.Append(ParseHexCodePoint(2));
                    break;
                default: builder.Append(escaped); break;
            }
        }

        throw new FormatException("Unterminated string in schema literal.");
    }

    private char ParseHexCodePoint(int digits)
    {
        if (_position + digits > _text.Length)
        {
            throw new FormatException("Incomplete hexadecimal escape.");
        }

        var raw = _text.AsSpan(_position, digits);
        if (!ushort.TryParse(raw, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var value))
        {
            throw new FormatException("Invalid hexadecimal escape.");
        }

        _position += digits;
        return (char)value;
    }

    private object ParseNumber()
    {
        var start = _position;
        if (_text[_position] == '-')
        {
            _position++;
        }

        while (_position < _text.Length && (char.IsAsciiDigit(_text[_position]) || _text[_position] is '.' or 'e' or 'E' or '+' or '-'))
        {
            _position++;
        }

        var raw = _text[start.._position];
        if (raw.Contains('.', StringComparison.Ordinal) || raw.Contains('e', StringComparison.OrdinalIgnoreCase))
        {
            if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
            {
                throw new FormatException("Invalid floating point literal.");
            }

            return number;
        }

        if (!long.TryParse(raw, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var integer))
        {
            throw new FormatException("Invalid integer literal.");
        }

        return integer;
    }

    private object? ParseKeyword()
    {
        var word = ParseIdentifier();
        return word switch
        {
            "true" => true,
            "false" => false,
            "null" => null,
            _ => throw new FormatException("Unsupported identifier in schema literal."),
        };
    }

    private string ParseIdentifier()
    {
        SkipTrivia();
        var start = _position;
        if (_position >= _text.Length || !IsIdentifierStart(_text[_position]))
        {
            throw new FormatException("Identifier expected.");
        }

        _position++;
        while (_position < _text.Length && IsIdentifierPart(_text[_position]))
        {
            _position++;
        }

        return _text[start.._position];
    }

    private void SkipTrivia()
    {
        while (_position < _text.Length)
        {
            var current = _text[_position];
            if (char.IsWhiteSpace(current))
            {
                _position++;
                continue;
            }

            if (current == '/' && _position + 1 < _text.Length && _text[_position + 1] == '/')
            {
                _position += 2;
                while (_position < _text.Length && _text[_position] != '\n')
                {
                    _position++;
                }

                continue;
            }

            if (current == '/' && _position + 1 < _text.Length && _text[_position + 1] == '*')
            {
                _position += 2;
                while (_position + 1 < _text.Length && !(_text[_position] == '*' && _text[_position + 1] == '/'))
                {
                    _position++;
                }

                _position = Math.Min(_position + 2, _text.Length);
                continue;
            }

            break;
        }
    }

    private bool TryConsume(char expected)
    {
        if (_position < _text.Length && _text[_position] == expected)
        {
            _position++;
            return true;
        }

        return false;
    }

    private void Require(char expected)
    {
        if (!TryConsume(expected))
        {
            throw new FormatException($"Expected '{expected}' in schema literal.");
        }
    }

    private static bool IsIdentifierStart(char value) => char.IsAsciiLetter(value) || value is '_' or '$';

    private static bool IsIdentifierPart(char value) => char.IsAsciiLetterOrDigit(value) || value is '_' or '$';
}
