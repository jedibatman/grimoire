using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Grimoire.GameRules.Snapshots;
using Grimoire.GameRules.Tests.Architecture;
using Grimoire.GameRules.Tests.Compilation.Seed;

namespace Grimoire.GameRules.Tests.Compilation;

/// <summary>
/// The Oracle cards the browser playtest servers' catalog holds (design Decision 18): every
/// <c>catalog_oracle_cards</c> row with game <c>mtg</c> and provider <c>scryfall</c> that the three
/// fixture files insert, read from the SQL text with no database. Each row's payload is a string
/// literal under standard-conforming strings, so only doubled single quotes are undone, and it is
/// mapped by the seed reader's mapping (<see cref="CatalogSeedReader.Facts"/>). The server
/// integration tests load the same files into a database and check that the Catalog read contract
/// serves the same cards with the same facts.
/// </summary>
internal static partial class BrowserFixtureFacts
{
    private const string Game = "mtg";
    private const string Provider = "scryfall";

    private static readonly Lazy<ImmutableArray<CatalogCardFacts>> Loaded = new(Load);

    /// <summary>The directory the browser playtest servers read as their seed directory; it holds only the support manifest.</summary>
    public static string FixtureDirectory => Path.Combine(RepositoryPaths.Root, "tests", "Fixtures", "playtest", "e2e-seed");

    /// <summary>The files that put catalog rows on the browser playtest servers, in the harness's load order.</summary>
    public static ImmutableArray<string> CatalogFiles =>
    [
        Path.Combine(RepositoryPaths.Root, "tests", "Fixtures", "catalog", "catalog.v1.data.sql"),
        Path.Combine(RepositoryPaths.Root, "tests", "Fixtures", "decks", "deck-catalog.supplement.sql"),
        Path.Combine(RepositoryPaths.Root, "tests", "Fixtures", "playtest", "playtest-decks.supplement.sql"),
    ];

    /// <summary>The other fixtures the harness loads on those servers, which must insert no catalog rows.</summary>
    public static ImmutableArray<string> NonCatalogFiles =>
    [
        Path.Combine(RepositoryPaths.Root, "tests", "Fixtures", "collection", "collection.v1.data.sql"),
        Path.Combine(RepositoryPaths.Root, "tests", "Fixtures", "analytics", "analytics.data.sql"),
    ];

    /// <summary>Every served Oracle card's facts, in load order.</summary>
    public static ImmutableArray<CatalogCardFacts> Cards => Loaded.Value;

