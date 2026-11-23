using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Contracts;

namespace Grimoire.Server.Features.Collection.Internal.Rules;

/// <summary>The snake_case keys of the nine writable <c>card</c> members, which are also the error keys.</summary>
internal static class CollectionFieldNames
{
    public const string CatalogPrintId = "catalog_print_id";
    public const string Game = "game";
    public const string Name = "name";
    public const string SetCode = "set_code";
    public const string CollectorNumber = "collector_number";
    public const string Quantity = "quantity";
    public const string Finish = "finish";
    public const string Condition = "condition";
    public const string Notes = "notes";
}

/// <summary>The stored tokens of Phoenix's <c>Ecto.Enum</c> fields and the schema defaults.</summary>
internal static class CollectionTokens
{
    public const string Mtg = "mtg";
    public const string UnknownFinish = "unknown";
    public const string Nonfoil = "nonfoil";
    public const string Foil = "foil";
    public const string Etched = "etched";
    public const string NearMint = "near_mint";

    public static readonly IReadOnlyList<string> Games = ["mtg", "pokemon", "lorcana", "yugioh", "other"];

    public static readonly IReadOnlyList<string> Finishes = [UnknownFinish, Nonfoil, Foil, Etched];

    public static readonly IReadOnlyList<string> Conditions =
        ["mint", "near_mint", "light_played", "moderately_played", "heavily_played", "damaged"];
}

/// <summary>Whether a <c>card</c> member was supplied and how it cast.</summary>
internal enum CollectionParamState
{
    /// <summary>The member is not in <c>card</c>.</summary>
    Absent,

    /// <summary>
    /// The member cast; <see cref="CollectionParam{T}.Raw"/> holds Ecto's cast value and
    /// <see cref="CollectionParam{T}.Value"/> its normalized form.
    /// </summary>
    Cast,

    /// <summary>The member did not cast: Ecto's <c>is invalid</c>.</summary>
    Invalid
}

/// <summary>
/// One supplied member after casting and normalization. <see cref="Raw"/> is the value
/// <c>cast/4</c> compares with the stored field to decide whether it changed;
/// <see cref="Value"/> is what <c>update_change</c> makes of it when it did.
/// </summary>
internal readonly record struct CollectionParam<T>(CollectionParamState State, T Value, T Raw)
{
    public static CollectionParam<T> Absent => new(CollectionParamState.Absent, default!, default!);

    public static CollectionParam<T> Invalid => new(CollectionParamState.Invalid, default!, default!);

    /// <summary>A member with no normalization: its cast value is its value.</summary>
    public static CollectionParam<T> Of(T value) => new(CollectionParamState.Cast, value, value);

    /// <summary>A member whose cast value <paramref name="raw"/> normalizes to <paramref name="value"/>.</summary>
    public static CollectionParam<T> Of(T raw, T value) => new(CollectionParamState.Cast, value, raw);
}

/// <summary>How the <c>catalog_print_id</c> member was supplied.</summary>
internal enum CollectionPrintParamState
{
    /// <summary>The member is not in <c>card</c>; the existing group's reference stands.</summary>
    Absent,

    /// <summary>JSON <c>null</c>, or a string that is blank after trimming: no reference.</summary>
    None,

    /// <summary>A hyphenated UUID, in either case, after trimming.</summary>
    Valid,

    /// <summary>
    /// Any other value. Phoenix's lookup raises a cast error (<c>400</c>); the target answers
    /// <c>is invalid</c> on the field (design Decision 11).
    /// </summary>
    Malformed
}

/// <summary>The supplied <c>catalog_print_id</c>.</summary>
internal readonly record struct CollectionPrintParam(CollectionPrintParamState State, Guid Id)
{
    public static CollectionPrintParam Absent => new(CollectionPrintParamState.Absent, Guid.Empty);
}

