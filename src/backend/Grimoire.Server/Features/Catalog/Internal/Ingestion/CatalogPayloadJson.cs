using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Grimoire.Server.Features.Catalog.Internal.Ingestion;

/// <summary>
/// Erlang's <c>:erlang.float_to_binary(f, [:short])</c>, which Jason uses to encode a float:
/// the shortest round-trip digits, written in plain form (<c>"1234.5"</c>, <c>"0.0001"</c>)
/// unless the scientific form (<c>"1.0e3"</c>, <c>"1.2e-4"</c>) is strictly shorter or the
/// magnitude is at least 2^53 (<c>"9.007199254740992e15"</c>).
/// </summary>
internal static class ShortestFloatText
{
    /// <summary>2^53, the magnitude from which Erlang always writes the scientific form.</summary>
    private const double IntegerPrecisionLimit = 9007199254740992.0;

    public static string Format(double value)
    {
        if (!double.IsFinite(value))
        {
            throw new ArgumentOutOfRangeException(nameof(value), value, "An Erlang float is finite.");
        }

        // .NET's "R" is the shortest round-trip form, as plain digits or d.dddE+xx.
        var text = value.ToString("R", CultureInfo.InvariantCulture);
        var negative = text.StartsWith('-');
        if (negative)
        {
            text = text[1..];
        }

        var exponentAt = text.IndexOfAny(['E', 'e']);
        var exponent = exponentAt < 0 ? 0 : int.Parse(text.AsSpan(exponentAt + 1), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
        var mantissa = exponentAt < 0 ? text : text[..exponentAt];
        var pointAt = mantissa.IndexOf('.', StringComparison.Ordinal);
        var digits = new StringBuilder(mantissa.Length);
        foreach (var character in mantissa)
        {
            if (character != '.')
            {
                digits.Append(character);
            }
        }

        // value = 0.<digits> x 10^(point + exponent), before stripping leading zeros.
        var point = (pointAt < 0 ? mantissa.Length : pointAt) + exponent;
        var all = digits.ToString();
        var leading = 0;
        while (leading < all.Length && all[leading] == '0')
        {
            leading++;
        }

        var significant = all[leading..].TrimEnd('0');
        var sign = negative ? "-" : string.Empty;
        if (significant.Length == 0)
        {
            return sign + "0.0";
        }

        // The scientific exponent: value = d.ddd x 10^scientific.
        var scientific = point - leading - 1;
        var scientificForm = significant[..1] + "." + (significant.Length > 1 ? significant[1..] : "0") +
            "e" + scientific.ToString(CultureInfo.InvariantCulture);

        string plainForm;
        if (scientific >= 0)
        {
            var integerLength = scientific + 1;
            plainForm = significant.Length > integerLength
                ? significant[..integerLength] + "." + significant[integerLength..]
                : significant.PadRight(integerLength, '0') + ".0";
        }
        else
        {
            plainForm = "0." + new string('0', -scientific - 1) + significant;
        }

        // Erlang writes a value of magnitude 2^53 or more in scientific form even when the plain
        // form is shorter, because not every integer that large is representable.
        var forceScientific = Math.Abs(value) >= IntegerPrecisionLimit;
        return sign + (!forceScientific && plainForm.Length <= scientificForm.Length ? plainForm : scientificForm);
    }
}

/// <summary>
/// The raw payload Phoenix would have stored. Phoenix decodes each card with Jason and
/// Postgrex re-encodes the map with Jason, so every JSON float reaches <c>jsonb</c> in Erlang's
/// short form (<c>1000000.0</c> becomes <c>1.0e6</c>), and PostgreSQL's <c>numeric</c> keeps
/// that form's scale. Strings, integers, key order, and whitespace already normalize the same
/// way in <c>jsonb</c>, so only a float whose source text differs from its short form needs a
/// rewrite; every other payload is staged byte for byte.
/// </summary>
internal static class CatalogPayloadJson
{
    private static readonly JsonReaderOptions ReaderOptions = new() { MaxDepth = 256 };

    private static readonly JsonWriterOptions WriterOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Indented = false,
        SkipValidation = true
    };

    /// <summary>The payload with each float in Erlang's short form; the input itself when none differs.</summary>
    public static ReadOnlyMemory<byte> Canonicalize(ReadOnlyMemory<byte> utf8Json)
    {
        return NeedsRewrite(utf8Json.Span) ? Rewrite(utf8Json.Span) : utf8Json;
    }

    private static bool NeedsRewrite(ReadOnlySpan<byte> json)
    {
        var reader = new Utf8JsonReader(json, ReaderOptions);
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.Number && IsFloat(reader.ValueSpan) &&
                !reader.ValueSpan.SequenceEqual(Encoding.ASCII.GetBytes(Short(reader.ValueSpan))))
            {
                return true;
            }
        }

        return false;
    }

    private static ReadOnlyMemory<byte> Rewrite(ReadOnlySpan<byte> json)
    {
        var buffer = new ArrayBufferWriter<byte>(json.Length + 32);
        using (var writer = new Utf8JsonWriter(buffer, WriterOptions))
        {
            var reader = new Utf8JsonReader(json, ReaderOptions);
            while (reader.Read())
            {
                switch (reader.TokenType)
                {
                    case JsonTokenType.StartObject:
                        writer.WriteStartObject();
                        break;
                    case JsonTokenType.EndObject:
                        writer.WriteEndObject();
                        break;
                    case JsonTokenType.StartArray:
                        writer.WriteStartArray();
                        break;
                    case JsonTokenType.EndArray:
                        writer.WriteEndArray();
                        break;
                    case JsonTokenType.PropertyName:
                        writer.WritePropertyName(reader.GetString()!);
                        break;
                    case JsonTokenType.String:
                        writer.WriteStringValue(reader.GetString());
                        break;
                    case JsonTokenType.Number:
                        writer.WriteRawValue(
                            IsFloat(reader.ValueSpan) ? Encoding.ASCII.GetBytes(Short(reader.ValueSpan)) : reader.ValueSpan,
                            skipInputValidation: true);
                        break;
                    case JsonTokenType.True:
                        writer.WriteBooleanValue(true);
                        break;
                    case JsonTokenType.False:
                        writer.WriteBooleanValue(false);
                        break;
                    case JsonTokenType.Null:
                        writer.WriteNullValue();
                        break;
                }
            }
        }

        return buffer.WrittenMemory;
    }

    /// <summary>Jason decodes a number with a fraction or an exponent as a float.</summary>
    private static bool IsFloat(ReadOnlySpan<byte> number) => number.IndexOfAny((byte)'.', (byte)'e', (byte)'E') >= 0;

    private static string Short(ReadOnlySpan<byte> number)
    {
        var value = double.Parse(number, NumberStyles.Float, CultureInfo.InvariantCulture);
        return double.IsFinite(value)
            ? ShortestFloatText.Format(value)
            : throw new CatalogSourceFormatException("A card payload holds a float outside the double range.");
    }
}
