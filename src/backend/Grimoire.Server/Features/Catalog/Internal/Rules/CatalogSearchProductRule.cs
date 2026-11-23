using System.Collections.Frozen;
using System.Globalization;
using System.Text;
using Grimoire.Server.Features.Contracts;

namespace Grimoire.Server.Features.Catalog.Internal.Rules;

/// <summary>
/// Search-text rules ported from Phoenix <c>Grimoire.Catalog</c>
/// (<c>normalize_search/1</c>, <c>query_tokens/1</c>, and
/// <c>required_query_token_matches/1</c>), plus target fix 1 (design Decision 4):
/// substring patterns escape <c>%</c>, <c>_</c>, and <c>\</c>.
/// </summary>
internal sealed class CatalogSearchProductRule : IProductRule
{
    /// <summary>Phoenix's <c>@strong_query_similarity_threshold</c>, sent as <c>real</c>.</summary>
    public const float StrongSimilarityThreshold = 0.72f;

    /// <summary>Phoenix's <c>@weak_query_similarity_threshold</c>, sent as <c>real</c>.</summary>
    public const float WeakSimilarityThreshold = 0.6f;

    /// <summary>The escape character of every substring pattern.</summary>
    public const char LikeEscape = '\\';

    /// <summary>Phoenix's <c>@search_stop_words</c>.</summary>
    public static FrozenSet<string> StopWords { get; } =
        new[] { "a", "an", "and", "for", "from", "in", "of", "on", "or", "the", "to", "with" }
            .ToFrozenSet(StringComparer.Ordinal);

    /// <summary>
    /// The search text as Phoenix compares it: trimmed and lowercased with
    /// <see cref="CatalogText.Downcase"/>. <c>null</c>, blank, and <c>*</c> browse.
    /// </summary>
    public static string? NormalizeQuery(string? query)
    {
        if (query is null)
        {
            return null;
        }

        var normalized = CatalogText.Downcase(UnicodeWhitespace.Trim(query));
        return normalized is "" or "*" ? null : normalized;
    }

    /// <summary>
    /// Query tokens: the runs of Unicode letters and numbers (PCRE <c>[[:alnum:]]</c> in
    /// Unicode mode, so every <c>L</c> and <c>N</c> category), lowercased, without stop
    /// words, deduplicated keeping first occurrence. The SQL side splits names on
    /// <c>[^a-z0-9]+</c> instead, so accented names tokenize differently on each side,
    /// exactly as in Phoenix.
    /// </summary>
    public static IReadOnlyList<string> Tokens(string query)
    {
        ArgumentNullException.ThrowIfNull(query);

        var tokens = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var runStart = -1;
        var index = 0;
        while (index <= query.Length)
        {
            var isAlphanumeric = false;
            var width = 1;
            if (index < query.Length)
            {
                Rune.DecodeFromUtf16(query.AsSpan(index), out var rune, out width);
                isAlphanumeric = IsAlphanumeric(rune);
            }

            if (isAlphanumeric && runStart < 0)
            {
                runStart = index;
            }
            else if (!isAlphanumeric && runStart >= 0)
            {
                var token = CatalogText.Downcase(query[runStart..index]);
                runStart = -1;
                if (token.Length > 0 && !StopWords.Contains(token) && seen.Add(token))
                {
                    tokens.Add(token);
                }
            }

            index += width;
        }

        return tokens;
    }

    /// <summary>
    /// The token coverage a name needs: every token for two or fewer, otherwise the
    /// larger of n − 1 and 2. No tokens needs nothing, and the coverage predicate is then
    /// false.
    /// </summary>
    public static int RequiredTokenMatches(int tokenCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(tokenCount);

        return tokenCount switch
        {
            0 => 0,
            <= 2 => tokenCount,
            _ => Math.Max(tokenCount - 1, 2)
        };
    }

    /// <summary>
    /// <c>%value%</c> with <c>%</c>, <c>_</c>, and <c>\</c> escaped by <see cref="LikeEscape"/>,
    /// so the pattern matches only a contiguous substring (target fix 1). Phoenix
    /// interpolated the value unescaped.
    /// </summary>
    public static string ContainsPattern(string value)
    {
        ArgumentNullException.ThrowIfNull(value);

        var builder = new StringBuilder(value.Length + 2);
        builder.Append('%');
        foreach (var character in value)
        {
            if (character is '%' or '_' or LikeEscape)
            {
                builder.Append(LikeEscape);
            }

            builder.Append(character);
        }

        builder.Append('%');
        return builder.ToString();
    }

    /// <summary>
    /// True when PostgreSQL text can hold <paramref name="value"/>. Text never holds
    /// U+0000 or an unpaired surrogate, so a value containing one can never equal or occur
    /// in stored catalog text. The read service treats such a value as matching nothing,
    /// rather than sending it and failing with SQLSTATE <c>22021</c>.
    /// </summary>
    public static bool IsStorable(string value)
    {
        ArgumentNullException.ThrowIfNull(value);

        for (var index = 0; index < value.Length; index++)
        {
            var character = value[index];
            if (character == '\0')
            {
                return false;
            }

            if (char.IsHighSurrogate(character))
            {
                if (index + 1 >= value.Length || !char.IsLowSurrogate(value[index + 1]))
                {
                    return false;
                }

                index++;
            }
            else if (char.IsLowSurrogate(character))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsAlphanumeric(Rune rune)
    {
        return Rune.GetUnicodeCategory(rune) switch
        {
            UnicodeCategory.UppercaseLetter or
            UnicodeCategory.LowercaseLetter or
            UnicodeCategory.TitlecaseLetter or
            UnicodeCategory.ModifierLetter or
            UnicodeCategory.OtherLetter or
            UnicodeCategory.DecimalDigitNumber or
            UnicodeCategory.LetterNumber or
            UnicodeCategory.OtherNumber => true,
            _ => false
        };
    }
}