/// <summary>The nine writable members of one <c>card</c> object after casting and normalization.</summary>
internal sealed record CollectionCardParams(
    CollectionPrintParam CatalogPrintId,
    CollectionParam<string?> Game,
    CollectionParam<string?> Name,
    CollectionParam<string?> SetCode,
    CollectionParam<string?> CollectorNumber,
    CollectionParam<long?> Quantity,
    CollectionParam<string?> Finish,
    CollectionParam<string?> Condition,
    CollectionParam<string?> Notes)
{
    public static CollectionCardParams Empty { get; } = new(
        CollectionPrintParam.Absent,
        CollectionParam<string?>.Absent,
        CollectionParam<string?>.Absent,
        CollectionParam<string?>.Absent,
        CollectionParam<string?>.Absent,
        CollectionParam<long?>.Absent,
        CollectionParam<string?>.Absent,
        CollectionParam<string?>.Absent,
        CollectionParam<string?>.Absent);
}

/// <summary>
/// Phoenix's <c>Card.changeset/4</c> cast and <c>update_change</c> normalization, at Ecto
/// 3.13 parity (migrate-collection design Decision 4), checked case by case against the
/// compiled Phoenix changeset:
/// <list type="bullet">
/// <item>Members other than the nine writable ones (<c>id</c>, <c>user_id</c>,
/// <c>copy_count</c>, <c>inserted_at</c>, ...) are ignored. A repeated key keeps its last
/// value, as Jason decodes it.</item>
/// <item>A string that is empty after a leading trim is Ecto's empty value, and casts to the
/// schema default: <c>mtg</c> for <c>game</c>, <c>unknown</c> for <c>finish</c>,
/// <c>near_mint</c> for <c>condition</c>, and no value for every other member. JSON
/// <c>null</c> is not empty: it casts to no value.</item>
/// <item><c>quantity</c> takes a JSON integer, or a string shorter than 32 bytes that
/// <c>Integer.parse/1</c> reads whole (an optional sign and ASCII digits). Floats, booleans,
/// other strings, and padded digits are <c>is invalid</c>.</item>
/// <item>Text members take only strings; <c>game</c>, <c>finish</c>, and <c>condition</c>
/// only their exact lowercase tokens.</item>
/// <item>Normalization trims <c>name</c> and <c>collector_number</c>; trims and upcases
/// <c>set_code</c>; trims <c>notes</c> and <c>catalog_print_id</c>, blank becoming no
/// value, with Elixir's whitespace set and case mapping. Each text member keeps its raw
/// cast value as well, because <c>cast/4</c> decides whether a field changed before
/// <c>update_change</c> normalizes it.</item>
/// <item>A string holding an unpaired surrogate or a NUL, which PostgreSQL cannot store,
/// is <c>is invalid</c> rather than a server error.</item>
/// </list>
/// </summary>
internal sealed class CollectionCastingProductRule : IProductRule
{
    /// <summary>Casts the members of a <c>card</c> JSON object.</summary>
    public static CollectionCardParams Cast(JsonElement card)
    {
        if (card.ValueKind != JsonValueKind.Object)
        {
            throw new ArgumentException("The card member must be a JSON object.", nameof(card));
        }

        var members = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var property in card.EnumerateObject())
        {
            // A member name holding an unpaired surrogate cannot be one of the nine fields.
            if (StringOf(property) is { } name)
            {
                members[name] = property.Value;
            }
        }

