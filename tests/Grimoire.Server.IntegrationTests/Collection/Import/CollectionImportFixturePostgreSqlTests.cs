using System.Text.Json;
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
/// The shared ManaBox cases (<see cref="ManaBoxContractFixtures"/>) previewed against the real
/// catalog fixture and deck supplement, on the production lookup and a read-only transaction.
/// Every expected outcome is in <c>cases.json</c>; this class adds only what the web alone
/// computes, and the check that <c>catalog.json</c> matches the seed.
/// </summary>
[Collection(DeckCatalogPostgreSqlTestGroup.Name)]
public sealed class CollectionImportFixturePostgreSqlTests(PostgreSqlFixture fixture)
{
    /// <summary>
    /// Each moved fixture's preview fingerprint and source hash, which only the web computes:
    /// the values recorded before the import moved onto the provider pipeline.
    /// </summary>
    private static readonly (string Name, string Outcome)[] Baseline =
    [
        (
            "collection-export.csv",
            "fingerprint=cf18aa1aab838cf64f835dbdcb1fdb605e62c454a8905f9dd1e96c76d9e3e7da sourceHash=991669bd900547d5843c74d93f00b399322325d72d9e7239e08fd9f11c9f5ec7"),
        (
            "flagged-rows.csv",
            "fingerprint=6c51e4e9b34e25a7d4e66badd99c85aacc41ca3266b7a7b93bf12258caba5e21 sourceHash=60a0d14787220b889e8d0b94dcb3cc12949b155c4079870bbfc38130e825198e"),
        (
            "foreign-rows.csv",
            "fingerprint=0aa4bacc9b752e12c0458525f077c6fd83db47106e15dff0371b26ed67a01c24 sourceHash=7bc4a920c4e8fd215da89a009ead66cd6aafd122b45c4d0fcc4f8fdd45e6fb80"),
        (
            "list-export.csv",
            "fingerprint=88d2341cab49fea7a915f906edc679c2dc4d27098b3b652bd648df1a6e166c8e sourceHash=fd830b728c86752f6ded188f5bb73271e649713d8d745e54ab713ce31304a65e"),
        (
            "older-export.csv",
            "fingerprint=cc044edbd56bbe0c52b686b0f94708c3f58621865ca278fdd86a83fec53ddd57 sourceHash=68f2614b18756e120b16fa29eabaeadf826460981046518d0c92b7a6c2ad6ef9"),
        (
            "row-errors.csv",
            "fingerprint=fd21f78bfca375e7519cbc71ed758b5c2df0839ce635806fe2818650f1658428 sourceHash=dbcbbb1d5caced9db95944af4b4b82351cceecf579446e5372fe9f80a13e3e09"),
        (
            "malformed/dragon-shield.csv",
            "fingerprint=32a1f6d98696774c53ae99fc5af091717b14d29b96e0c04074924ccf5ee795da sourceHash=70aa8e3a6bb6573f3b550005bb5ea173a566af886a9c92a7005c440c3fd30039"),
        (
            "malformed/duplicate-column.csv",
            "fingerprint=c9bc1a75a994e93c15284e630bda40f4ecae026c83657476f2ed9854b10fcec0 sourceHash=d2315155c2ea8e0f7663c5384e08aee08ec2c2c0ec8ece019480ebfd8620c56f"),
        (
            "malformed/header-only.csv",
            "fingerprint=7790202198eaa71409acd588c909c9dd83948902476ccc505f7d01d1f9f4fb7f sourceHash=edf1949c5082043bd832271ecd7c5dfd98d6b1bd3dbc2dd5772dcd857102da80"),
        (
            "malformed/unterminated-quote.csv",
            "fingerprint=a3cb2ccdbcd48152161917945a18b5644a92e855f5ac3cca9093fe7238502749 sourceHash=e9f0bc40ef614fbcb25e06eb297076f8b1343b02ae7ee0634c87d1acddf2001e")
    ];

    [Fact]
    public async Task EveryMovedFixtureKeepsItsPreviewFingerprint()
    {
        var actual = new List<(string, string)>();
        foreach (var (name, _) in Baseline)
        {
            var preview = await PreviewAsync(ManaBoxContractFixtures.Bytes(name), synced: true);
            actual.Add((name, $"fingerprint={preview.Fingerprint} sourceHash={preview.SourceHash}"));
        }

        Assert.Equal(Baseline, actual);
    }

    /// <summary>
    /// Every <c>catalog.json</c> print is in the seeded catalog with the same facts, so a
    /// client that builds its catalog from that file resolves what the web resolves.
    /// </summary>
    [Fact]
    public async Task CatalogJsonMatchesTheSeed()
    {
        var expected = ManaBoxContractFixtures.CatalogPrints;
        await using var host = await DeckCatalogTestHost.CreateAsync(fixture);
        await using var command = host.DataSource.CreateCommand("""
            SELECT p.id, p.oracle_card_id, p.name, c.name, c.face_names, p.set_code, p.collector_number,
                   array_remove(ARRAY[
                       CASE WHEN p.is_nonfoil_available THEN 'nonfoil' END,
                       CASE WHEN p.is_foil_available THEN 'foil' END,
                       CASE WHEN p.is_etched_available THEN 'etched' END], NULL)
            FROM public.catalog_prints AS p
            JOIN public.catalog_oracle_cards AS c ON c.id = p.oracle_card_id
            WHERE p.id = ANY(@ids)
            """);
        command.Parameters.AddWithValue("ids", expected.Select(static print => print.Id).ToArray());
        var seeded = new Dictionary<Guid, string>();
        await using var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);
        while (await reader.ReadAsync(TestContext.Current.CancellationToken))
        {
            seeded[reader.GetGuid(0)] = Facts(
                reader.GetGuid(1), reader.GetString(2), reader.GetString(3), reader.GetFieldValue<string[]>(4),
                reader.GetString(5), reader.GetString(6), reader.GetFieldValue<string[]>(7));
        }

        Assert.NotEmpty(expected);
        Assert.All(expected, print => Assert.Equal(
            Facts(print.OracleCardId, print.Name, print.OracleName, print.FaceNames, print.SetCode, print.CollectorNumber, print.Finishes),
            seeded.GetValueOrDefault(print.Id)));
    }

    private static string Facts(
        Guid oracleCardId,
        string name,
        string oracleName,
        IReadOnlyList<string> faceNames,
        string setCode,
        string collectorNumber,
        IReadOnlyList<string> finishes) =>
        JsonSerializer.Serialize(new { oracleCardId, name, oracleName, faceNames, setCode, collectorNumber, finishes });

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
