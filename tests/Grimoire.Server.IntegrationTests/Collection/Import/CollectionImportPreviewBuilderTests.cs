using System.Data;
using System.Data.Common;
using System.Text;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Collection.Internal.Import;
using Grimoire.Server.IntegrationTests.Persistence;

namespace Grimoire.Server.IntegrationTests.Collection.Import;

/// <summary>
/// Resolution (design Decision 4), the preview's totals and completeness, and the fingerprint
/// (Decision 6), over a stand-in catalog holding catalog-fixture prints. No database; the
/// catalog contract's own behavior is covered by the slice A PostgreSQL tests.
/// </summary>
public sealed class CollectionImportPreviewBuilderTests
{
    private const string Header =
        "Name,Set code,Set name,Collector number,Foil,Rarity,Quantity,ManaBox ID,Scryfall ID,Purchase price,Misprint,Altered,Signed,Condition,Language,Proxy,Purchase price currency,Added";

    private static readonly CatalogPrintReference BoltSta105 = new(
        Guid.Parse("b14fae63-2e82-49c1-8e62-d84a65f27479"), "Lightning Bolt", "STA", "105", true, true, true, Guid.Parse("4457ed35-7c10-48c8-9776-456485fdf070"));

    private static readonly CatalogPrintReference SnapcasterInr478 = new(
        Guid.Parse("22b36ad5-bf4d-436a-9c3c-fa4acd0052fe"), "Snapcaster Mage", "INR", "478", true, true, false, Guid.NewGuid());

    private static readonly CatalogPrintReference FireIceUma225 = new(
        Guid.Parse("3f822331-315e-4297-bb69-f1069032c6c5"), "Fire // Ice", "UMA", "225", true, true, false, Guid.NewGuid());

    private static readonly CatalogPrintReference DelverSld2367 = new(
        Guid.Parse("a808459c-f086-4cb6-a53e-4b9e196c1000"), "Delver of Secrets // Insectile Aberration", "SLD", "2367", true, true, false, Guid.NewGuid());

    private static readonly CatalogPrintReference ZilorthaIko275 = new(
        Guid.Parse("9a0639a0-c898-4a07-975c-a02bdd53175b"), "Zilortha, Strength Incarnate", "IKO", "275", true, true, false, Guid.NewGuid());

    private static readonly CatalogPrintReference BrainstormSld2491 = new(
        Guid.Parse("6b8f867d-eff5-493f-a881-bcbc4ae06b33"), "Brainstorm", "SLD", "2491", true, true, false, Guid.NewGuid());

    private static readonly CatalogPrintReference[] LedgerClerks =
    [
        .. Enumerable.Range(1, 4).Select(static index => new CatalogPrintReference(
            Guid.Parse($"30000000-0000-0000-0000-00000000070{index}"), "Ledger Clerk", "LDG", "7", true, true, false, Guid.NewGuid()))
    ];

    private static readonly StandInCatalog Catalog = new(
        [BoltSta105, SnapcasterInr478, FireIceUma225, DelverSld2367, ZilorthaIko275, BrainstormSld2491, .. LedgerClerks],
        new Dictionary<Guid, string[]> { [DelverSld2367.Id] = ["Delver of Secrets", "Insectile Aberration"], [FireIceUma225.Id] = ["Fire", "Ice"] });

    private static byte[] Fixture(params string[] path) =>
        File.ReadAllBytes(PostgreSqlFixture.FixturePath(["collection", "manabox", .. path]));

    private static Task<CollectionImportPreview> PreviewAsync(byte[] upload, StandInCatalog? catalog = null) =>
        new CollectionImportPreviewBuilder(new CollectionImportResolver(catalog ?? Catalog))
            .BuildAsync(CollectionImportParser.Parse(upload), NoTransaction.Instance, TestContext.Current.CancellationToken);

    private static Task<CollectionImportPreview> PreviewAsync(string text, StandInCatalog? catalog = null) =>
        PreviewAsync(Encoding.UTF8.GetBytes(text), catalog);

