using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;

namespace Grimoire.GameRules.Compilation;

/// <summary>
/// Reads one support-manifest line: a JSON object, array, string, integer, boolean, or null, as a
/// <see cref="RulesValue"/>. It returns null instead of throwing for anything it does not accept,
/// including fractions and exponents, which no manifest field holds, duplicate keys, text that is not
/// valid UTF-16, and nesting deeper than a manifest line needs.
/// </summary>
internal static class SupportManifestJson
{
    private const int MaxDepth = 8;

    /// <summary>The most digits an integer may have, so it always fits a 64-bit integer.</summary>
    private const int MaxDigits = 18;

    /// <summary>The line's value, or null when it is not one well-formed JSON value.</summary>
    public static RulesValue? TryParse(string line)
    {
        ArgumentNullException.ThrowIfNull(line);
        var position = 0;
        var value = Value(line, ref position, 0);
        SkipWhitespace(line, ref position);
        return value is not null && position == line.Length ? value : null;
    }

    private static RulesValue? Value(string text, ref int position, int depth)
    {
        SkipWhitespace(text, ref position);
        if (position >= text.Length || depth > MaxDepth)
        {
            return null;
        }

        return text[position] switch
        {
            '{' => Object(text, ref position, depth),
            '[' => List(text, ref position, depth),
            '"' => Text(text, ref position) is { } value ? RulesValue.FromString(value) : null,
            't' => Literal(text, ref position, "true") ? RulesValue.FromBoolean(true) : null,
            'f' => Literal(text, ref position, "false") ? RulesValue.FromBoolean(false) : null,
            'n' => Literal(text, ref position, "null") ? RulesValue.Null : null,
            _ => Integer(text, ref position),
        };
    }

    private static RulesMap? Object(string text, ref int position, int depth)
    {
        position++;
        var entries = ImmutableArray.CreateBuilder<KeyValuePair<string, RulesValue>>();
        SkipWhitespace(text, ref position);
        if (position < text.Length && text[position] == '}')
        {
            position++;
            return RulesValue.EmptyMap;
        }

        while (true)
        {
            SkipWhitespace(text, ref position);
            if (position >= text.Length || text[position] != '"' || Text(text, ref position) is not { } key)
            {
                return null;
            }

            SkipWhitespace(text, ref position);
            if (position >= text.Length || text[position] != ':')
            {
                return null;
            }

            position++;
            if (Value(text, ref position, depth + 1) is not { } value)
            {
                return null;
            }

            entries.Add(KeyValuePair.Create(key, value));
            SkipWhitespace(text, ref position);
            if (position >= text.Length)
            {
                return null;
            }

            if (text[position] == '}')
            {
                position++;
                return RulesValue.TryCreateMap(entries, out var map) ? map : null;
            }

            if (text[position] != ',')
            {
                return null;
            }

            position++;
        }
    }

    private static RulesList? List(string text, ref int position, int depth)
    {
        position++;
        var items = ImmutableArray.CreateBuilder<RulesValue>();
        SkipWhitespace(text, ref position);
        if (position < text.Length && text[position] == ']')
        {
            position++;
            return RulesValue.List(items);
        }

        while (true)
        {
            if (Value(text, ref position, depth + 1) is not { } value)
            {
                return null;
            }

            items.Add(value);
            SkipWhitespace(text, ref position);
            if (position >= text.Length)
            {
                return null;
            }

            if (text[position] == ']')
            {
                position++;
                return RulesValue.List(items);
            }

            if (text[position] != ',')
            {
                return null;
            }

            position++;
        }
    }

    /// <summary>A quoted string starting at <paramref name="position"/>, or null when it is malformed or not valid UTF-16.</summary>
    private static string? Text(string text, ref int position)
    {
        position++;
        var builder = new System.Text.StringBuilder();
        while (position < text.Length)
        {
            var current = text[position++];
            if (current == '"')
            {
                var value = builder.ToString();
                return CanonicalWriter.IsValidText(value) ? value : null;
            }

            if (current < ' ')
            {
                return null;
            }

            if (current != '\\')
            {
                builder.Append(current);
                continue;
            }

            if (position >= text.Length)
            {
                return null;
            }

            var escape = text[position++];
            switch (escape)
            {
                case '"' or '\\' or '/':
                    builder.Append(escape);
                    break;
                case 'b':
                    builder.Append('\b');
                    break;
                case 'f':
                    builder.Append('\f');
                    break;
                case 'n':
                    builder.Append('\n');
                    break;
                case 'r':
                    builder.Append('\r');
                    break;
                case 't':
                    builder.Append('\t');
                    break;
                case 'u' when Hex4(text, position) is { } unit:
                    builder.Append(unit);
                    position += 4;
                    break;
                default:
                    return null;
            }
        }

        return null;
    }

    private static char? Hex4(string text, int position)
    {
        if (position + 4 > text.Length)
        {
            return null;
        }

        var value = 0;
        for (var index = position; index < position + 4; index++)
        {
            var digit = text[index] switch
            {
                >= '0' and <= '9' => text[index] - '0',
                >= 'a' and <= 'f' => text[index] - 'a' + 10,
                >= 'A' and <= 'F' => text[index] - 'A' + 10,
                _ => -1,
            };
            if (digit < 0)
            {
                return null;
            }

            value = (value * 16) + digit;
        }

        return (char)value;
    }

    /// <summary>An integer with an optional minus sign and no leading zero, fraction, or exponent.</summary>
    private static RulesInteger? Integer(string text, ref int position)
    {
        var negative = text[position] == '-';
        var start = negative ? position + 1 : position;
        var end = start;
        while (end < text.Length && text[end] is >= '0' and <= '9')
        {
            end++;
        }

        var digits = end - start;
        if (digits == 0 || digits > MaxDigits || (digits > 1 && text[start] == '0') ||
            (end < text.Length && text[end] is '.' or 'e' or 'E'))
        {
            return null;
        }

        var value = 0L;
        for (var index = start; index < end; index++)
        {
            value = (value * 10) + (text[index] - '0');
        }

        position = end;
        return RulesValue.FromInt64(negative ? -value : value);
    }

    private static bool Literal(string text, ref int position, string literal)
    {
        if (!text.AsSpan(position).StartsWith(literal, StringComparison.Ordinal))
        {
            return false;
        }

        position += literal.Length;
        return true;
    }

    private static void SkipWhitespace(string text, ref int position)
    {
        while (position < text.Length && text[position] is ' ' or '\t' or '\n' or '\r')
        {
            position++;
        }
    }
}