        return new CollectionCardParams(
            members.TryGetValue(CollectionFieldNames.CatalogPrintId, out var print) ? CastPrint(print) : CollectionPrintParam.Absent,
            CastEnum(members, CollectionFieldNames.Game, CollectionTokens.Games, CollectionTokens.Mtg),
            CastText(members, CollectionFieldNames.Name, CollectionNormalizationProductRule.Trim),
            CastText(members, CollectionFieldNames.SetCode, CollectionNormalizationProductRule.SetCode),
            CastText(members, CollectionFieldNames.CollectorNumber, CollectionNormalizationProductRule.Trim),
            members.TryGetValue(CollectionFieldNames.Quantity, out var quantity) ? CastQuantity(quantity) : CollectionParam<long?>.Absent,
            CastEnum(members, CollectionFieldNames.Finish, CollectionTokens.Finishes, CollectionTokens.UnknownFinish),
            CastEnum(members, CollectionFieldNames.Condition, CollectionTokens.Conditions, CollectionTokens.NearMint),
            CastText(members, CollectionFieldNames.Notes, CollectionNormalizationProductRule.OptionalTrim));
    }

    /// <summary>
    /// A JSON string's value, or null when its escapes hold an unpaired surrogate, which
    /// <see cref="JsonElement.GetString"/> refuses to decode.
    /// </summary>
    private static string? StringOf(JsonElement value)
    {
        try
        {
            return value.GetString();
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    private static string? StringOf(JsonProperty property)
    {
        try
        {
            return property.Name;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>Ecto's default empty value: a string whose leading trim leaves nothing.</summary>
    public static bool IsEmptyValue(string value) =>
        CollectionNormalizationProductRule.TrimLeading(value).Length == 0;

    private static CollectionParam<string?> CastText(
        Dictionary<string, JsonElement> members,
        string key,
        Func<string, string?> normalize)
    {
        if (!members.TryGetValue(key, out var value))
        {
            return CollectionParam<string?>.Absent;
        }

        return value.ValueKind switch
        {
            JsonValueKind.Null => CollectionParam<string?>.Of(null),
            JsonValueKind.String => StringOf(value) is { } text && IsStorable(text)
                ? IsEmptyValue(text) ? CollectionParam<string?>.Of(null) : CollectionParam<string?>.Of(text, normalize(text))
                : CollectionParam<string?>.Invalid,
            _ => CollectionParam<string?>.Invalid
        };
    }

    private static CollectionParam<string?> CastEnum(
        Dictionary<string, JsonElement> members,
        string key,
        IReadOnlyList<string> tokens,
        string schemaDefault)
    {
        if (!members.TryGetValue(key, out var value))
        {
            return CollectionParam<string?>.Absent;
        }

        if (value.ValueKind == JsonValueKind.Null)
        {
            return CollectionParam<string?>.Of(null);
        }

        if (value.ValueKind != JsonValueKind.String || StringOf(value) is not { } text || !IsStorable(text))
        {
            return CollectionParam<string?>.Invalid;
        }

        if (IsEmptyValue(text))
        {
            return CollectionParam<string?>.Of(schemaDefault);
        }

        foreach (var token in tokens)
        {
            if (string.Equals(token, text, StringComparison.Ordinal))
            {
                return CollectionParam<string?>.Of(token);
            }
        }

        return CollectionParam<string?>.Invalid;
    }

    private static CollectionParam<long?> CastQuantity(JsonElement value)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Null:
                return CollectionParam<long?>.Of(null);
            case JsonValueKind.Number:
                // Jason decodes a literal with a fraction or an exponent as a float.
                var raw = value.GetRawText();
                return raw.AsSpan().ContainsAny('.', 'e') || raw.Contains('E', StringComparison.Ordinal)
                    ? CollectionParam<long?>.Invalid
                    : CollectionParam<long?>.Of(Clamp(BigInteger.Parse(raw, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture)));
            case JsonValueKind.String:
                if (StringOf(value) is not { } text || !IsStorable(text))
                {
                    return CollectionParam<long?>.Invalid;
                }

                if (IsEmptyValue(text))
                {
                    return CollectionParam<long?>.Of(null);
                }

                return TryParseElixirInteger(text, out var parsed)
                    ? CollectionParam<long?>.Of(parsed)
                    : CollectionParam<long?>.Invalid;
            default:
                return CollectionParam<long?>.Invalid;
        }
    }

    /// <summary>
    /// Ecto's integer cast of a string: fewer than 32 bytes, and <c>Integer.parse/1</c>
    /// consumes it whole: an optional <c>+</c> or <c>-</c> and one or more ASCII digits.
    /// Values beyond <see cref="long"/> clamp, which keeps every bound check's outcome.
    /// </summary>
    public static bool TryParseElixirInteger(string text, out long value)
    {
        value = 0;
        if (Encoding.UTF8.GetByteCount(text) >= 32)
        {
            return false;
        }

        var digits = text.AsSpan();
        if (digits.Length > 0 && digits[0] is '+' or '-')
        {
            digits = digits[1..];
        }

        if (digits.IsEmpty || digits.ContainsAnyExceptInRange('0', '9'))
        {
            return false;
        }

        value = Clamp(BigInteger.Parse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture));
        return true;
    }

    private static CollectionPrintParam CastPrint(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Null)
        {
            return new CollectionPrintParam(CollectionPrintParamState.None, Guid.Empty);
        }

        // Ecto's :binary_id cast takes any string; Phoenix's lookup then raises on a value that
        // is not a UUID. The target answers every such value, and a non-string, is invalid.
        if (value.ValueKind != JsonValueKind.String || StringOf(value) is not { } text || !IsStorable(text))
        {
            return new CollectionPrintParam(CollectionPrintParamState.Malformed, Guid.Empty);
        }

        var trimmed = CollectionNormalizationProductRule.OptionalTrim(text);
        if (trimmed is null)
        {
            return new CollectionPrintParam(CollectionPrintParamState.None, Guid.Empty);
        }

        return TryParseHyphenatedUuid(trimmed, out var id)
            ? new CollectionPrintParam(CollectionPrintParamState.Valid, id)
            : new CollectionPrintParam(CollectionPrintParamState.Malformed, Guid.Empty);
    }

    private static readonly System.Buffers.SearchValues<char> UuidCharacters =
        System.Buffers.SearchValues.Create("0123456789abcdefABCDEF-");

    /// <summary>Only the 36-character hyphenated form, in either case.</summary>
    public static bool TryParseHyphenatedUuid(string text, out Guid id)
    {
        id = Guid.Empty;
        return text.Length == 36 &&
               !text.AsSpan().ContainsAnyExcept(UuidCharacters) &&
               Guid.TryParseExact(text, "D", out id);
    }

    /// <summary>A string PostgreSQL can store: no NUL and no unpaired surrogate.</summary>
    public static bool IsStorable(string text)
    {
        if (text.Contains('\0', StringComparison.Ordinal))
        {
            return false;
        }

        var remaining = text.AsSpan();
        while (!remaining.IsEmpty)
        {
            if (Rune.DecodeFromUtf16(remaining, out _, out var consumed) != System.Buffers.OperationStatus.Done)
            {
                return false;
            }

            remaining = remaining[consumed..];
        }

        return true;
    }

    private static long Clamp(BigInteger value) =>
        value > long.MaxValue ? long.MaxValue : value < long.MinValue ? long.MinValue : (long)value;
}