    /// <summary>The lowercase hex SHA-256 of the three catalog files concatenated in load order.</summary>
    public static string CardsSha256
    {
        get
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            foreach (var path in CatalogFiles)
            {
                hash.AppendData(File.ReadAllBytes(path));
            }

            return Convert.ToHexStringLower(hash.GetHashAndReset());
        }
    }

    /// <summary>One <c>catalog_oracle_cards</c> row's identity and stored payload, as the SQL inserts it.</summary>
    internal sealed record OracleCardRow(string Id, string Game, string Provider, string Payload);

    /// <summary>
    /// Every row a <c>VALUES</c> list inserts into <c>catalog_oracle_cards</c> or the catalog fixture's
    /// temporary copy of it, which the fixture copies across whole.
    /// </summary>
    public static ImmutableArray<OracleCardRow> OracleCardRows(string sql)
    {
        ArgumentNullException.ThrowIfNull(sql);
        var rows = ImmutableArray.CreateBuilder<OracleCardRow>();
        foreach (Match insert in OracleCardInsert().Matches(sql))
        {
            var columns = insert.Groups["columns"].Value.Split(',').Select(static column => column.Trim()).ToImmutableArray();
            var index = insert.Index + insert.Length;
            while (true)
            {
                index = SkipSeparators(sql, index);
                if (sql[index] == ';')
                {
                    break;
                }

                if (sql[index] != '(')
                {
                    throw new InvalidDataException($"Expected a row tuple at offset {index}.");
                }

                (var values, index) = Tuple(sql, index + 1);
                if (values.Length != columns.Length)
                {
                    throw new InvalidDataException($"A catalog_oracle_cards row at offset {index} has {values.Length} values for {columns.Length} columns.");
                }

                string Literal(string column) => values[columns.IndexOf(column)] is { Length: > 0 } literals
                    ? literals[0]
                    : throw new InvalidDataException($"A catalog_oracle_cards row has no string literal for {column}.");

                rows.Add(new OracleCardRow(Literal("id"), Literal("game"), Literal("provider"), Literal("payload")));
            }
        }

        return rows.ToImmutable();
    }

    private static ImmutableArray<CatalogCardFacts> Load()
    {
        foreach (var path in NonCatalogFiles)
        {
            if (File.ReadAllText(path).Contains("catalog_oracle_cards", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"{Path.GetFileName(path)} names catalog_oracle_cards; the browser fixture manifest must read its catalog rows too.");
            }
        }

        var cards = ImmutableArray.CreateBuilder<CatalogCardFacts>();
        foreach (var path in CatalogFiles)
        {
            foreach (var row in OracleCardRows(File.ReadAllText(path)).Where(static row => row is { Game: Game, Provider: Provider }))
            {
                using var payload = JsonDocument.Parse(row.Payload);
                var facts = CatalogSeedReader.Facts(payload.RootElement);
                if (!string.Equals(facts.OracleCardId, row.Id, StringComparison.Ordinal))
                {
                    throw new InvalidDataException($"The payload of catalog_oracle_cards row {row.Id} names Oracle ID {facts.OracleCardId}.");
                }

                cards.Add(facts);
            }
        }

        return cards.ToImmutable();
    }

    private static int SkipSeparators(string sql, int index)
    {
        while (index < sql.Length && (char.IsWhiteSpace(sql[index]) || sql[index] == ','))
        {
            index++;
        }

        return index < sql.Length ? index : throw new InvalidDataException("A VALUES list ends without a semicolon.");
    }

    /// <summary>
    /// One row tuple from just after its opening parenthesis: each top-level value's string
    /// literals, in order, and the offset after the closing parenthesis.
    /// </summary>
    private static (ImmutableArray<ImmutableArray<string>> Values, int Next) Tuple(string sql, int index)
    {
        var values = ImmutableArray.CreateBuilder<ImmutableArray<string>>();
        var literals = ImmutableArray.CreateBuilder<string>();
        var depth = 0;
        while (index < sql.Length)
        {
            var c = sql[index];
            if (c == '\'')
            {
                var literal = new StringBuilder();
                index++;
                while (true)
                {
                    if (index >= sql.Length)
                    {
                        throw new InvalidDataException("A string literal is not closed.");
                    }

                    if (sql[index] == '\'')
                    {
                        if (index + 1 < sql.Length && sql[index + 1] == '\'')
                        {
                            literal.Append('\'');
                            index += 2;
                            continue;
                        }

                        index++;
                        break;
                    }

                    literal.Append(sql[index]);
                    index++;
                }

                literals.Add(literal.ToString());
                continue;
            }

            if (c is '(' or '[')
            {
                depth++;
            }
            else if (c is ')' or ']')
            {
                if (depth == 0)
                {
                    values.Add(literals.ToImmutable());
                    return (values.ToImmutable(), index + 1);
                }

                depth--;
            }
            else if (c == ',' && depth == 0)
            {
                values.Add(literals.ToImmutable());
                literals.Clear();
            }

            index++;
        }

        throw new InvalidDataException("A row tuple is not closed.");
    }

    [GeneratedRegex(@"INSERT\s+INTO\s+(?:public\.catalog_oracle_cards|pg_temp\.fixture_catalog_oracle_cards)\s*\((?<columns>[^)]*)\)\s*VALUES", RegexOptions.CultureInvariant)]
    private static partial Regex OracleCardInsert();
}
