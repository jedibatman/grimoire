using System.Text;
using System.Text.Json.Nodes;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.Ingestion;
using Grimoire.Server.Features.Collection.Internal.Import;
using Grimoire.Server.Features.Collection.Internal.Import.Csv;
using Grimoire.Server.Features.Collection.Internal.Mutation;
using Grimoire.Server.Features.Collection.Internal.Persistence;
using Grimoire.Server.Features.Collection.Internal.Portability;
using Grimoire.Server.Features.Collection.Internal.Portability.ManaBoxCsv;
using Grimoire.Server.Infrastructure.Diagnostics;
using Grimoire.Server.IntegrationTests.Collection.Backup;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using static Grimoire.Server.IntegrationTests.Catalog.Ingestion.IngestionTestSupport;
using static Grimoire.Server.IntegrationTests.Collection.CollectionTestDatabase;

namespace Grimoire.Server.IntegrationTests.Collection.Portability;

/// <summary>
/// The ManaBox CSV export through <see cref="CollectionExportPipeline"/> and
/// <see cref="ManaBoxCsvExportProvider"/> over a migrated database (design, ManaBox CSV Export
/// and Decision 18): the golden file with the catalog's set names and rarities; grouping,
/// splitting, and order; the copies left out and the summary; <c>1750</c> and <c>1751</c>; a
/// finish the print no longer advertises; and the file read back through the
/// <c>manabox-csv</c> import provider.
/// </summary>
[Collection(CollectionDomainPostgreSqlTestGroup.Name)]
public sealed class ManaBoxCsvExportPostgreSqlTests(PostgreSqlFixture fixture)
{
    private const string Header =
        "Name,Set code,Set name,Collector number,Foil,Rarity,Quantity,ManaBox ID,Scryfall ID,Purchase price," +
        "Misprint,Altered,Signed,Condition,Language,Proxy,Purchase price currency,Added";

