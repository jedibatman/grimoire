using Grimoire.Server.Features.Catalog.Internal.Persistence;
using Grimoire.Server.Features.Catalog.Internal.Reading;
using Grimoire.Server.Features.Collection.Internal.Import;
using Grimoire.Server.Features.Collection.Internal.Mutation;
using Grimoire.Server.Features.Collection.Internal.Persistence;
using Grimoire.Server.IntegrationTests.Catalog.DeckSupport;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace Grimoire.Server.IntegrationTests.Collection.Import;

/// <summary>
/// The committed ManaBox fixtures previewed against the real catalog fixture and deck
/// supplement (design Decision 13): resolution by Scryfall ID, the foreign-language fallback by
/// set code and collector number with the name check, name mismatch, an unknown pair, finish
/// availability, and every row error, on the production lookup and a read-only transaction.
/// </summary>
[Collection(DeckCatalogPostgreSqlTestGroup.Name)]
public sealed class CollectionImportFixturePostgreSqlTests(PostgreSqlFixture fixture)
{
    private static readonly Guid LightningBoltSta105 = Guid.Parse("b14fae63-2e82-49c1-8e62-d84a65f27479");
    private static readonly Guid FireIceUma225 = Guid.Parse("3f822331-315e-4297-bb69-f1069032c6c5");
    private static readonly Guid DelverSld2367 = Guid.Parse("a808459c-f086-4cb6-a53e-4b9e196c1000");

    [Fact]
    public async Task ACollectionExportResolvesByScryfallId()
    {
        var preview = await PreviewAsync("collection-export.csv");

        Check("collection-export", preview);
    }

    [Fact]
    public async Task ForeignRowsFallBackToTheSetCodeAndCollectorNumberWithTheNameCheck()
    {
        var preview = await PreviewAsync("foreign-rows.csv");

        Check("foreign-rows", preview);
        Assert.Equal(LightningBoltSta105, preview.Rows[0].Print?.Id);
    }

    [Fact]
    public async Task ListAndOlderExportsResolve()
    {
        Check("list-export", await PreviewAsync("list-export.csv"));
        Check("older-export", await PreviewAsync("older-export.csv"));
    }

    [Fact]
    public async Task RowErrorsSkipTheirRowsAndKeepTheRest()
    {
        var preview = await PreviewAsync("row-errors.csv");

        Check("row-errors", preview);
        Assert.Contains(preview.Rows, static row => row.Print?.Id == FireIceUma225);
        Assert.DoesNotContain(preview.Rows, static row => row.Print?.Id == DelverSld2367);
    }

    private async Task<CollectionImportPreview> PreviewAsync(string name)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await DeckCatalogTestHost.CreateAsync(fixture);
        var lookup = new CatalogPrintLookup(UnusedCatalogContexts.Instance, host.Readiness);
        var service = new CollectionImportService(
            new Contexts(fixture.WebConnectionString),
            new CollectionImportPreviewBuilder(new CollectionImportResolver(lookup)),
            host.Resolver,
            new FakeCollectionStateProbe(Grimoire.Server.Features.Collection.Contracts.CollectionState.Available),
            new CollectionMutationNotifier([], NullLogger<CollectionMutationNotifier>.Instance),
            NoCollectionFaults.Instance,
            host.Clock,
            NullLogger<CollectionImportService>.Instance);
        var bytes = await File.ReadAllBytesAsync(PostgreSqlFixture.FixturePath(["collection", "manabox", name]), cancellationToken);
        return await service.PreviewAsync(bytes, cancellationToken);
    }

    /// <summary>Each row as <c>line:status:set|number|finish|condition|copies</c>, then each issue as <c>line:code</c>.</summary>
    private static string[] Describe(CollectionImportPreview preview) =>
    [
        .. preview.Rows.Select(static row =>
            $"{row.LineNumber}:{row.Status}:{row.Print?.SetCode}|{row.Print?.CollectorNumber}|{row.Finish}|{row.Condition}|{row.Copies}"),
        .. preview.Issues.Select(static issue => issue.LineNumber is { } line ? $"{line}:{issue.Code}" : $"file:{issue.Code}"),
        $"complete:{preview.Complete}"
    ];

    private static void Check(string name, CollectionImportPreview preview)
    {
        var actual = Describe(preview);
        TestContext.Current.TestOutputHelper?.WriteLine($"{name}:\n  \"{string.Join("\",\n  \"", actual)}\"");
        Assert.Equal(Snapshot(name), actual);
    }

    private static string[] Snapshot(string name) => name switch
    {
        "collection-export" =>
        [
            "2:Importable:STA|105|foil|near_mint|2",
            "3:Importable:INR|478|nonfoil|light_played|1",
            "4:Importable:UMA|225|foil|moderately_played|3",
            "5:Importable:SLD|2367|nonfoil|mint|1",
            "6:Importable:IKO|275|nonfoil|damaged|1",
            "5:attribute_not_recorded",
            "complete:True"
        ],
        "foreign-rows" =>
        [
            "2:Importable:STA|105|nonfoil|near_mint|1",
            "3:Skipped:||nonfoil|near_mint|1",
            "4:Importable:INR|478|foil|light_played|1",
            "2:scryfall_id_not_in_catalog",
            "2:language_not_recorded",
            "3:print_name_mismatch",
            "4:language_not_recorded",
            "complete:True"
        ],
        "list-export" =>
        [
            "2:Importable:STA|105|etched|heavily_played|1",
            "3:Importable:SLD|2491|foil|damaged|4",
            "complete:True"
        ],
        "older-export" =>
        [
            "2:Importable:INR|478|nonfoil|near_mint|2",
            "3:Importable:UMA|225|nonfoil|near_mint|1",
            "complete:True"
        ],
        "row-errors" =>
        [
            "2:Skipped:||||",
            "3:Skipped:||nonfoil|near_mint|",
            "4:Skipped:|||near_mint|1",
            "5:Skipped:||nonfoil||1",
            "6:Skipped:||nonfoil|near_mint|1",
            "7:Skipped:||nonfoil|near_mint|1",
            "8:Skipped:||nonfoil|near_mint|1",
            "9:Skipped:UMA|225|etched|near_mint|1",
            "10:Importable:INR|478|nonfoil|near_mint|1",
            "2:malformed_row",
            "3:invalid_quantity",
            "4:invalid_finish",
            "5:invalid_condition",
            "6:print_not_found",
            "7:ambiguous_print",
            "8:print_name_mismatch",
            "9:finish_unavailable",
            "complete:True"
        ],
        _ => throw new InvalidOperationException($"No snapshot for {name}.")
    };

    private sealed class Contexts(string connectionString) : IDbContextFactory<CollectionDbContext>
    {
        public CollectionDbContext CreateDbContext()
        {
            var options = new DbContextOptionsBuilder<CollectionDbContext>();
            CollectionDbContextOptions.Configure(options, connectionString);
            return new CollectionDbContext(options.Options);
        }
    }

    private sealed class UnusedCatalogContexts : IDbContextFactory<CatalogDbContext>
    {
        public static readonly UnusedCatalogContexts Instance = new();

        public CatalogDbContext CreateDbContext() =>
            throw new InvalidOperationException("Import resolution must not open a catalog context.");
    }
}
