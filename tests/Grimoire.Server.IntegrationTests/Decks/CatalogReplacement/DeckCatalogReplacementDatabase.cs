using System.Text;
using System.Text.Json.Nodes;
using Grimoire.Server.Features.Catalog.Internal.Ingestion;
using Grimoire.Server.IntegrationTests.Catalog.Ingestion;
using Grimoire.Server.IntegrationTests.Persistence;
using Npgsql;
using static Grimoire.Server.IntegrationTests.Catalog.Ingestion.IngestionTestSupport;

namespace Grimoire.Server.IntegrationTests.Decks.CatalogReplacement;

/// <summary>
/// The deck catalog replacement PostgreSQL collection: one fixture container whose database
/// each test resets and migrates before it seeds.
/// </summary>
[CollectionDefinition(Name)]
public sealed class DeckCatalogReplacementPostgreSqlTestGroup : ICollectionFixture<PostgreSqlFixture>
{
    public const string Name = "decks-catalog-replacement-postgresql";
}

/// <summary>
/// A database <c>migrate</c> has given every shape, a seeded catalog of four prints of three
/// Oracle cards, and the baseline deck and banlist rows below, seeded as the migration role.
/// Replacements run through the real catalog import engine with fixture source files.
/// </summary>
/// <remarks>
/// <para>Catalog: Oracle A has prints A1 and A2, Oracle B has print B1, Oracle C has print C1.</para>
/// <para>
/// Deck 1 (owner 1): E1 mainboard A x3 exact A2; E2 sideboard A x1 exact A1; E3 mainboard C x1
/// no print; E4 maybeboard B x2 no print; commander K1 C exact C1 at position 0.
/// </para>
/// <para>
/// Deck 2 (owner 2): E5 mainboard C x4 exact C1; commander K2 A exact A2 at position 0;
/// partner K3 B exact B1 at position 1.
/// </para>
/// <para>
/// One completed Commander banlist snapshot: BE1 banned, resolved to B; BE2 banned, resolved
/// to A; BE3 banned, unresolved with no Oracle card.
/// </para>
/// </remarks>
internal sealed class DeckCatalogReplacementDatabase : IAsyncDisposable
{
    public const string DeckEntries = "public.deck_entries";
    public const string DeckCommanders = "public.deck_commanders";
    public const string BanlistEntries = "public.mtg_banlist_entries";

    public const string EntryUniquenessIndex = "deck_entries_deck_id_section_oracle_card_id_index";

    public static readonly Guid OracleA = Guid.Parse("d0a00000-0000-4000-8000-00000000000a");
    public static readonly Guid OracleB = Guid.Parse("d0b00000-0000-4000-8000-00000000000b");
    public static readonly Guid OracleC = Guid.Parse("d0c00000-0000-4000-8000-00000000000c");

    public static readonly Guid A1 = Guid.Parse("e0a10000-0000-4000-8000-0000000000a1");
    public static readonly Guid A2 = Guid.Parse("e0a20000-0000-4000-8000-0000000000a2");
    public static readonly Guid B1 = Guid.Parse("e0b10000-0000-4000-8000-0000000000b1");
    public static readonly Guid C1 = Guid.Parse("e0c10000-0000-4000-8000-0000000000c1");

    public static readonly Guid Owner1 = Guid.Parse("f1000000-0000-4000-8000-000000000001");
    public static readonly Guid Owner2 = Guid.Parse("f1000000-0000-4000-8000-000000000002");
    public static readonly Guid Deck1 = Guid.Parse("f2000000-0000-4000-8000-000000000001");
    public static readonly Guid Deck2 = Guid.Parse("f2000000-0000-4000-8000-000000000002");

    public static readonly Guid E1 = Guid.Parse("f3000000-0000-4000-8000-000000000001");
    public static readonly Guid E2 = Guid.Parse("f3000000-0000-4000-8000-000000000002");
    public static readonly Guid E3 = Guid.Parse("f3000000-0000-4000-8000-000000000003");
    public static readonly Guid E4 = Guid.Parse("f3000000-0000-4000-8000-000000000004");
    public static readonly Guid E5 = Guid.Parse("f3000000-0000-4000-8000-000000000005");

    /// <summary>The collision partner of E1: Deck 1 mainboard A with no exact print.</summary>
    public static readonly Guid E6 = Guid.Parse("f3000000-0000-4000-8000-000000000006");

    public static readonly Guid K1 = Guid.Parse("f4000000-0000-4000-8000-000000000001");
    public static readonly Guid K2 = Guid.Parse("f4000000-0000-4000-8000-000000000002");
    public static readonly Guid K3 = Guid.Parse("f4000000-0000-4000-8000-000000000003");

    public static readonly Guid Snapshot = Guid.Parse("f5000000-0000-4000-8000-000000000001");
    public static readonly Guid BE1 = Guid.Parse("f6000000-0000-4000-8000-000000000001");
    public static readonly Guid BE2 = Guid.Parse("f6000000-0000-4000-8000-000000000002");
    public static readonly Guid BE3 = Guid.Parse("f6000000-0000-4000-8000-000000000003");