/// <summary>
/// Phoenix's normalizers (<c>normalize_string/1</c>, <c>normalize_optional_string/1</c>,
/// <c>normalize_set_code/1</c>) over Elixir's whitespace set and
/// <see cref="ElixirCaseMapping"/>.
/// </summary>
internal sealed class CollectionNormalizationProductRule : IProductRule
{
    /// <summary>
    /// Elixir's <c>String.trim/1</c> set, the Unicode <c>White_Space</c> characters. Unlike
    /// .NET's <see cref="string.Trim()"/>, it keeps U+001C through U+001F, U+180E, U+200B, and
    /// U+FEFF.
    /// </summary>
    private static readonly char[] Whitespace =
    [
        '\u0009', '\u000A', '\u000B', '\u000C', '\u000D', ' ', '\u0085', '\u00A0',
        '\u1680', '\u2000', '\u2001', '\u2002', '\u2003', '\u2004', '\u2005', '\u2006',
        '\u2007', '\u2008', '\u2009', '\u200A', '\u2028', '\u2029', '\u202F', '\u205F',
        '\u3000'
    ];

    public static string Trim(string value) => value.Trim(Whitespace);

    public static string TrimLeading(string value) => value.TrimStart(Whitespace);

    /// <summary><c>normalize_optional_string/1</c>: trimmed, blank becoming no value.</summary>
    public static string? OptionalTrim(string value)
    {
        var trimmed = Trim(value);
        return trimmed.Length == 0 ? null : trimmed;
    }

    /// <summary><c>normalize_set_code/1</c>: trimmed, blank becoming no value, then <c>String.upcase/1</c>.</summary>
    public static string? SetCode(string value) =>
        OptionalTrim(value) is { } trimmed ? ElixirCaseMapping.Upcase(trimmed) : null;
}
