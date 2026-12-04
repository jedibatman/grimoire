using System.Text;
using Grimoire.Server.Features.Catalog.Internal.Rules;
using Npgsql;
using NpgsqlTypes;

namespace Grimoire.Server.Features.Catalog.Internal.Persistence;

/// <summary>
/// One search after normalization, with every value PostgreSQL text can hold.
/// </summary>
/// <param name="Query">The lowercased search text; <c>null</c> browses.</param>
/// <param name="Tokens">The query tokens; empty when browsing.</param>
/// <param name="Sets">Upper-cased set codes, any of which a print must have.</param>
/// <param name="Rarities">Lower-cased rarities, any of which the same print must have.</param>
/// <param name="Colors">Upper-cased colors, all of which the identity must hold.</param>
/// <param name="Types">Lower-cased type fragments, any of which the type line must contain.</param>
/// <param name="Keywords">
/// Exact stored keyword spellings, any of which the Oracle keyword list must hold; empty means no
/// keyword filter. Keyword equality is applied before, in .NET, so SQL compares exactly.
/// </param>
internal sealed record CatalogSearchCriteria(
    string? Query,
    IReadOnlyList<string> Tokens,
    IReadOnlyList<string> Sets,
    IReadOnlyList<string> Rarities,
    IReadOnlyList<string> Colors,
    IReadOnlyList<string> Types,
    IReadOnlyList<string> Keywords)
{
    /// <summary>Set or rarity filters make the matching print the displayed one.</summary>
    public bool PrintFiltersActive => Sets.Count > 0 || Rarities.Count > 0;
}

/// <summary>A parameterized SELECT and the fresh parameters it references by name.</summary>
internal sealed record CatalogSqlCommand(string Sql, IReadOnlyList<NpgsqlParameter> Parameters);

/// <summary>
/// The catalog search SQL, with its predicate, filter, and order builders.
/// </summary>
/// <remarks>
/// <para>
/// Every statement is one SELECT with no <c>WITH</c> and no <c>INTO</c>, so the
/// <c>ReadOnlyCommandInterceptor</c> admits it. Optional predicates are constant
/// fragments; every value is a parameter. The three extension functions are
/// schema-qualified (<c>public.similarity</c>, <c>public.word_similarity</c>,
/// <c>public.levenshtein_less_equal</c>), so the reader's <c>search_path</c> does not
/// matter.
/// </para>
/// <para>
/// The similarity thresholds are <c>real</c>, because they are compared with the
/// <c>real</c> similarity scores, and the counts are <c>integer</c>.
/// </para>
/// <para>
/// With no query tokens (such as <c>%</c> or <c>the</c>), the three token-count sort keys
/// are left out: a constant sort key orders nothing, and a literal <c>0</c> would be read
/// as a select-list position and refused with <c>42P10</c>.
/// </para>
/// <para>
/// Substring patterns escape <c>%</c>, <c>_</c>, and <c>\</c>, and every order ends with
/// the concept <c>id</c>, so the order is total.
/// </para>
/// </remarks>
internal static class CatalogSearchSql
{
    private const string From = "FROM public.catalog_oracle_cards AS c";

    private const string BaseWhere = """
        c.game = 'mtg'
          AND c.provider = 'scryfall'
          AND c.search_text <> ''
          AND coalesce(c.payload ->> 'layout', '') <> 'art_series'
          AND coalesce(c.payload ->> 'set_type', '') NOT IN ('art_series', 'memorabilia')
        """;

    /// <summary>
    /// The catalog's distinct stored keyword spellings, with the base filter's game and provider
    /// scope (add-mechanic-glossary design Decision 10).
    /// </summary>
    internal const string KeywordSpellingsSql = """
        SELECT DISTINCT jsonb_array_elements_text(c.payload -> 'keywords') AS "Value"
        FROM public.catalog_oracle_cards AS c
        WHERE c.game = 'mtg'
          AND c.provider = 'scryfall'
        """;

    private const string EditDistance =
        "CASE WHEN char_length(query_token) <= 4 THEN 1 ELSE 2 END";

