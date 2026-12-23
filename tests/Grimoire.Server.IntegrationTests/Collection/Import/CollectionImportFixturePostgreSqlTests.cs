using System.Text.Json.Nodes;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.Persistence;
using Grimoire.Server.Features.Catalog.Internal.Reading;
using Grimoire.Server.Features.Collection.Internal.Import;
using Grimoire.Server.Features.Collection.Internal.Mutation;
using Grimoire.Server.Features.Collection.Internal.Persistence;
using Grimoire.Server.Features.Collection.Internal.Portability;
using Grimoire.Server.IntegrationTests.Catalog;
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

    /// <summary>Each fixture's pinned outcome: fingerprint, source hash, completeness, the five totals, and each issue as <c>line:code</c>.</summary>
    private static readonly (string Name, string Outcome)[] Baseline =
    [
        (
            "collection-export.csv",
            "fingerprint=cf18aa1aab838cf64f835dbdcb1fdb605e62c454a8905f9dd1e96c76d9e3e7da sourceHash=991669bd900547d5843c74d93f00b399322325d72d9e7239e08fd9f11c9f5ec7 complete=True totals=5/5/0/8/5 issues=5:attribute_not_recorded"),
        (
            "flagged-rows.csv",
            "fingerprint=6c51e4e9b34e25a7d4e66badd99c85aacc41ca3266b7a7b93bf12258caba5e21 sourceHash=60a0d14787220b889e8d0b94dcb3cc12949b155c4079870bbfc38130e825198e complete=True totals=2/2/0/2/1 issues=2:attribute_not_recorded,3:attribute_not_recorded"),
        (
            "foreign-rows.csv",
            "fingerprint=0aa4bacc9b752e12c0458525f077c6fd83db47106e15dff0371b26ed67a01c24 sourceHash=7bc4a920c4e8fd215da89a009ead66cd6aafd122b45c4d0fcc4f8fdd45e6fb80 complete=True totals=3/2/1/2/2 issues=2:scryfall_id_not_in_catalog,2:language_not_recorded,3:print_name_mismatch,4:language_not_recorded"),
        (
            "list-export.csv",
            "fingerprint=88d2341cab49fea7a915f906edc679c2dc4d27098b3b652bd648df1a6e166c8e sourceHash=fd830b728c86752f6ded188f5bb73271e649713d8d745e54ab713ce31304a65e complete=True totals=2/2/0/5/2 issues="),
        (
            "older-export.csv",
            "fingerprint=cc044edbd56bbe0c52b686b0f94708c3f58621865ca278fdd86a83fec53ddd57 sourceHash=68f2614b18756e120b16fa29eabaeadf826460981046518d0c92b7a6c2ad6ef9 complete=True totals=2/2/0/3/2 issues="),
        (
            "row-errors.csv",
            "fingerprint=fd21f78bfca375e7519cbc71ed758b5c2df0839ce635806fe2818650f1658428 sourceHash=dbcbbb1d5caced9db95944af4b4b82351cceecf579446e5372fe9f80a13e3e09 complete=True totals=9/1/8/1/1 issues=2:malformed_row,3:invalid_quantity,4:invalid_finish,5:invalid_condition,6:print_not_found,7:ambiguous_print,8:print_name_mismatch,9:finish_unavailable"),
        (
            "malformed/dragon-shield.csv",
            "fingerprint=32a1f6d98696774c53ae99fc5af091717b14d29b96e0c04074924ccf5ee795da sourceHash=70aa8e3a6bb6573f3b550005bb5ea173a566af886a9c92a7005c440c3fd30039 complete=False totals=0/0/0/0/0 issues=file:unsupported_csv_header"),
        (
            "malformed/duplicate-column.csv",
            "fingerprint=c9bc1a75a994e93c15284e630bda40f4ecae026c83657476f2ed9854b10fcec0 sourceHash=d2315155c2ea8e0f7663c5384e08aee08ec2c2c0ec8ece019480ebfd8620c56f complete=False totals=0/0/0/0/0 issues=file:unsupported_csv_header"),
        (
            "malformed/header-only.csv",
            "fingerprint=7790202198eaa71409acd588c909c9dd83948902476ccc505f7d01d1f9f4fb7f sourceHash=edf1949c5082043bd832271ecd7c5dfd98d6b1bd3dbc2dd5772dcd857102da80 complete=False totals=0/0/0/0/0 issues=file:empty_import"),
        (
            "malformed/unterminated-quote.csv",
            "fingerprint=a3cb2ccdbcd48152161917945a18b5644a92e855f5ac3cca9093fe7238502749 sourceHash=e9f0bc40ef614fbcb25e06eb297076f8b1343b02ae7ee0634c87d1acddf2001e complete=False totals=0/0/0/0/0 issues=file:malformed_csv")
    ];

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

    /// <summary>
    /// The baseline the import's move onto the provider pipeline must keep (design Decision 15):
    /// every committed fixture's preview fingerprint, source hash, completeness, totals, and
    /// issue codes, recorded on the build branch before the move.
    /// </summary>
    [Fact]
    public async Task EveryFixtureKeepsItsPreviewFingerprintAndTotals()
    {
        var actual = new List<string>();
        foreach (var (name, _) in Baseline)
        {
            actual.Add(Summarize(name, await PreviewAsync(name)));
        }

        TestContext.Current.TestOutputHelper?.WriteLine($"  \"{string.Join("\",\n  \"", actual)}\"");
        Assert.Equal(Baseline.Select(static entry => $"{entry.Name} {entry.Outcome}"), actual);
    }

    private static string Summarize(string name, CollectionImportPreview preview) =>
        $"{name} fingerprint={preview.Fingerprint} sourceHash={preview.SourceHash} complete={preview.Complete} " +
        $"totals={preview.Totals.RowsRead}/{preview.Totals.ImportableRows}/{preview.Totals.SkippedRows}/" +
        $"{preview.Totals.CopiesToAdd}/{preview.Totals.ImportGroups} issues=" +
        string.Join(',', preview.Issues.Select(static issue => $"{issue.LineNumber?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "file"}:{issue.Code}"));

    public static TheoryData<string> WebCases => [.. ManaBoxContractFixtures.CasesFor(ManaBoxContractFixtures.Web).Select(static item => item.Name)];

    /// <summary>
    /// Every <c>cases.json</c> case marked for the web previews with exactly its <c>expect</c>
    /// member, which a recording run writes from the preview itself.
    /// </summary>
    [Theory]
    [MemberData(nameof(WebCases))]
    public async Task EveryWebCasePreviewsAsRecorded(string name)
    {
        var item = Case(name);
        var actual = Outcome(await PreviewAsync(item.FileBytes(), synced: item.Catalog != ManaBoxContractFixtures.NoCatalog));
        if (ManaBoxContractFixtures.Writing)
        {
            ManaBoxContractFixtures.WriteExpect(name, actual);
            item = Case(name);
        }

        var expected = Assert.IsType<JsonObject>(item.Expect);
        expected.Remove("ios");
        Assert.Equal(ManaBoxContractFixtures.Render(expected), ManaBoxContractFixtures.Render(actual));
    }

    private static ManaBoxCase Case(string name) => ManaBoxContractFixtures.Cases.Single(item => item.Name == name);

    /// <summary>
    /// A preview as <c>cases.json</c> states it. A skipped row has no <c>printId</c>; its set
    /// code and collector number are its print's, null when it did not resolve.
    /// </summary>
    private static JsonObject Outcome(CollectionImportPreview preview) => new()
    {
        ["complete"] = preview.Complete,
        ["fileIssue"] = preview.Issues.SingleOrDefault(static issue => issue.LineNumber is null)?.Code,
        ["rows"] = new JsonArray([.. preview.Rows.Select(Row)]),
        ["issues"] = new JsonArray([.. preview.Issues.Select(Issue)]),
        ["totals"] = new JsonObject
        {
            ["rowsRead"] = preview.Totals.RowsRead,
            ["importableRows"] = preview.Totals.ImportableRows,
            ["skippedRows"] = preview.Totals.SkippedRows,
            ["copiesToAdd"] = preview.Totals.CopiesToAdd,
            ["groups"] = preview.Totals.ImportGroups
        }
    };

    private static JsonObject Row(CollectionImportRow row)
    {
        var importable = row.Status == CollectionImportRowStatus.Importable;
        var item = new JsonObject { ["line"] = row.LineNumber, ["status"] = importable ? "importable" : "skipped" };
        if (importable)
        {
            item["printId"] = row.Print!.Id.ToString("D");
        }

        item["setCode"] = row.Print?.SetCode;
        item["collectorNumber"] = row.Print?.CollectorNumber;
        item["finish"] = row.Finish;
        item["condition"] = row.Condition;
        item["copies"] = row.Copies;
        return item;
    }

    private static JsonObject Issue(CollectionImportIssue issue) => new()
    {
        ["severity"] = issue.Severity == CollectionImportIssueSeverity.Error ? "error" : "warning",
        ["code"] = issue.Code,
        ["line"] = issue.LineNumber,
        ["details"] = new JsonObject(issue.Details.Select(static entry => KeyValuePair.Create(entry.Key, (JsonNode?)entry.Value)))
    };

    private Task<CollectionImportPreview> PreviewAsync(string file) => PreviewAsync(ManaBoxContractFixtures.Bytes(file), synced: true);

    private async Task<CollectionImportPreview> PreviewAsync(byte[] bytes, bool synced)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await DeckCatalogTestHost.CreateAsync(fixture, synced ? null : new FakeCatalogReadiness(CatalogState.NotReady));
        var lookup = new CatalogPrintLookup(UnusedCatalogContexts.Instance, host.Readiness);
        var pipeline = new CollectionImportPipeline(
            new Contexts(fixture.WebConnectionString),
            host.Resolver,
            new FakeCollectionStateProbe(Grimoire.Server.Features.Collection.Contracts.CollectionState.Available),
            new CollectionMutationNotifier([], NullLogger<CollectionMutationNotifier>.Instance),
            NoCollectionFaults.Instance,
            host.Clock,
            NullLogger<CollectionImportPipeline>.Instance);
        var provider = new ManaBoxCsvImportProvider(
            new CollectionImportPreviewBuilder(new CollectionImportResolver(lookup)),
            NullLogger<ManaBoxCsvImportProvider>.Instance);
        var plan = await pipeline.PreviewAsync(provider, bytes, ManaBoxCsvImportProvider.AddMode, CollectionImportPlanInput.UseIds, Guid.Empty, cancellationToken);
        return Assert.IsType<ManaBoxCsvImportPlan>(plan).Preview;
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