    private static readonly string[] Tables =
    [
        "public.decks",
        DeckEntries,
        DeckCommanders,
        "public.mtg_banlist_snapshots",
        BanlistEntries
    ];

    private DeckCatalogReplacementDatabase(PostgreSqlFixture fixture, CatalogImportDatabase catalog)
    {
        Fixture = fixture;
        Catalog = catalog;
    }

    public PostgreSqlFixture Fixture { get; }

    public CatalogImportDatabase Catalog { get; }

    public static JsonObject PrintA1 => Card(A1.ToString(), OracleA.ToString(), "Sol Ring", "ldg", "1");

    public static JsonObject PrintA2 => Card(A2.ToString(), OracleA.ToString(), "Sol Ring", "ldg", "2");

    public static JsonObject PrintB1 => Card(B1.ToString(), OracleB.ToString(), "Thrasios, Triton Hero", "ldg", "3");

    public static JsonObject PrintC1 => Card(C1.ToString(), OracleC.ToString(), "Tymna the Weaver", "ldg", "4");

    public static async Task<DeckCatalogReplacementDatabase> CreateAsync(PostgreSqlFixture fixture, CancellationToken cancellationToken)
    {
        var catalog = await CatalogImportDatabase.CreateAsync(fixture, cancellationToken);
        try
        {
            catalog.WriteSeedBundle(JsonArray([PrintA1, PrintA2, PrintB1, PrintC1]), SetsBody());
            Assert.Equal(CatalogImportOutcome.Completed, (await catalog.SeedAsync(cancellationToken)).Outcome);
            await fixture.ExecuteMigratorAsync(BaselineSql, cancellationToken);
            return new DeckCatalogReplacementDatabase(fixture, catalog);
        }
        catch
        {
            await catalog.DisposeAsync();
            throw;
        }
    }

    /// <summary>Runs SQL as the migration role, which owns the deck tables.</summary>
    public Task ExecuteMigratorAsync(string sql, CancellationToken cancellationToken) =>
        Fixture.ExecuteMigratorAsync(sql, cancellationToken);

    /// <summary>Runs a snapshot import from files holding only <paramref name="cards"/>: the catalog replacement.</summary>
    public Task<CatalogImportResult> ReplaceCatalogAsync(CancellationToken cancellationToken, params JsonObject[] cards)
    {
        Catalog.Clock.Now = Catalog.Clock.Now.AddMinutes(1);
        var cardFile = Catalog.WriteImportFile($"cards-{Guid.NewGuid():N}.json", JsonArray(cards));
        var setsFile = Catalog.WriteImportFile($"sets-{Guid.NewGuid():N}.json", SetsBody());
        return Catalog.SnapshotAsync(cancellationToken, fromFile: cardFile, setsFromFile: setsFile);
    }