    private static readonly DateTimeOffset ExportInstant = new(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    /// <summary>
    /// A seeded collection exports exactly the golden file: Set name and Rarity from the seeded
    /// catalog (empty for a print without a rarity), notes never splitting a group, <c>Added</c>
    /// the group's earliest add, and the left-out and other owner's copies nowhere; the file's
    /// headers, one flush, the summary, and <c>1750</c> agree with it.
    /// </summary>
    [Fact]
    public async Task ASeededCollectionExportsTheGoldenFile()
    {
        await using var database = await CreateWithLabelledCatalogAsync();
        var owner = await database.AddOwnerAsync(Cancellation);
        var other = await database.AddOwnerAsync(Cancellation);
        await InsertAsync(database, owner, Golden);
        await InsertAsync(database, owner, LeftOut);
        await InsertAsync(database, other, [Seed("Lightning Bolt", "LDG", "161", P1, "foil", "near_mint", At(1)), Seed("Pikachu", "BS", "58", null, game: "pokemon")]);
        database.ClearStatements();

        var response = new CollectionBackupExportPostgreSqlTests.RecordingResponse();
        var pipeline = Pipeline(database);
        await pipeline.ExportAsync(Provider(database), owner, DiagnosticEvents.CollectionBrowserTransport, response, Cancellation);

        AssertBytes(File.ReadAllBytes(PostgreSqlFixture.FixturePath("collection", "manabox", "grimoire-export.csv")), response.Bytes);
        Assert.Equal(("text/csv; charset=utf-8", "grimoire-manabox-2026-12-08.csv"), response.Started.Single());
        Assert.False(response.Aborted);
        Assert.Equal(1, response.Body.Flushes);
        Assert.All(
            database.Statements.Where(static statement => statement.Contains("public.cards", StringComparison.Ordinal)),
            static statement => Assert.Contains("c.user_id = @owner", statement, StringComparison.Ordinal));
        Assert.Contains(
            "format=manabox-csv transport=app_api copiesWritten=9 copiesLeftOut=8",
            Assert.Single(database.Catalog.Logs.Entries, static entry => entry.EventId.Id == 1750).Message,
            StringComparison.Ordinal);
        Assert.Equal(0, database.EventCount(1751));

        var summary = await pipeline.SummarizeAsync(Provider(database), owner, Cancellation);
        Assert.Equal((17, 9), (summary.Copies, summary.CopiesIncluded));
        Assert.Equal(
            [
                new CollectionExportLeftOut("not_magic", 2),
                new CollectionExportLeftOut("no_print", 2),
                new CollectionExportLeftOut("unknown_finish", 2),
                new CollectionExportLeftOut("unsupported_value", 2)
            ],
            summary.LeftOut);
        Assert.Equal(9, Rows(response.Bytes).Sum(static row => int.Parse(row[6], System.Globalization.CultureInfo.InvariantCulture)));
    }

    /// <summary>
    /// Each copy left out is counted once, under the first reason that applies; the summary lists
    /// only reasons with a copy, and an owner with no copy exports the header line alone.
    /// </summary>
    [Fact]
    public async Task LeftOutCopiesCountOnceUnderTheFirstReasonAndTheSummaryListsOnlyNonzeroReasons()
    {
        await using var database = await CreateWithLabelledCatalogAsync();
        var owner = await database.AddOwnerAsync(Cancellation);
        var empty = await database.AddOwnerAsync(Cancellation);
        await InsertAsync(
            database,
            owner,
            [
                Seed("Pikachu", "BS", "58", null, "unknown", "mint_plus", game: "pokemon"),
                Seed("Lightning Bolt", "LDG", "161", P1, "shiny", "near_mint"),
                Seed("Lightning Bolt", "LDG", "161", P1, "nonfoil", "mint_plus"),
                Seed("Lightning Bolt", "LDG", "161", P1, "nonfoil", "near_mint")
            ]);
        var pipeline = Pipeline(database);

        var response = new CollectionBackupExportPostgreSqlTests.RecordingResponse();
        await pipeline.ExportAsync(Provider(database), owner, DiagnosticEvents.CollectionPublicTransport, response, Cancellation);
        var summary = await pipeline.SummarizeAsync(Provider(database), owner, Cancellation);

        Assert.Equal(["Lightning Bolt|1|nonfoil"], Rows(response.Bytes).Select(static row => $"{row[0]}|{row[6]}|{(row[4] == "normal" ? "nonfoil" : row[4])}"));
        Assert.Equal((4, 1), (summary.Copies, summary.CopiesIncluded));
        Assert.Equal([new CollectionExportLeftOut("not_magic", 1), new CollectionExportLeftOut("unsupported_value", 2)], summary.LeftOut);
        Assert.Contains(
            "format=manabox-csv transport=api_v1 copiesWritten=1 copiesLeftOut=3",
            Assert.Single(database.Catalog.Logs.Entries, static entry => entry.EventId.Id == 1750).Message,
            StringComparison.Ordinal);

        var none = new CollectionBackupExportPostgreSqlTests.RecordingResponse();
        await pipeline.ExportAsync(Provider(database), empty, DiagnosticEvents.CollectionPublicTransport, none, Cancellation);
        Assert.Equal(Header + "\n", Encoding.UTF8.GetString(none.Bytes));
        var nothing = await pipeline.SummarizeAsync(Provider(database), empty, Cancellation);
        Assert.Equal((0, 0), (nothing.Copies, nothing.CopiesIncluded));
        Assert.Empty(nothing.LeftOut);
    }

    /// <summary>
    /// Copies group by print, name, set code, collector number, finish, and condition: notes never
    /// split a group, and a difference in any of the six does.
    /// </summary>
    [Fact]
    public async Task CopiesGroupBySixFieldsAndNotesNeverSplitAGroup()
    {
        await using var database = await CreateWithLabelledCatalogAsync();
        var owner = await database.AddOwnerAsync(Cancellation);
        await InsertAsync(
            database,
            owner,
            [
                Seed("Bolt", "LDG", "161", P1, notes: "binder"),
                Seed("Bolt", "LDG", "161", P1, notes: "deck"),
                Seed("Bolt", "LDG", "161", P1),
                Seed("Bolt", "LDG", "161", P2),
                Seed("Bolt Two", "LDG", "161", P1),
                Seed("Bolt", "LDG2", "161", P1),
                Seed("Bolt", "LDG", "162", P1),
                Seed("Bolt", "LDG", "161", P1, "foil"),
                Seed("Bolt", "LDG", "161", P1, condition: "mint")
            ]);

        var rows = Rows(await ExportAsync(database, owner));

        // In file order: foil before nonfoil, mint before near_mint, the first print before the second.
        Assert.Equal(
            [
                $"Bolt|LDG|161|{P1}|foil|near_mint|1",
                $"Bolt|LDG|161|{P1}|normal|mint|1",
                $"Bolt|LDG|161|{P1}|normal|near_mint|3",
                $"Bolt|LDG|161|{P2}|normal|near_mint|1",
                $"Bolt|LDG|162|{P1}|normal|near_mint|1",
                $"Bolt|LDG2|161|{P1}|normal|near_mint|1",
                $"Bolt Two|LDG|161|{P1}|normal|near_mint|1"
            ],
            rows.Select(static row => $"{row[0]}|{row[1]}|{row[3]}|{row[8]}|{row[4]}|{row[13]}|{row[6]}"));
    }

    /// <summary>12,001 identical copies are written as rows of 5,000, 5,000, and 2,001.</summary>
    [Fact]
    public async Task TwelveThousandAndOneIdenticalCopiesSplitIntoRowsOfFiveThousand()
    {
        await using var database = await CreateWithLabelledCatalogAsync();
        var owner = await database.AddOwnerAsync(Cancellation);
        await database.Catalog.ExecuteAsync(
            $"""
            INSERT INTO public.cards (id, game, name, set_code, collector_number, quantity, finish, condition,
                                      notes, catalog_print_id, user_id, inserted_at, updated_at)
            SELECT gen_random_uuid(), 'mtg', 'Lightning Bolt', 'LDG', '161', 1, 'foil', 'near_mint',
                   'copy ' || n, '{P1}', '{owner}',
                   TIMESTAMP '2026-06-01 10:00:00' + n * INTERVAL '1 second', TIMESTAMP '2026-06-01 10:00:00'
            FROM pg_catalog.generate_series(1, 12001) AS n
            """,
            Cancellation);

        var rows = Rows(await ExportAsync(database, owner));

        Assert.Equal(["5000", "5000", "2001"], rows.Select(static row => row[6]));
        Assert.All(rows, static row => Assert.Equal("2026-06-01T10:00:01Z", row[17]));
        Assert.Contains("copiesWritten=12001 copiesLeftOut=0", database.Catalog.Logs.Entries.Single(static entry => entry.EventId.Id == 1750).Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Rows are ordered by name, set code, and collector number (ordinal, a null as empty), then
    /// print id, finish, and condition, whatever order the copies were added in.
    /// </summary>
    [Fact]
    public async Task RowsFollowTheDesignsOrder()
    {
        await using var database = await CreateWithLabelledCatalogAsync();
        var owner = await database.AddOwnerAsync(Cancellation);
        CopySeed[] ordered =
        [
            Seed("Bolt", null, "1", P1),
            Seed("Bolt", "A", "1", P1),
            Seed("Bolt", "A", "10", P1),
            Seed("Bolt", "A", "9", P1),
            Seed("Bolt", "A", "9", P2, "etched"),
            Seed("Bolt", "A", "9", P2, "nonfoil", "damaged"),
            Seed("Bolt", "A", "9", P2, "nonfoil", "near_mint"),
            Seed("Bolt", "B", null, P1),
            Seed("bolt", "A", "1", P1),
            Seed("Æther Vial", "A", "1", P1)
        ];
        await InsertAsync(database, owner, Enumerable.Reverse(ordered));

        var rows = Rows(await ExportAsync(database, owner));

        Assert.Equal(
            ordered.Select(static seed => $"{seed.Name}|{seed.SetCode}|{seed.CollectorNumber}|{seed.PrintId}|{seed.Finish}|{seed.Condition}"),
            rows.Select(static row => $"{row[0]}|{Null(row[1])}|{Null(row[3])}|{row[8]}|{Finish(row[4])}|{Condition(row[13])}"));
    }

    /// <summary>
    /// A database fault after the first flush aborts the response and logs <c>1751</c> with format
    /// <c>manabox-csv</c>, reason <c>database</c>, and the copies the flushed rows hold.
    /// </summary>
    [Fact]
    public async Task ADatabaseFaultAfterTheFirstFlushAbortsWithTheFlushedCopies()
    {
        await using var database = await CreateWithLabelledCatalogAsync();
        var owner = await database.AddOwnerAsync(Cancellation);
        await database.Catalog.ExecuteAsync(
            $"""
            INSERT INTO public.cards (id, game, name, set_code, collector_number, quantity, finish, condition,
                                      notes, catalog_print_id, user_id, inserted_at, updated_at)
            SELECT gen_random_uuid(), 'mtg', 'Copy ' || pg_catalog.lpad((n / 2)::text, 4, '0'), 'LDG', '161', 1, 'nonfoil', 'near_mint',
                   NULL, '{P1}', '{owner}', TIMESTAMP '2026-06-01 10:00:00', TIMESTAMP '2026-06-01 10:00:00'
            FROM pg_catalog.generate_series(2, 3001) AS n
            """,
            Cancellation);
        var contexts = new CollectionBackupExportPostgreSqlTests.FaultingContextFactory(database, failAfterRows: 1_200);

        var response = new CollectionBackupExportPostgreSqlTests.RecordingResponse();
        await Pipeline(database, contexts)
            .ExportAsync(Provider(database), owner, DiagnosticEvents.CollectionBrowserTransport, response, Cancellation);

        Assert.Equal(1, contexts.Faults);
        Assert.True(response.Aborted);
        Assert.Equal(1, response.Body.Flushes);
        Assert.Equal(1_000, Rows(response.Bytes).Count);
        Assert.Contains(
            "format=manabox-csv transport=app_api reason=database copiesWritten=2000",
            Assert.Single(database.Catalog.Logs.Entries, static entry => entry.EventId.Id == 1751).Message,
            StringComparison.Ordinal);
        Assert.Equal(0, database.EventCount(1750));
    }

    /// <summary>
    /// An <c>etched</c> copy of a print that advertises only nonfoil and foil is written (Open
    /// Question 11), and importing the file back skips its row <c>finish_unavailable</c>.
    /// </summary>
    [Fact]
    public async Task AFinishThePrintNoLongerAdvertisesIsWrittenAndTheImportSkipsIt()
    {
        await using var database = await CreateWithLabelledCatalogAsync();
        var owner = await database.AddOwnerAsync(Cancellation);
        var importer = await database.AddOwnerAsync(Cancellation);
        await InsertAsync(database, owner, [Seed("Lightning Bolt", "LDG", "161", P1, "etched"), Seed("Lightning Bolt", "LDG", "161", P1, "foil")]);

        var file = await ExportAsync(database, owner);
        var preview = await PreviewAsync(database, importer, file);

        Assert.Equal(["etched", "foil"], Rows(file).Select(static row => row[4]));
        Assert.True(preview.Complete);
        Assert.Equal(["2:finish_unavailable"], preview.Issues.Select(static issue => $"{issue.LineNumber}:{issue.Code}"));
        Assert.Equal([CollectionImportRowStatus.Skipped, CollectionImportRowStatus.Importable], preview.Rows.Select(static row => row.Status));
    }

    /// <summary>
    /// The golden collection's file previewed and applied through the <c>manabox-csv</c> import
    /// provider into an empty owner on the same catalog gives, for every row, that many copies
    /// with the same print, finish, and condition, with no issue of any kind.
    /// </summary>
    [Fact]
    public async Task TheExportReadsBackThroughTheManaBoxImport()
    {
        await using var database = await CreateWithLabelledCatalogAsync();
        var owner = await database.AddOwnerAsync(Cancellation);
        var importer = await database.AddOwnerAsync(Cancellation);
        await InsertAsync(database, owner, Golden);
        await InsertAsync(database, owner, LeftOut);

        var file = await ExportAsync(database, owner);
        var preview = await PreviewAsync(database, importer, file);
        Assert.True(preview.Complete);
        Assert.Empty(preview.Issues);
        var outcome = await Imports(database).Pipeline.ApplyAsync(
            Imports(database).Provider,
            file,
            ManaBoxCsvImportProvider.AddMode,
            CollectionImportPlanInput.UseIds,
            preview.Fingerprint,
            importer,
            DiagnosticEvents.CollectionBrowserTransport,
            Cancellation);
        Assert.IsType<CollectionImportApplyOutcome.Applied>(outcome);

        static string Key(Guid? print, string finish, string condition) => $"{print}|{finish}|{condition}";
        var expected = Golden
            .GroupBy(static seed => Key(seed.PrintId, seed.Finish, seed.Condition))
            .ToDictionary(static group => group.Key, static group => group.Count());
        var imported = (await database.CopiesAsync(Cancellation, importer))
            .GroupBy(static copy => Key(copy.CatalogPrintId, copy.Finish, copy.Condition))
            .ToDictionary(static group => group.Key, static group => group.Count());
        Assert.Equal(expected.OrderBy(static pair => pair.Key, StringComparer.Ordinal), imported.OrderBy(static pair => pair.Key, StringComparer.Ordinal));
        Assert.All(await database.CopiesAsync(Cancellation, importer), static copy => Assert.Null(copy.Notes));
    }

    /// <summary>
    /// The owner's copies the golden file holds: three foil copies with different notes and adds,
    /// two light-played copies, one each of three more groups, and two Counterspell groups.
    /// </summary>
    private static CopySeed[] Golden { get; } =
    [
        Seed("Lightning Bolt", "LDG", "161", P1, "foil", "near_mint", new DateTime(2026, 6, 3, 10, 0, 0), "binder"),
        Seed("Lightning Bolt", "LDG", "161", P1, "foil", "near_mint", new DateTime(2026, 6, 1, 9, 30, 0), "deck"),
        Seed("Lightning Bolt", "LDG", "161", P1, "foil", "near_mint", new DateTime(2026, 6, 2, 0, 0, 0)),
        Seed("Lightning Bolt", "LDG", "161", P1, "nonfoil", "light_played", new DateTime(2026, 6, 5, 0, 0, 0)),
        Seed("Lightning Bolt", "LDG", "161", P1, "nonfoil", "light_played", new DateTime(2026, 6, 4, 8, 0, 0)),
        Seed("Lightning Bolt", "LDG", "161", P1, "nonfoil", "moderately_played", new DateTime(2026, 6, 8, 10, 0, 0)),
        Seed("Lightning Bolt", "LDG", "162", P2, "nonfoil", "damaged", new DateTime(2026, 6, 6, 12, 0, 0)),
        Seed("Counterspell", "LDG", "55", P3, "nonfoil", "mint", new DateTime(2026, 6, 7, 7, 15, 0)),
        Seed("Counterspell", "LDG", "55", P3, "nonfoil", "heavily_played", new DateTime(2026, 6, 7, 7, 16, 0))
    ];

    /// <summary>Eight copies the export leaves out, two for each reason.</summary>
    private static CopySeed[] LeftOut { get; } =
    [
        Seed("Pikachu", "BS", "58", null, game: "pokemon"),
        Seed("Elsa", "TFC", "42", P1, "foil", game: "lorcana"),
        Seed("Unlinked Card", "OLD", "12", null),
        Seed("Unlinked Card", "OLD", "12", null, "unknown"),
        Seed("Lightning Bolt", "LDG", "161", P1, "unknown"),
        Seed("Lightning Bolt", "LDG", "161", P1, "unknown", "mint_plus"),
        Seed("Lightning Bolt", "LDG", "161", P1, "shiny"),
        Seed("Lightning Bolt", "LDG", "161", P1, "nonfoil", "mint_plus")
    ];

    private static DateTime At(int day) => new(2026, 6, day, 0, 0, 0);

    private static CopySeed Seed(
        string name,
        string? setCode,
        string? collectorNumber,
        Guid? printId,
        string finish = "nonfoil",
        string condition = "near_mint",
        DateTime? insertedAt = null,
        string? notes = null,
        string game = "mtg") =>
        new(game, name, setCode, collectorNumber, printId, finish, condition, notes, insertedAt ?? At(1));

    /// <summary>The seeded catalog again with rarities: Lightning Bolt 161 rare (nonfoil and foil), 162 none (nonfoil), Counterspell 55 uncommon (nonfoil).</summary>
    private async Task<CollectionTestDatabase> CreateWithLabelledCatalogAsync()
    {
        var database = await CreateAsync(fixture, Cancellation);
        try
        {
            var import = await database.ReplaceCatalogAsync(
                Cancellation,
                Card(P1.ToString(), OracleA.ToString(), "Lightning Bolt", "ldg", "161", Labelled(["nonfoil", "foil"], "rare")),
                Card(P2.ToString(), OracleA.ToString(), "Lightning Bolt", "ldg", "162", Labelled(["nonfoil"], null)),
                Card(P3.ToString(), OracleB.ToString(), "Counterspell", "ldg", "55", Labelled(["nonfoil"], "uncommon")));
            Assert.Equal(CatalogImportOutcome.Completed, import.Outcome);
            return database;
        }
        catch
        {
            await database.DisposeAsync();
            throw;
        }
    }

    private static Dictionary<string, JsonNode?> Labelled(string[] finishes, string? rarity) => new()
    {
        ["finishes"] = new JsonArray([.. finishes.Select(static finish => (JsonNode)JsonValue.Create(finish))]),
        ["rarity"] = rarity,
        ["prices"] = new JsonObject { ["usd"] = "1.00", ["usd_foil"] = null, ["usd_etched"] = null }
    };

    private static ManaBoxCsvExportProvider Provider(CollectionTestDatabase database) => new(database.Prints);

    private static CollectionExportPipeline Pipeline(CollectionTestDatabase database, IDbContextFactory<CollectionDbContext>? contexts = null) =>
        new(contexts ?? database.Contexts, new CollectionExportActivity(), new FakeTimeProvider(ExportInstant), database.Logger<CollectionExportPipeline>());

    private static async Task<byte[]> ExportAsync(CollectionTestDatabase database, Guid owner)
    {
        var response = new CollectionBackupExportPostgreSqlTests.RecordingResponse();
        await Pipeline(database).ExportAsync(Provider(database), owner, DiagnosticEvents.CollectionBrowserTransport, response, Cancellation);
        Assert.False(response.Aborted);
        return response.Bytes;
    }

    private static (CollectionImportPipeline Pipeline, ManaBoxCsvImportProvider Provider) Imports(CollectionTestDatabase database) =>
    (
        new CollectionImportPipeline(
            database.Contexts,
            database.Catalog.Services.GetRequiredService<ICatalogImportResolver>(),
            database.Probe,
            new CollectionMutationNotifier(database.Observers, database.Logger<CollectionMutationNotifier>()),
            database.Faults,
            database.Catalog.Clock,
            database.Logger<CollectionImportPipeline>()),
        new ManaBoxCsvImportProvider(
            new CollectionImportPreviewBuilder(new CollectionImportResolver(database.Prints)),
            database.Logger<ManaBoxCsvImportProvider>()));

    private static async Task<CollectionImportPreview> PreviewAsync(CollectionTestDatabase database, Guid owner, byte[] file)
    {
        var (pipeline, provider) = Imports(database);
        var plan = await pipeline.PreviewAsync(provider, file, ManaBoxCsvImportProvider.AddMode, CollectionImportPlanInput.UseIds, owner, Cancellation);
        return Assert.IsType<ManaBoxCsvImportPlan>(plan).Preview;
    }

    /// <summary>The file's data rows as fields, through the import's CSV reader; the header is checked and skipped.</summary>
    private static List<IReadOnlyList<string>> Rows(byte[] file)
    {
        var reader = new CollectionCsvReader(Encoding.UTF8.GetString(file));
        Assert.True(reader.TryRead(out var header));
        Assert.Equal(Header, string.Join(',', header.Fields));
        var rows = new List<IReadOnlyList<string>>();
        while (reader.TryRead(out var record))
        {
            rows.Add(record.Fields);
        }

        return rows;
    }

    private static string? Null(string field) => field.Length == 0 ? null : field;

    private static string Finish(string foil) => foil == "normal" ? "nonfoil" : foil;

    private static string Condition(string written) => written switch
    {
        "excellent" => "light_played",
        "good" => "moderately_played",
        "light_played" => "heavily_played",
        "played" => "damaged",
        _ => written
    };

    private static void AssertBytes(byte[] expected, byte[] actual) =>
        Assert.True(expected.AsSpan().SequenceEqual(actual), $"Expected:\n{Encoding.UTF8.GetString(expected)}\nActual:\n{Encoding.UTF8.GetString(actual)}");

    private static async Task InsertAsync(CollectionTestDatabase database, Guid owner, IEnumerable<CopySeed> seeds)
    {
        await using var connection = await database.Catalog.OpenAdminAsync(Cancellation);
        foreach (var seed in seeds)
        {
            await using var command = new NpgsqlCommand(
                """
                INSERT INTO public.cards (id, game, name, set_code, collector_number, quantity, finish, condition,
                                          notes, catalog_print_id, user_id, inserted_at, updated_at)
                VALUES (gen_random_uuid(), @game, @name, @set_code, @collector_number, 1, @finish, @condition,
                        @notes, @print, @owner, @inserted_at, @inserted_at)
                """,
                connection);
            command.Parameters.AddWithValue("game", seed.Game);
            command.Parameters.AddWithValue("name", seed.Name);
            command.Parameters.AddWithValue("set_code", NpgsqlTypes.NpgsqlDbType.Varchar, (object?)seed.SetCode ?? DBNull.Value);
            command.Parameters.AddWithValue("collector_number", NpgsqlTypes.NpgsqlDbType.Varchar, (object?)seed.CollectorNumber ?? DBNull.Value);
            command.Parameters.AddWithValue("finish", seed.Finish);
            command.Parameters.AddWithValue("condition", seed.Condition);
            command.Parameters.AddWithValue("notes", NpgsqlTypes.NpgsqlDbType.Varchar, (object?)seed.Notes ?? DBNull.Value);
            command.Parameters.AddWithValue("print", NpgsqlTypes.NpgsqlDbType.Uuid, (object?)seed.PrintId ?? DBNull.Value);
            command.Parameters.AddWithValue("owner", owner);
            command.Parameters.AddWithValue("inserted_at", NpgsqlTypes.NpgsqlDbType.Timestamp, seed.InsertedAt);
            await command.ExecuteNonQueryAsync(Cancellation);
        }
    }

    /// <summary>One copy to seed by SQL, in any shape the table holds.</summary>
    private sealed record CopySeed(
        string Game,
        string Name,
        string? SetCode,
        string? CollectorNumber,
        Guid? PrintId,
        string Finish,
        string Condition,
        string? Notes,
        DateTime InsertedAt);
}