    /// <summary>The number of matching concepts.</summary>
    public static CatalogSqlCommand Count(CatalogSearchCriteria criteria)
    {
        ArgumentNullException.ThrowIfNull(criteria);

        var parameters = new ParameterSet();
        var sql = $"""
            SELECT count(c.id) AS "Value"
            {From}
            WHERE {Where(criteria, parameters)}
            """;
        return new CatalogSqlCommand(sql, parameters.Values);
    }

    /// <summary>
    /// One page of matching concept identifiers in catalog order: search ranking first
    /// when there is a query, then the browse order, then the concept <c>id</c>.
    /// </summary>
    /// <param name="today">The current UTC date, compared as ISO text with the payload's <c>released_at</c>.</param>
    public static CatalogSqlCommand Page(CatalogSearchCriteria criteria, DateOnly today, long offset, int limit)
    {
        ArgumentNullException.ThrowIfNull(criteria);
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);

        var parameters = new ParameterSet();
        var where = Where(criteria, parameters);
        var order = new List<string>();
        if (criteria.Query is not null)
        {
            order.AddRange(SearchOrder(criteria, parameters));
        }

        order.AddRange(BrowseOrder(today, parameters));
        order.Add("c.id ASC");

        var limitParameter = parameters.Add("limit", NpgsqlDbType.Integer, limit);
        var offsetParameter = parameters.Add("offset", NpgsqlDbType.Bigint, offset);
        var sql = $"""
            SELECT c.id AS "Value"
            {From}
            WHERE {where}
            ORDER BY {string.Join(",\n  ", order)}
            LIMIT {limitParameter} OFFSET {offsetParameter}
            """;
        return new CatalogSqlCommand(sql, parameters.Values);
    }

    /// <summary>
    /// Every browsable concept in browse order with its stored keyword texts, for the keyword
    /// browse index (speed-up-mechanic-glossary design Decision 1): the page query's base filter
    /// and browse order, so PostgreSQL still decides the order, collation included. Each keyword
    /// text is produced by <c>jsonb_array_elements_text</c>, as the keyword filter produces it; a
    /// JSON <c>null</c> element is a SQL null.
    /// </summary>
    /// <param name="today">The current UTC date, as <see cref="Page"/> takes it.</param>
    public static CatalogSqlCommand KeywordBrowseIndex(DateOnly today)
    {
        var parameters = new ParameterSet();
        var order = new List<string>(BrowseOrder(today, parameters)) { "c.id ASC" };
        var sql = $"""
            SELECT c.id AS "Id", ARRAY(SELECT jsonb_array_elements_text(c.payload -> 'keywords')) AS "Keywords"
            {From}
            WHERE {BaseWhere}
            ORDER BY {string.Join(",\n  ", order)}
            """;
        return new CatalogSqlCommand(sql, parameters.Values);
    }

    private static string Where(CatalogSearchCriteria criteria, ParameterSet parameters)
    {
        var where = new StringBuilder(BaseWhere);
        if (criteria.Query is not null)
        {
            where.Append("\n  AND (").Append(SearchPredicate(criteria, parameters)).Append(')');
        }

        if (criteria.PrintFiltersActive)
        {
            where.Append("\n  AND c.id IN (SELECT DISTINCT p.oracle_card_id FROM public.catalog_prints AS p")
                .Append(" WHERE p.game = 'mtg' AND p.provider = 'scryfall'");
            if (criteria.Sets.Count > 0)
            {
                where.Append(" AND p.set_code = ANY(")
                    .Append(parameters.Add("sets", NpgsqlDbType.Array | NpgsqlDbType.Text, criteria.Sets.ToArray()))
                    .Append(')');
            }

            if (criteria.Rarities.Count > 0)
            {
                where.Append(" AND p.rarity = ANY(")
                    .Append(parameters.Add("rarities", NpgsqlDbType.Array | NpgsqlDbType.Text, criteria.Rarities.ToArray()))
                    .Append(')');
            }

            where.Append(')');
        }

        if (criteria.Colors.Count > 0)
        {
            where.Append("\n  AND ").Append(ColorPredicate(criteria.Colors, parameters));
        }

        if (criteria.Types.Count > 0)
        {
            var typePredicates = criteria.Types.Select((type, index) =>
                "lower(COALESCE(c.payload ->> 'type_line', '')) LIKE " +
                parameters.Add($"type{index}", NpgsqlDbType.Text, CatalogSearchProductRule.ContainsPattern(type)) +
                " ESCAPE '\\'");
            where.Append("\n  AND (").Append(string.Join(" OR ", typePredicates)).Append(')');
        }

        if (criteria.Keywords.Count > 0)
        {
            var spellings = parameters.Add("keyword_spellings", NpgsqlDbType.Array | NpgsqlDbType.Text, criteria.Keywords.ToArray());
            where.Append("\n  AND EXISTS (SELECT 1 FROM jsonb_array_elements_text(c.payload -> 'keywords') AS k(value)")
                .Append(" WHERE k.value = ANY(").Append(spellings).Append("))");
        }

        return where.ToString();
    }

    private static string SearchPredicate(CatalogSearchCriteria criteria, ParameterSet parameters)
    {
        var pattern = parameters.Add("pattern", NpgsqlDbType.Text, CatalogSearchProductRule.ContainsPattern(criteria.Query!));
        var coverage = criteria.Tokens.Count == 0
            ? "false"
            : $"({CoverageCount(Tokens(criteria, parameters))}) >= {RequiredMatches(criteria, parameters)}";

        return $"""
            c.name ILIKE {pattern} ESCAPE '\'
                OR EXISTS (SELECT 1 FROM unnest(c.face_names) AS face_name WHERE lower(face_name) LIKE {pattern} ESCAPE '\')
                OR {coverage}
            """;
    }

    private static string ColorPredicate(IReadOnlyList<string> colors, ParameterSet parameters)
    {
        if (colors is ["C"])
        {
            return "jsonb_array_length(COALESCE(c.payload -> 'color_identity', '[]'::jsonb)) = 0";
        }

        if (colors.Contains("C", StringComparer.Ordinal))
        {
            return "false";
        }

        var colorParameter = parameters.Add("colors", NpgsqlDbType.Array | NpgsqlDbType.Text, colors.ToArray());
        return $"jsonb_exists_all(COALESCE((c.payload -> 'color_identity'), '[]'::jsonb), {colorParameter})";
    }

    private static List<string> SearchOrder(CatalogSearchCriteria criteria, ParameterSet parameters)
    {
        var query = parameters.Add("query", NpgsqlDbType.Text, criteria.Query!);
        var tokens = Tokens(criteria, parameters);
        var tokenCount = parameters.Add("token_count", NpgsqlDbType.Integer, criteria.Tokens.Count);
        var required = RequiredMatches(criteria, parameters);
        var strong = parameters.Add("strong_threshold", NpgsqlDbType.Real, CatalogSearchProductRule.StrongSimilarityThreshold);
        var weak = parameters.Add("weak_threshold", NpgsqlDbType.Real, CatalogSearchProductRule.WeakSimilarityThreshold);
        var hasTokens = criteria.Tokens.Count > 0;

        var rank = $"""
            CASE
                WHEN lower(c.name) = {query} THEN 0
                WHEN EXISTS (SELECT 1 FROM unnest(c.face_names) AS face_name WHERE lower(face_name) = {query}) THEN 1
                WHEN {tokenCount} > 0 AND ({NameTokenCount(tokens)}) >= {required} THEN 2
                WHEN {tokenCount} > 0 AND ({FaceTokenCount(tokens)}) >= {required} THEN 3
                WHEN {tokenCount} > 0 AND ({CoverageCount(tokens)}) >= {required} THEN 4
                WHEN {StrongScore(query)} >= {strong} THEN 5
                WHEN {WeakScore(query)} >= {weak} THEN 6
                ELSE 7
            END ASC
            """;

        var order = new List<string> { rank };
        if (hasTokens)
        {
            order.Add($"({NameTokenCount(tokens)}) DESC");
            order.Add($"({FaceTokenCount(tokens)}) DESC");
            order.Add($"({CoverageCount(tokens)}) DESC");
        }

        order.AddRange(
        [
            $"{StrongScore(query)} DESC",
            $"{WeakScore(query)} DESC",
            "c.standard_family_print_count DESC",
            "c.print_count DESC",
            "c.name ASC"
        ]);
        return order;
    }

    private static IEnumerable<string> BrowseOrder(DateOnly today, ParameterSet parameters)
    {
        var todayParameter = parameters.Add("today", NpgsqlDbType.Text, today.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));

        return
        [
            $"CASE WHEN COALESCE(NULLIF(c.payload ->> 'released_at', ''), '9999-12-31') <= {todayParameter} THEN 0 ELSE 1 END ASC",
            "COALESCE(NULLIF(c.payload ->> 'released_at', ''), '0001-01-01') DESC",
            "c.name ASC"
        ];
    }

    private static string Tokens(CatalogSearchCriteria criteria, ParameterSet parameters)
    {
        return parameters.Add("tokens", NpgsqlDbType.Array | NpgsqlDbType.Text, criteria.Tokens.ToArray());
    }

    private static string RequiredMatches(CatalogSearchCriteria criteria, ParameterSet parameters)
    {
        return parameters.Add(
            "required_matches",
            NpgsqlDbType.Integer,
            CatalogSearchProductRule.RequiredTokenMatches(criteria.Tokens.Count));
    }

    // A name token matches a query token exactly, by prefix, or within the edit distance
    // when both start with the same letter.
    private static string TokenMatches(string token)
    {
        return $"""
            {token} <> ''
                AND (
                    {token} = query_token
                    OR {token} LIKE query_token || '%'
                    OR (
                        left({token}, 1) = left(query_token, 1)
                        AND public.levenshtein_less_equal({token}, query_token, {EditDistance}) <= {EditDistance}
                    )
                )
            """;
    }

    private static string NameTokenExists()
    {
        return $"""
            EXISTS (
                SELECT 1
                FROM regexp_split_to_table(lower(c.name), '[^a-z0-9]+') AS name_token
                WHERE {TokenMatches("name_token")}
            )
            """;
    }

    private static string SearchTokenExists()
    {
        return $"""
            EXISTS (
                SELECT 1
                FROM regexp_split_to_table(lower(c.search_text), '[^a-z0-9]+') AS search_token
                WHERE {TokenMatches("search_token")}
            )
            """;
    }

    private static string FaceTokenExists()
    {
        return $"""
            EXISTS (
                SELECT 1
                FROM unnest(c.face_names) AS face_name,
                     regexp_split_to_table(lower(face_name), '[^a-z0-9]+') AS face_token
                WHERE {TokenMatches("face_token")}
            )
            """;
    }

    private static string NameTokenCount(string tokens)
    {
        return $"SELECT count(*)::int FROM unnest({tokens}) AS query_token WHERE {NameTokenExists()}";
    }

    private static string FaceTokenCount(string tokens)
    {
        return $"SELECT count(*)::int FROM unnest({tokens}) AS query_token WHERE {FaceTokenExists()}";
    }

    private static string CoverageCount(string tokens)
    {
        return $"SELECT count(*)::int FROM unnest({tokens}) AS query_token WHERE {SearchTokenExists()} OR {FaceTokenExists()}";
    }

    private static string StrongScore(string query)
    {
        return $"""
            GREATEST(
                public.similarity(lower(c.name), {query}),
                public.word_similarity(lower(c.name), {query}),
                COALESCE(
                    (
                        SELECT MAX(GREATEST(
                            public.similarity(lower(face_name), {query}),
                            public.word_similarity(lower(face_name), {query})))
                        FROM unnest(c.face_names) AS face_name
                    ),
                    0
                )
            )
            """;
    }

    private static string WeakScore(string query)
    {
        return $"""
            GREATEST(
                public.similarity(lower(c.name), {query}),
                public.word_similarity(c.search_text, {query}),
                COALESCE(
                    (
                        SELECT MAX(public.word_similarity(lower(face_name), {query}))
                        FROM unnest(c.face_names) AS face_name
                    ),
                    0
                )
            )
            """;
    }

    /// <summary>
    /// Named parameters, each added once and referenced as often as needed. A command gets
    /// fresh parameter objects, because Npgsql binds a parameter to one command.
    /// </summary>
    private sealed class ParameterSet
    {
        private readonly Dictionary<string, NpgsqlParameter> _parameters = new(StringComparer.Ordinal);

        public IReadOnlyList<NpgsqlParameter> Values => [.. _parameters.Values];

        public string Add(string name, NpgsqlDbType type, object value)
        {
            if (!_parameters.ContainsKey(name))
            {
                _parameters[name] = new NpgsqlParameter(name, type) { Value = value };
            }

            return "@" + name;
        }
    }
}