    private static string Row(string name, string set, string number, string scryfallId, string foil = "normal", string quantity = "1", string language = "en") =>
        $"{name},{set},Set,{number},{foil},rare,{quantity},1,{scryfallId},1.00,false,false,false,near_mint,{language},false,USD,2026-11-30";

    private static string[] Issues(CollectionImportPreview preview) =>
        [.. preview.Issues.Select(static issue => issue.LineNumber is { } line ? $"{line}:{issue.Code}" : issue.Code)];

    [Fact]
    public async Task ACollectionExportResolvesEveryRowByScryfallId()
    {
        var preview = await PreviewAsync(Fixture("collection-export.csv"));

        Assert.True(preview.Complete);
        Assert.All(preview.Rows, static row => Assert.Equal(CollectionImportRowStatus.Importable, row.Status));
        Assert.Equal(
            [BoltSta105.Id, SnapcasterInr478.Id, FireIceUma225.Id, DelverSld2367.Id, ZilorthaIko275.Id],
            preview.Rows.Select(static row => row.Print!.Id));
        Assert.Equal(["5:attribute_not_recorded"], Issues(preview));
        Assert.Equal(new CollectionImportTotals(5, 5, 0, 8, 5), preview.Totals);
    }

    [Fact]
    public async Task TheScryfallIdIsAuthoritativeOverTheRowsName()
    {
        var preview = await PreviewAsync($"{Header}\n{Row("Blitzschlag", "XXX", "1", BoltSta105.Id.ToString())}\n");

        var row = Assert.Single(preview.Rows);
        Assert.Equal(BoltSta105, row.Print);
        Assert.Empty(preview.Issues);
    }

    [Fact]
    public async Task ForeignRowsResolveByEnglishNameAndSkipByLocalizedName()
    {
        var preview = await PreviewAsync(Fixture("foreign-rows.csv"));

        Assert.Equal(
            ["2:Importable:b14fae63-2e82-49c1-8e62-d84a65f27479", "3:Skipped:none", "4:Importable:22b36ad5-bf4d-436a-9c3c-fa4acd0052fe"],
            preview.Rows.Select(static row => $"{row.LineNumber}:{row.Status}:{row.Print?.Id.ToString() ?? "none"}"));
        Assert.Equal(
            ["2:scryfall_id_not_in_catalog", "2:language_not_recorded", "3:print_name_mismatch", "4:language_not_recorded"],
            Issues(preview));
        Assert.True(preview.Complete);
    }

    [Fact]
    public async Task RowErrorsSkipTheirRowsInTheSpecifiedOrder()
    {
        var preview = await PreviewAsync(Fixture("row-errors.csv"));

        Assert.Equal(
            ["2:malformed_row", "3:invalid_quantity", "4:invalid_finish", "5:invalid_condition", "6:print_not_found",
             "7:ambiguous_print", "8:print_name_mismatch", "9:finish_unavailable"],
            Issues(preview));
        Assert.Equal(CollectionImportRowStatus.Importable, preview.Rows[^1].Status);
        Assert.Equal(new CollectionImportTotals(9, 1, 8, 1, 1), preview.Totals);
        Assert.True(preview.Complete);
    }

