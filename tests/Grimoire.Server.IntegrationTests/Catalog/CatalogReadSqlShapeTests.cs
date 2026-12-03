using System.Text.RegularExpressions;
using Grimoire.Server.Features.Catalog.Internal.Persistence;
using Grimoire.Server.Features.Catalog.Internal.Reading;
using Grimoire.Server.Features.Catalog.Internal.Rules;
using Grimoire.Server.Infrastructure.Persistence;
using NpgsqlTypes;

namespace Grimoire.Server.IntegrationTests.Catalog;

/// <summary>
/// Every raw query shape the catalog read service can send passes the production
/// read-only policy, references only parameters it binds, and calls extensions by schema.
/// Pure unit tests over the generated SQL; the PostgreSQL tests run the same shapes.
/// </summary>
public sealed partial class CatalogReadSqlShapeTests
{
    private static readonly DateOnly Today = new(2026, 11, 17);

    private static readonly string?[] Queries = [null, "lightning bolt", "%", "the", "ΟΔΥΣΣΕΥΣ"];

    private static readonly string[][] Colors = [[], ["C"], ["C", "R"], ["U", "R"]];

    public static TheoryData<int> ShapeIndexes()
    {
        var data = new TheoryData<int>();
        for (var index = 0; index < AllCriteria().Count; index++)
        {
            data.Add(index);
        }

        return data;
    }

    private static List<CatalogSearchCriteria> AllCriteria()
    {
        var criteria = new List<CatalogSearchCriteria>();
        foreach (var query in Queries)
        {
            var normalized = CatalogSearchProductRule.NormalizeQuery(query);
            var tokens = normalized is null ? [] : CatalogSearchProductRule.Tokens(normalized);
            foreach (var sets in new[] { Array.Empty<string>(), ["LDG", "SOI"] })
            {
                foreach (var rarities in new[] { Array.Empty<string>(), ["rare"] })
                {
                    foreach (var colors in Colors)
                    {
                        foreach (var types in new[] { Array.Empty<string>(), ["elf", "100%_\\"] })
                        {
                            foreach (var keywords in new[] { Array.Empty<string>(), ["Flying", "Skjærstep"] })
                            {
                                criteria.Add(new CatalogSearchCriteria(normalized, tokens, sets, rarities, colors, types, keywords));
                            }
                        }
                    }
                }
            }
        }

        return criteria;
    }

    [Theory]
    [MemberData(nameof(ShapeIndexes))]
    public void EveryCountAndPageShapeIsAReadThatBindsItsParameters(int index)
    {
        var criteria = AllCriteria()[index];

        foreach (var command in new[]
                 {
                     CatalogSearchSql.Count(criteria),
                     CatalogSearchSql.Page(criteria, Today, 0, 20),
                     CatalogSearchSql.Page(criteria, Today, 42_949_672_960L, 20)
                 })
        {
            Assert.True(ReadOnlyCommandPolicy.IsRead(command.Sql), command.Sql);
            Assert.StartsWith("SELECT ", command.Sql, StringComparison.Ordinal);
            Assert.DoesNotContain(';', command.Sql);
            Assert.DoesNotMatch(@"(?i)\bWITH\b", command.Sql);
            Assert.DoesNotMatch(@"(?i)\bINTO\b", command.Sql);

            var referenced = ParameterReference().Matches(command.Sql).Select(static match => match.Groups[1].Value).ToHashSet();
            var bound = command.Parameters.Select(static parameter => parameter.ParameterName).ToHashSet();
            Assert.Equal(referenced.Order(), bound.Order());

            // Extensions are always called by schema, so a hostile search_path cannot redirect them.
            Assert.DoesNotMatch(@"(?<![.\w])(similarity|word_similarity|levenshtein_less_equal)\s*\(", command.Sql);
        }
    }

    [Fact]
    public void ATextSearchCallsSchemaQualifiedExtensionsWithRealThresholds()
    {
        var criteria = new CatalogSearchCriteria("lightning bolt", ["lightning", "bolt"], [], [], [], [], []);

        var page = CatalogSearchSql.Page(criteria, Today, 0, 20);

        Assert.Contains("public.similarity(", page.Sql, StringComparison.Ordinal);
        Assert.Contains("public.word_similarity(", page.Sql, StringComparison.Ordinal);
        Assert.Contains("public.levenshtein_less_equal(", page.Sql, StringComparison.Ordinal);
        Assert.Contains("ESCAPE '\\'", page.Sql, StringComparison.Ordinal);
        Assert.Equal(NpgsqlDbType.Real, page.Parameters.Single(static p => p.ParameterName == "strong_threshold").NpgsqlDbType);
        Assert.Equal(0.72f, page.Parameters.Single(static p => p.ParameterName == "strong_threshold").Value);
        Assert.Equal(NpgsqlDbType.Real, page.Parameters.Single(static p => p.ParameterName == "weak_threshold").NpgsqlDbType);
        Assert.Equal(0.6f, page.Parameters.Single(static p => p.ParameterName == "weak_threshold").Value);
        Assert.Equal("%lightning bolt%", page.Parameters.Single(static p => p.ParameterName == "pattern").Value);
        Assert.Equal(2, page.Parameters.Single(static p => p.ParameterName == "required_matches").Value);
    }

