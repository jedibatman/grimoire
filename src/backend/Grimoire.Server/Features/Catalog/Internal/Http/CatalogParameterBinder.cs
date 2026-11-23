using System.Globalization;
using Grimoire.Server.Features.Catalog.Internal.Reading;
using Grimoire.Server.Features.Catalog.Internal.Rules;
using Microsoft.AspNetCore.WebUtilities;

namespace Grimoire.Server.Features.Catalog.Internal.Http;

/// <summary>
/// A bound catalog search (design Decision 4). Values are trimmed with blanks dropped,
/// case-normalized, and deduplicated after the case transform, keeping first occurrence.
/// </summary>
/// <param name="Query">
/// The trimmed search text; <c>null</c> in browse mode (absent, blank, or <c>*</c>). It is
/// not lowercased here: query normalization is a catalog search rule.
/// </param>
/// <param name="Page">The one-based page, from 1 to <see cref="int.MaxValue"/>.</param>
/// <param name="Sets">Upper-cased set codes.</param>
/// <param name="Rarities">Lower-cased rarities.</param>
/// <param name="Colors">Upper-cased colors.</param>
/// <param name="Types">Lower-cased type fragments.</param>
internal sealed record CatalogSearchRequest(
    string? Query,
    int Page,
    IReadOnlyList<string> Sets,
    IReadOnlyList<string> Rarities,
    IReadOnlyList<string> Colors,
    IReadOnlyList<string> Types)
{
    /// <summary>Results per page.</summary>
    public const int PageSize = 20;

    /// <summary>The search-text bound, in Unicode code points after trimming.</summary>
    public const int MaximumQueryCodePoints = 200;

    public CatalogSearchMode Mode => Query is null ? CatalogSearchMode.Browse : CatalogSearchMode.Search;

    /// <summary>The 64-bit row offset of <see cref="Page"/>; it never overflows.</summary>
    public long Offset => ((long)Page - 1) * PageSize;
}

/// <summary>A well-formed catalog identifier: a UUID in its 36-character hyphenated form.</summary>
internal readonly record struct CatalogIdentifier(Guid Value)
{
    /// <summary>The lowercase hyphenated form, which catalog ordering compares ordinally.</summary>
    public override string ToString() => Value.ToString("D", CultureInfo.InvariantCulture);
}

/// <summary>The outcome of binding a search query string.</summary>
/// <param name="Request">The bound request; <c>null</c> when the search text is over the bound.</param>
internal sealed record CatalogSearchBinding(CatalogSearchRequest? Request)
{
    public bool QueryTooLong => Request is null;
}

/// <summary>
/// Binds catalog query strings and identifiers on the target (public-api
/// <c>MTG Catalog Search Contract</c> and <c>MTG Catalog Detail and Print Contracts</c>).
/// Binding reads the raw query string in order, so the bracket form (<c>sets[]=a</c>) and
/// plain repeated keys (<c>sets=a</c>) bind to one ordered array; a repeated scalar key
/// keeps its last value, as Plug did; every other key is ignored. Binding never fails
/// except for overlong search text, and the endpoints report that only after the scope
/// and readiness checks.
/// </summary>
internal static class CatalogParameterBinder
{
    public const string QueryKey = "q";
    public const string PageKey = "page";
    public const string SetsKey = "sets";
    public const string RaritiesKey = "rarities";
    public const string ColorsKey = "colors";
    public const string TypesKey = "types";

    /// <summary>The array keys in document order.</summary>
    public static IReadOnlyList<string> ArrayKeys { get; } = [SetsKey, RaritiesKey, ColorsKey, TypesKey];

    private const int UuidLength = 36;

    public static CatalogSearchBinding BindSearch(QueryString queryString)
    {
        string? rawQuery = null;
        string? rawPage = null;
        var sets = new List<string>();
        var rarities = new List<string>();
        var colors = new List<string>();
        var types = new List<string>();

        foreach (var pair in new QueryStringEnumerable(queryString.Value))
        {
            var name = pair.DecodeName().Span;
            switch (name)
            {
                case QueryKey:
                    rawQuery = pair.DecodeValue().ToString();
                    continue;
                case PageKey:
                    rawPage = pair.DecodeValue().ToString();
                    continue;
            }

            var list = ArrayKey(name) switch
            {
                SetsKey => sets,
                RaritiesKey => rarities,
                ColorsKey => colors,
                TypesKey => types,
                _ => null
            };
            list?.Add(pair.DecodeValue().ToString());
        }

        var query = rawQuery is null ? null : UnicodeWhitespace.Trim(rawQuery);
        if (query is not null && CountCodePoints(query) > CatalogSearchRequest.MaximumQueryCodePoints)
        {
            return new CatalogSearchBinding(null);
        }

        return new CatalogSearchBinding(new CatalogSearchRequest(
            query is null or "" or "*" ? null : query,
            BindPage(rawPage),
            Normalize(sets, upperCase: true),
            Normalize(rarities, upperCase: false),
            Normalize(colors, upperCase: true),
            Normalize(types, upperCase: false)));
    }

    /// <summary>
    /// Only digits with a value from 1 to 2,147,483,647 select a page; anything else,
    /// including a sign, whitespace, or a partly numeric value such as <c>2junk</c>, selects 1.
    /// </summary>
    public static int BindPage(string? value)
    {
        return value is not null &&
               value.Length > 0 &&
               value.All(char.IsAsciiDigit) &&
               int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var page) &&
               page >= 1
            ? page
            : 1;
    }

    /// <returns>The identifier, or <c>null</c> when <paramref name="value"/> is malformed.</returns>
    public static CatalogIdentifier? BindIdentifier(string? value)
    {
        return value is { Length: UuidLength } &&
               Guid.TryParseExact(value, "D", out var id)
            ? new CatalogIdentifier(id)
            : null;
    }

    /// <summary>Unicode code points, not UTF-16 units: an astral character counts once.</summary>
    public static int CountCodePoints(string value)
    {
        ArgumentNullException.ThrowIfNull(value);

        var count = 0;
        foreach (var _ in value.EnumerateRunes())
        {
            count++;
        }

        return count;
    }

    private static string? ArrayKey(ReadOnlySpan<char> name)
    {
        var bare = name.EndsWith("[]", StringComparison.Ordinal) ? name[..^2] : name;
        foreach (var key in ArrayKeys)
        {
            if (bare.SequenceEqual(key))
            {
                return key;
            }
        }

        return null;
    }

    private static string[] Normalize(List<string> values, bool upperCase)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var normalized = new List<string>(values.Count);
        foreach (var value in values)
        {
            var trimmed = UnicodeWhitespace.Trim(value);
            if (trimmed.Length == 0)
            {
                continue;
            }

            var cased = upperCase
                ? CatalogText.Upcase(trimmed)
                : CatalogText.Downcase(trimmed);
            if (seen.Add(cased))
            {
                normalized.Add(cased);
            }
        }

        return [.. normalized];
    }
}