    /// <summary>
    /// Every row of the five deck and banlist tables, keyed <c>table/id</c>, each as the
    /// compact JSON of the whole row, read as the cluster administrator.
    /// </summary>
    public async Task<DeckRows> RowsAsync(CancellationToken cancellationToken)
    {
        await using var connection = await Catalog.OpenAdminAsync(cancellationToken);
        var rows = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var table in Tables)
        {
            await using var command = new NpgsqlCommand($"SELECT id, to_jsonb(t)::text FROM {table} AS t ORDER BY id", connection);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                rows.Add(DeckRows.Key(table, reader.GetGuid(0)), DeckRows.Canonical(JsonNode.Parse(reader.GetString(1))!.AsObject()));
            }
        }

        return new DeckRows(rows);
    }

    public static byte[] SetsBody() =>
        Encoding.UTF8.GetBytes(new JsonObject { ["object"] = "list", ["data"] = new JsonArray(Set("ldg", name: "Legends")) }.ToJsonString());

    public ValueTask DisposeAsync() => Catalog.DisposeAsync();

    private static string BaselineSql => $"""
        INSERT INTO public.users (id, email, confirmed_at, inserted_at, updated_at)
        VALUES
            ('{Owner1}', 'deck-owner-1@example.test', '2026-01-01 00:00:00', '2026-01-01 00:00:00', '2026-01-01 00:00:00'),
            ('{Owner2}', 'deck-owner-2@example.test', '2026-01-01 00:00:00', '2026-01-01 00:00:00', '2026-01-01 00:00:00');

        INSERT INTO public.decks (id, name, format, notes, user_id, inserted_at, updated_at)
        VALUES
            ('{Deck1}', 'Tymna Artifacts', 'commander', 'first deck', '{Owner1}', '2026-02-01 10:00:00', '2026-02-02 10:00:00'),
            ('{Deck2}', 'Partners', 'commander', NULL, '{Owner2}', '2026-02-03 10:00:00', '2026-02-04 10:00:00');

        INSERT INTO public.deck_entries (id, section, quantity, deck_id, oracle_card_id, inserted_at, updated_at, catalog_print_id)
        VALUES
            ('{E1}', 'mainboard', 3, '{Deck1}', '{OracleA}', '2026-02-05 10:00:01', '2026-02-06 10:00:01', '{A2}'),
            ('{E2}', 'sideboard', 1, '{Deck1}', '{OracleA}', '2026-02-05 10:00:02', '2026-02-06 10:00:02', '{A1}'),
            ('{E3}', 'mainboard', 1, '{Deck1}', '{OracleC}', '2026-02-05 10:00:03', '2026-02-06 10:00:03', NULL),
            ('{E4}', 'maybeboard', 2, '{Deck1}', '{OracleB}', '2026-02-05 10:00:04', '2026-02-06 10:00:04', NULL),
            ('{E5}', 'mainboard', 4, '{Deck2}', '{OracleC}', '2026-02-05 10:00:05', '2026-02-06 10:00:05', '{C1}');

        INSERT INTO public.deck_commanders (
            id, commander_designation_id, role, position, deck_id, oracle_card_id, inserted_at, updated_at, catalog_print_id)
        VALUES
            ('{K1}', 'f7000000-0000-4000-8000-000000000001', 'commander', 0, '{Deck1}', '{OracleC}', '2026-02-07 10:00:01', '2026-02-08 10:00:01', '{C1}'),
            ('{K2}', 'f7000000-0000-4000-8000-000000000002', 'commander', 0, '{Deck2}', '{OracleA}', '2026-02-07 10:00:02', '2026-02-08 10:00:02', '{A2}'),
            ('{K3}', 'f7000000-0000-4000-8000-000000000003', 'partner', 1, '{Deck2}', '{OracleB}', '2026-02-07 10:00:03', '2026-02-08 10:00:03', '{B1}');

        INSERT INTO public.mtg_banlist_snapshots (
            id, format, source_kind, source_uri, source_version, source_sha256, effective_date, status,
            entry_count, unresolved_entry_count, error_summary, ingested_at, inserted_at, updated_at)
        VALUES (
            '{Snapshot}', 'commander', 'manual', 'manual', '2026-03-01',
            'abababababababababababababababababababababababababababababababab', '2026-03-01', 'completed',
            3, 1, NULL, '2026-03-02 09:00:00', '2026-03-02 09:00:00', '2026-03-02 09:00:00');

        INSERT INTO public.mtg_banlist_entries (
            id, banlist_snapshot_id, format, source_name, normalized_name, restriction_kind, condition_text, category,
            oracle_card_id, resolution_status, resolution_notes, inserted_at, updated_at)
        VALUES
            ('{BE1}', '{Snapshot}', 'commander', 'Thrasios, Triton Hero', 'thrasios, triton hero', 'banned', NULL, NULL,
             '{OracleB}', 'resolved', NULL, '2026-03-02 09:00:01', '2026-03-02 09:00:01'),
            ('{BE2}', '{Snapshot}', 'commander', 'Sol Ring', 'sol ring', 'banned', NULL, NULL,
             '{OracleA}', 'resolved', NULL, '2026-03-02 09:00:02', '2026-03-02 09:00:02'),
            ('{BE3}', '{Snapshot}', 'commander', 'Unknown Card', 'unknown card', 'banned', NULL, NULL,
             NULL, 'unresolved', 'no Oracle card matched', '2026-03-02 09:00:03', '2026-03-02 09:00:03');
        """;
}

/// <summary>
/// The deck and banlist rows at one moment, keyed <c>table/id</c>. Expectations derive from an
/// earlier read by naming each row the replacement may delete or null one column of; every
/// other row must compare equal, column for column.
/// </summary>
internal sealed record DeckRows(SortedDictionary<string, string> Rows)
{
    public static string Key(string table, Guid id) => $"{table}/{id}";

    public static string Canonical(JsonObject row) => row.ToJsonString();

    /// <summary>A copy with <paramref name="column"/> of one row set to JSON null.</summary>
    public DeckRows WithNull(string table, Guid id, string column)
    {
        var key = Key(table, id);
        Assert.True(Rows.ContainsKey(key), $"{key} is not in the earlier read.");
        var row = JsonNode.Parse(Rows[key])!.AsObject();
        Assert.True(row.ContainsKey(column), $"{key} has no column {column}.");
        Assert.NotNull(row[column]);
        row[column] = null;
        return new DeckRows(new SortedDictionary<string, string>(Rows, StringComparer.Ordinal) { [key] = Canonical(row) });
    }

    /// <summary>A copy without one row.</summary>
    public DeckRows Without(string table, Guid id)
    {
        var rows = new SortedDictionary<string, string>(Rows, StringComparer.Ordinal);
        Assert.True(rows.Remove(Key(table, id)), $"{Key(table, id)} is not in the earlier read.");
        return new DeckRows(rows);
    }

    public string? Column(string table, Guid id, string column) =>
        Rows.TryGetValue(Key(table, id), out var row) ? JsonNode.Parse(row)![column]?.ToString() : null;

    /// <summary>Asserts every row of <paramref name="expected"/> and no other, each equal.</summary>
    public static void Equal(DeckRows expected, DeckRows actual)
    {
        Assert.Equal(expected.Rows.Keys, actual.Rows.Keys);
        foreach (var (key, row) in expected.Rows)
        {
            Assert.True(row == actual.Rows[key], $"{key} changed.\nexpected: {row}\nactual:   {actual.Rows[key]}");
        }
    }
}
