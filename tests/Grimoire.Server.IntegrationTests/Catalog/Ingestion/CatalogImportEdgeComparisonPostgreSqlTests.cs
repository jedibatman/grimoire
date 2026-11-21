using System.Text;
using System.Text.Json.Nodes;
using Grimoire.Server.IntegrationTests.Catalog.Operations;
using Grimoire.Server.IntegrationTests.Persistence;
using Npgsql;

namespace Grimoire.Server.IntegrationTests.Catalog.Ingestion;

/// <summary>
/// The edge fixtures through the database finalize (task 4.2): the stored sets, Oracle
/// concepts, and prints must render the same canonical lines Phoenix's own code produced
/// from the same files, and each Oracle row must carry its featured print's name, face
/// names, search text, and payload. The fixture's code-less set is removed here, because a
/// set without a code rolls the whole import back, as it does in Phoenix (see
/// <see cref="CatalogImportPostgreSqlTests"/>).
/// </summary>
[Collection(CatalogOperationsPostgreSqlTestGroup.Name)]
public sealed class CatalogImportEdgeComparisonPostgreSqlTests(PostgreSqlFixture fixture)
{
    private const string Null = "∅";

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task StoredRowsMatchTheRowsPhoenixProducedFromTheSameFiles()
    {
        var expected = (await File.ReadAllLinesAsync(FixturePath("phoenix-edge-rows.tsv"), Cancellation)).ToList();
        // The designed variation-cycle difference, as in CatalogSeedImportComparisonTests.
        foreach (var cycleMember in new[] { "c0000000-0000-4000-8000-000000000007", "c0000000-0000-4000-8000-000000000008" })
        {
            var index = expected.FindIndex(line => line.StartsWith($"P\t{cycleMember}\t", StringComparison.Ordinal));
            expected[index] = expected[index][..expected[index].LastIndexOf('\t')] + "\tc0000000-0000-4000-8000-000000000007";
        }

        expected.RemoveAll(line => line.StartsWith($"S\t{Null}\t", StringComparison.Ordinal));
        var counts = expected.Single(line => line.StartsWith("C\t", StringComparison.Ordinal)).Split('\t').Skip(1)
            .Select(part => part.Split('='))
            .ToDictionary(part => part[0], part => int.Parse(part[1], System.Globalization.CultureInfo.InvariantCulture));
        var warning = expected.Single(line => line.StartsWith("W\t", StringComparison.Ordinal))["W\t".Length..];
        var day = DateOnly.Parse(expected[0]["D\t".Length..], System.Globalization.CultureInfo.InvariantCulture);

        await using var database = await CatalogImportDatabase.CreateAsync(fixture, Cancellation);
        database.Clock.Now = new DateTimeOffset(day.ToDateTime(new TimeOnly(12, 0)), TimeSpan.Zero);
        var sets = JsonNode.Parse(await File.ReadAllBytesAsync(FixturePath("phoenix-edge-sets.json"), Cancellation))!.AsObject();
        var data = sets["data"]!.AsArray();
        foreach (var codeless in data.Where(set => set!["code"] is null).ToList())
        {
            data.Remove(codeless);
        }

        var cardFile = database.WriteImportFile("edge-cards.json", await File.ReadAllBytesAsync(FixturePath("phoenix-edge-cards.json"), Cancellation));
        var setsFile = database.WriteImportFile("edge-sets.json", Encoding.UTF8.GetBytes(sets.ToJsonString()));

        await database.SnapshotAsync(Cancellation, fromFile: cardFile, setsFromFile: setsFile);

        var audit = Assert.Single(await database.AuditsAsync(Cancellation));
        Assert.Equal(
            ("completed", counts["prints"], counts["oracles"], counts["standard"], counts["sets"] - 1, counts["skipped"], warning),
            (audit.Status, audit.PrintCount!.Value, audit.OracleCount!.Value, audit.StandardFamilyPrintCount!.Value, audit.SetCount!.Value, audit.SkippedCount, audit.WarningSummary ?? Null));

        var actual = new List<string>();
        actual.AddRange(await LinesAsync(database, SetsSql));
        actual.AddRange(await LinesAsync(database, OraclesSql));
        actual.AddRange(await LinesAsync(database, PrintsSql));
        var expectedRows = expected.Where(line => line[0] is 'S' or 'O' or 'P').ToList();

        var mismatches = expectedRows.Zip(actual).Where(pair => pair.First != pair.Second).Take(5).ToList();
        Assert.True(mismatches.Count == 0, string.Join("\n", mismatches.Select(pair => $"phoenix: {pair.First}\ntarget:  {pair.Second}")));
        Assert.Equal(expectedRows.Count, actual.Count);

        Assert.Equal(0L, await database.ScalarAsync<long>(
            """
            SELECT count(*)
            FROM public.catalog_oracle_cards AS o
            JOIN public.catalog_prints AS p ON p.id = o.featured_print_id
            WHERE o.name IS DISTINCT FROM p.name OR o.face_names IS DISTINCT FROM p.face_names
               OR o.search_text IS DISTINCT FROM p.search_text OR o.payload IS DISTINCT FROM p.payload
            """,
            Cancellation));
    }

    private static string FixturePath(string name) => Path.Combine(
        IngestionTestSupport.RepositoryRoot(), "tests", "Grimoire.Server.IntegrationTests", "Catalog", "Ingestion", "Fixtures", name);

    private static string Columns(string tag, params string[] columns) =>
        $"concat_ws(E'\\t', '{tag}', " + string.Join(", ", columns.Select(column => $"COALESCE(({column})::text, '{Null}')")) + ")";

    private static readonly string SetsSql = $"""
        SELECT {Columns("S", "code", "scryfall_id", "name", "set_type", "released_at", "parent_set_code", "icon_svg_uri", "search_uri", "card_count", "digital", "standard_release_root_code", "is_mainline_standard_release", "is_standard_release_member")}
        FROM public.catalog_sets
        """;

    private static readonly string OraclesSql = $"""
        SELECT {Columns("O", "id", "featured_print_id", "print_count", "standard_family_print_count")}
        FROM public.catalog_oracle_cards
        """;

    private static readonly string PrintsSql = $"""
        SELECT {Columns("P", "id", "oracle_card_id", "game", "provider", "name", "array_to_string(face_names, chr(31))", "set_code", "set_name", "collector_number", "released_at", "set_type", "layout", "rarity", "price_usd", "price_usd_foil", "price_usd_etched", "price_eur", "price_eur_foil", "price_tix", "is_nonfoil_available", "is_foil_available", "is_etched_available", "scryfall_uri", "image_uri", "search_text", "parent_set_code", "icon_svg_uri", "standard_release_root_code", "is_standard_family_print", "is_variation", "variation_of_print_id", "variation_root_print_id")}
        FROM public.catalog_prints
        """;

    private static async Task<IEnumerable<string>> LinesAsync(CatalogImportDatabase database, string sql)
    {
        await using var connection = await database.OpenAdminAsync(Cancellation);
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync(Cancellation);
        var lines = new List<string>();
        while (await reader.ReadAsync(Cancellation))
        {
            lines.Add(reader.GetString(0));
        }

        return lines.Order(StringComparer.Ordinal);
    }
}