    [Fact]
    public void EveryOrderingEndsWithTheConceptId()
    {
        // Equal keys break by id, so pages are deterministic.
        foreach (var criteria in AllCriteria())
        {
            var sql = CatalogSearchSql.Page(criteria, Today, 0, 20).Sql;
            Assert.Matches(@"c\.id ASC\s+LIMIT @limit OFFSET @offset$", sql.TrimEnd());
        }
    }

    [Fact]
    public void ATokenlessSearchOrdersByNoConstantKey()
    {
        // Ordering by a literal 0 for the token counts would make PostgreSQL reject it (42P10).
        var criteria = new CatalogSearchCriteria("%", [], [], [], [], [], []);

        var sql = CatalogSearchSql.Page(criteria, Today, 0, 20).Sql;

        Assert.DoesNotMatch(@"(?m)(ORDER BY|,)\s*\d+\s+(ASC|DESC)", sql);
    }

    [Fact]
    public void WildcardsInSearchAndTypeValuesAreEscaped()
    {
        var criteria = new CatalogSearchCriteria("100%_\\", ["100"], [], [], [], ["under_score"], []);

        var count = CatalogSearchSql.Count(criteria);

        Assert.Equal("%100\\%\\_\\\\%", count.Parameters.Single(static p => p.ParameterName == "pattern").Value);
        Assert.Equal("%under\\_score%", count.Parameters.Single(static p => p.ParameterName == "type0").Value);
    }

    /// <summary>
    /// The keyword filter compares exact stored spellings bound as one text array; no SQL case
    /// mapping decides a keyword match (add-mechanic-glossary design Decision 10).
    /// </summary>
    [Fact]
    public void TheKeywordFilterComparesExactSpellingsInOneArrayParameter()
    {
        var criteria = new CatalogSearchCriteria(null, [], [], [], [], [], ["Flying", "flying"]);

        var count = CatalogSearchSql.Count(criteria);

        Assert.Contains(
            "EXISTS (SELECT 1 FROM jsonb_array_elements_text(c.payload -> 'keywords') AS k(value) WHERE k.value = ANY(@keyword_spellings))",
            count.Sql,
            StringComparison.Ordinal);
        Assert.DoesNotMatch(@"(?i)lower\(k\.value\)", count.Sql);
        var spellings = count.Parameters.Single(static p => p.ParameterName == "keyword_spellings");
        Assert.Equal(NpgsqlDbType.Array | NpgsqlDbType.Text, spellings.NpgsqlDbType);
        Assert.Equal(["Flying", "flying"], Assert.IsType<string[]>(spellings.Value));
        Assert.DoesNotContain("keyword_spellings", CatalogSearchSql.Count(criteria with { Keywords = [] }).Sql, StringComparison.Ordinal);
    }

    [Fact]
    public void TheKeywordSpellingQueryIsAScopedRead()
    {
        Assert.True(ReadOnlyCommandPolicy.IsRead(CatalogSearchSql.KeywordSpellingsSql));
        Assert.StartsWith("SELECT DISTINCT jsonb_array_elements_text(c.payload -> 'keywords')", CatalogSearchSql.KeywordSpellingsSql, StringComparison.Ordinal);
        Assert.Contains("c.game = 'mtg'", CatalogSearchSql.KeywordSpellingsSql, StringComparison.Ordinal);
        Assert.Contains("c.provider = 'scryfall'", CatalogSearchSql.KeywordSpellingsSql, StringComparison.Ordinal);
    }

    [Fact]
    public void TheFilterTypeLineQueryIsARead()
    {
        Assert.True(ReadOnlyCommandPolicy.IsRead(CatalogReadService.FilterTypeLinesSql));
        Assert.StartsWith("SELECT ", CatalogReadService.FilterTypeLinesSql, StringComparison.Ordinal);
        Assert.Contains("FROM public.catalog_oracle_cards", CatalogReadService.FilterTypeLinesSql, StringComparison.Ordinal);
    }

    [GeneratedRegex(@"@([a-z_][a-z0-9_]*)")]
    private static partial Regex ParameterReference();
}