    [Fact]
    public async Task AFinishUnavailableRowKeepsItsPrint()
    {
        var preview = await PreviewAsync($"{Header}\n{Row("Fire // Ice", "UMA", "225", FireIceUma225.Id.ToString(), foil: "etched")}\n{Row("Bolt", "STA", "105", BoltSta105.Id.ToString())}\n");

        Assert.Equal(FireIceUma225, preview.Rows[0].Print);
        Assert.Equal(CollectionImportRowStatus.Skipped, preview.Rows[0].Status);
    }

    [Theory]
    [InlineData("Fire // Ice")]
    [InlineData("fire  //  ice")]
    [InlineData("Ice")]
    public async Task KeyResolutionUsesTheCatalogsNameDecision(string name)
    {
        var preview = await PreviewAsync($"{Header}\n{Row(name, "uma", "#225", "")}\n");

        Assert.Equal(FireIceUma225, Assert.Single(preview.Rows).Print);
        Assert.Empty(preview.Issues);
    }

    [Theory]
    [InlineData("not-a-uuid")]
    [InlineData("b14fae632e8249c18e62d84a65f27479")]
    [InlineData("00000000-dead-4000-8000-000000000000")]
    public async Task AScryfallIdTheCatalogLacksFallsBackToTheKeyWithAWarning(string scryfallId)
    {
        var preview = await PreviewAsync($"{Header}\n{Row("Lightning Bolt", "STA", "105", scryfallId)}\n");

        Assert.Equal(BoltSta105, Assert.Single(preview.Rows).Print);
        Assert.Equal(["2:scryfall_id_not_in_catalog"], Issues(preview));
    }

    [Fact]
    public async Task TheCatalogIsAskedOnceWithEveryIdentifierAndKey()
    {
        var catalog = Catalog.Fresh();
        await PreviewAsync(Fixture("row-errors.csv"), catalog);

        var call = Assert.Single(catalog.Calls);
        Assert.Equal(new HashSet<Guid> { FireIceUma225.Id, SnapcasterInr478.Id }, call.Ids.ToHashSet());
        Assert.Equal(["ZZZ|999", "LDG|7", "INR|478", "UMA|225", "INR|478"], call.Keys.Select(static key => $"{key.SetCode}|{key.CollectorNumber}"));
    }

    [Fact]
    public async Task ACatalogThatIsNotSyncedResolvesNoRow()
    {
        var preview = await PreviewAsync(Fixture("collection-export.csv"), Catalog.NotSynced());

        Assert.Equal([CollectionImportIssues.CatalogNotSynced], Issues(preview));
        Assert.Empty(preview.Rows);
        Assert.False(preview.Complete);
    }

    [Fact]
    public async Task AFileLevelParseProblemNeverAsksTheCatalog()
    {
        var catalog = Catalog.Fresh();
        var preview = await PreviewAsync(Fixture("malformed", "dragon-shield.csv"), catalog);

        Assert.Empty(catalog.Calls);
        Assert.Equal([CollectionImportIssues.UnsupportedCsvHeader], Issues(preview));
        Assert.False(preview.Complete);
        Assert.Equal(new CollectionImportTotals(0, 0, 0, 0, 0), preview.Totals);
    }

    [Fact]
    public async Task EverySkippedRowIsNoImportableRowsAndListsTheRows()
    {
        var preview = await PreviewAsync($"{Header}\n{Row("Bolt", "ZZZ", "1", "")}\n{Row("Bolt", "ZZZ", "2", "")}\n");

        Assert.Equal([CollectionImportIssues.NoImportableRows, "2:print_not_found", "3:print_not_found"], Issues(preview));
        Assert.Equal(2, preview.Rows.Count);
        Assert.False(preview.Complete);
    }

    [Fact]
    public async Task MoreThanTwentyFiveThousandCopiesIsImportTooLarge()
    {
        var five = string.Concat(Enumerable.Repeat($"{Row("Bolt", "STA", "105", BoltSta105.Id.ToString(), quantity: "5000")}\n", 5));

        var atLimit = await PreviewAsync($"{Header}\n{five}");
        var over = await PreviewAsync($"{Header}\n{five}{Row("Bolt", "STA", "105", BoltSta105.Id.ToString())}\n");

        Assert.True(atLimit.Complete);
        Assert.Equal(25_000, atLimit.Totals.CopiesToAdd);
        Assert.Equal(1, atLimit.Totals.ImportGroups);
        Assert.False(over.Complete);
        Assert.Equal(CollectionImportIssues.ImportTooLarge, over.Issues[0].Code);
        Assert.Equal(6, over.Rows.Count);
    }

    [Fact]
    public async Task ImportGroupsCountDistinctPrintFinishAndCondition()
    {
        var preview = await PreviewAsync(
            $"{Header}\n{Row("Bolt", "STA", "105", BoltSta105.Id.ToString())}\n{Row("Bolt", "STA", "105", BoltSta105.Id.ToString(), quantity: "3")}\n" +
            $"{Row("Bolt", "STA", "105", BoltSta105.Id.ToString(), foil: "foil")}\n{Row("Brainstorm", "SLD", "2491", BrainstormSld2491.Id.ToString())}\n");

        Assert.Equal(new CollectionImportTotals(4, 4, 0, 6, 3), preview.Totals);
    }

    // Fingerprint

    [Fact]
    public async Task TheFingerprintIsStableAcrossPreviewsAndNewlineStyles()
    {
        var text = $"{Header}\n{Row("Bolt", "STA", "105", BoltSta105.Id.ToString())}\n{Row("Bolt", "ZZZ", "1", "")}\n";

        var first = await PreviewAsync(text);
        var again = await PreviewAsync(text);
        var crlf = await PreviewAsync(text.Replace("\n", "\r\n", StringComparison.Ordinal));

        Assert.Matches("^[0-9a-f]{64}$", first.Fingerprint);
        Assert.Equal(first.Fingerprint, again.Fingerprint);
        Assert.Equal(first.Fingerprint, crlf.Fingerprint);

        var withMark = await PreviewAsync([0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(text)]);
        var withMarkAgain = await PreviewAsync([0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(text)]);
        Assert.True(withMark.Complete);
        Assert.Equal(withMark.Fingerprint, withMarkAgain.Fingerprint);
    }

    [Fact]
    public void TheFingerprintChangesWithEachCanonicalField()
    {
        var row = new CollectionImportRow(2, CollectionImportRowStatus.Importable, "Bolt", "STA", "105", BoltSta105, "nonfoil", "near_mint", 1);
        var issue = CollectionImportIssues.RowWarning(CollectionImportIssues.LanguageNotRecorded, 2);
        var baseline = CollectionImportFingerprint.Compute("hash", true, [row], [issue]);

        string[] variants =
        [
            CollectionImportFingerprint.Compute("other", true, [row], [issue]),
            CollectionImportFingerprint.Compute("hash", false, [row], [issue]),
            CollectionImportFingerprint.Compute("hash", true, [row with { LineNumber = 3 }], [issue]),
            CollectionImportFingerprint.Compute("hash", true, [row with { Status = CollectionImportRowStatus.Skipped }], [issue]),
            CollectionImportFingerprint.Compute("hash", true, [row with { Print = BoltSta105 with { Id = SnapcasterInr478.Id } }], [issue]),
            CollectionImportFingerprint.Compute("hash", true, [row with { Print = BoltSta105 with { Name = "Lightning Bolt!" } }], [issue]),
            CollectionImportFingerprint.Compute("hash", true, [row with { Print = BoltSta105 with { SetCode = "STX" } }], [issue]),
            CollectionImportFingerprint.Compute("hash", true, [row with { Print = BoltSta105 with { CollectorNumber = "105a" } }], [issue]),
            CollectionImportFingerprint.Compute("hash", true, [row with { Print = null }], [issue]),
            CollectionImportFingerprint.Compute("hash", true, [row with { Finish = "foil" }], [issue]),
            CollectionImportFingerprint.Compute("hash", true, [row with { Condition = "mint" }], [issue]),
            CollectionImportFingerprint.Compute("hash", true, [row with { Copies = 2 }], [issue]),
            CollectionImportFingerprint.Compute("hash", true, [row with { Copies = null }], [issue]),
            CollectionImportFingerprint.Compute("hash", true, [row], [issue with { Severity = CollectionImportIssueSeverity.Error }]),
            CollectionImportFingerprint.Compute("hash", true, [row], [issue with { Code = "other" }]),
            CollectionImportFingerprint.Compute("hash", true, [row], [issue with { LineNumber = null }]),
            CollectionImportFingerprint.Compute("hash", true, [row], []),
            CollectionImportFingerprint.Compute("hash", true, [], [issue])
        ];

        Assert.All(variants, variant => Assert.NotEqual(baseline, variant));
        Assert.Equal(variants.Length, variants.Distinct().Count());
    }

    [Fact]
    public void TheFingerprintIgnoresMessagesDetailsAndSourceFields()
    {
        var row = new CollectionImportRow(2, CollectionImportRowStatus.Importable, "Bolt", "STA", "105", BoltSta105, "nonfoil", "near_mint", 1);
        var issue = CollectionImportIssues.RowWarning(CollectionImportIssues.LanguageNotRecorded, 2);
        var baseline = CollectionImportFingerprint.Compute("hash", true, [row], [issue]);

        Assert.Equal(baseline, CollectionImportFingerprint.Compute(
            "hash",
            true,
            [row with { SourceName = "Blitzschlag", SourceSetCode = "sta", SourceCollectorNumber = "#105" }],
            [issue with { Message = "other", Details = CollectionImportIssues.Details(("language", "de")) }]));
    }

    /// <summary>
    /// A catalog stand-in that matches keys as the slice A contract does for these prints:
    /// set code uppercased, collector number lowercased with leading <c>#</c> removed, and
    /// names compared case-insensitively with whitespace collapsed against the card name and
    /// face names.
    /// </summary>
    private sealed class StandInCatalog(
        IReadOnlyList<CatalogPrintReference> prints,
        IReadOnlyDictionary<Guid, string[]> faceNames,
        bool synced = true) : ICatalogPrintLookup
    {
        public List<(IReadOnlyCollection<Guid> Ids, IReadOnlyList<CatalogImportPrintKey> Keys)> Calls { get; } = [];

        public StandInCatalog Fresh() => new(prints, faceNames, synced);

        public StandInCatalog NotSynced() => new(prints, faceNames, synced: false);

        public Task<CatalogImportPrintResolution> ResolveForImportAsync(
            IReadOnlyCollection<Guid> printIds,
            IReadOnlyList<CatalogImportPrintKey> keys,
            DbTransaction transaction,
            CancellationToken cancellationToken)
        {
            Calls.Add((printIds, keys));
            if (!synced)
            {
                return Task.FromResult<CatalogImportPrintResolution>(new CatalogImportPrintResolution.CatalogNotSynced());
            }

            var byId = prints.Where(print => printIds.Contains(print.Id)).ToDictionary(static print => print.Id);
            var matches = keys.Select(key => (IReadOnlyList<CatalogImportKeyMatch>)
            [
                .. prints
                    .Where(print => print.SetCode.Equals(key.SetCode.Trim(), StringComparison.OrdinalIgnoreCase) &&
                                    print.CollectorNumber.Equals(key.CollectorNumber.Trim().TrimStart('#'), StringComparison.OrdinalIgnoreCase))
                    .OrderBy(static print => print.Id.ToString())
                    .Select(print => new CatalogImportKeyMatch(print, Names(print).Contains(Normalize(key.Name))))
            ]).ToList();
            return Task.FromResult<CatalogImportPrintResolution>(new CatalogImportPrintResolution.Resolved(byId, matches));
        }

        public Task<CatalogPrintReference?> ResolveForReferenceAsync(Guid printId, DbTransaction transaction, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IReadOnlyDictionary<Guid, CatalogPrintValuationInputs>> GetValuationInputsAsync(
            IReadOnlyCollection<Guid> printIds,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IReadOnlyDictionary<Guid, CatalogPrintExportLabels>> GetExportLabelsAsync(
            IReadOnlyCollection<Guid> printIds,
            DbTransaction transaction,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        private IEnumerable<string> Names(CatalogPrintReference print) =>
            new[] { print.Name }.Concat(faceNames.GetValueOrDefault(print.Id) ?? []).Select(Normalize);

        private static string Normalize(string name) =>
            string.Join(' ', name.Split(' ', StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant();
    }

    /// <summary>A transaction the stand-in catalog never uses.</summary>
    private sealed class NoTransaction : DbTransaction
    {
        public static readonly NoTransaction Instance = new();

        public override IsolationLevel IsolationLevel => IsolationLevel.RepeatableRead;

        protected override DbConnection? DbConnection => null;

        public override void Commit() => throw new NotSupportedException();

        public override void Rollback() => throw new NotSupportedException();
    }
}
