using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Grimoire.Server.Http;

/// <summary>
/// Writes a decimal as a JSON string that keeps its scale (<c>1.50</c> stays
/// <c>"1.50"</c>, never an exponent), as Phoenix's <c>Decimal.to_string(value, :normal)</c>
/// did, and reads one back. <see cref="OpenApiDocuments"/> documents every member that uses it
/// as a decimal string.
/// </summary>
internal sealed class DecimalStringJsonConverter : JsonConverter<decimal?>
{
    /// <summary>The pattern a decimal string matches in the generated documents.</summary>
    public const string Pattern = "^-?[0-9]+(\\.[0-9]+)?$";

    public override bool HandleNull => true;

    public override decimal? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null)
        {
            return null;
        }

        if (reader.TokenType != JsonTokenType.String ||
            !decimal.TryParse(
                reader.GetString(),
                NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture,
                out var value))
        {
            throw new JsonException("Expected a decimal string.");
        }

        return value;
    }

    public override void Write(Utf8JsonWriter writer, decimal? value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);

        if (value is { } number)
        {
            writer.WriteStringValue(number.ToString(CultureInfo.InvariantCulture));
        }
        else
        {
            writer.WriteNullValue();
        }
    }
}

/// <summary>
/// Marks a <see cref="JsonElement"/> member that always holds a JSON object, such as a
/// stored provider payload passed through unchanged. <see cref="OpenApiDocuments"/>
/// documents it as <c>type: object</c> rather than as any value.
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
internal sealed class RawJsonObjectAttribute : Attribute;
