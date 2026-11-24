using System.Text;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Decks.Internal.Construction;
using Grimoire.Server.Features.Decks.Internal.Import.Parsing;
using Grimoire.Server.Features.Decks.Internal.Import.Preview;
using Grimoire.Server.IntegrationTests.Decks.Construction;
using Grimoire.Server.IntegrationTests.Persistence;
using static Grimoire.Server.IntegrationTests.Decks.Construction.DeckCards;
using static Grimoire.Server.IntegrationTests.Decks.Construction.DeckServicesTestHost;

namespace Grimoire.Server.IntegrationTests.Decks.Import;

/// <summary>
/// Import preview through the import service as the web role: the complete preview and its
/// fields, owner scope, every blocking and warning issue with its message, line, and details,
/// the assembly order, the quantity bound, the integrity union, and the fingerprints.
/// </summary>
[Collection(DeckImportPostgreSqlTestGroup.Name)]
public sealed class DeckImportPreviewTests(PostgreSqlFixture fixture)
{
    [Fact]
    public async Task ACompletePreviewIsGeneratedWhileTheDeckStaysUnchanged()
    {
        await using var host = await CreateAsync(fixture);
        var owner = await host.NewUserAsync();
        var deckId = await host.CreateDeckAsync(owner);
        await host.PutEntryAsync(owner, deckId, "mainboard", LightningBolt, 1);
        var before = await host.ConstructionAsync(owner, deckId);
        const string Text = "4 Lightning Bolt\r\n2 Island\r\n";
        var mark = host.Mark();

        var preview = await host.PreviewAsync(owner, deckId, DeckImportMode.MergeAdd, Text);

        Assert.Equal(DeckImportMode.MergeAdd, preview.Mode);
        Assert.Equal("4 Lightning Bolt\n2 Island\n", preview.SourceText);
        Assert.Matches("^[0-9a-f]{64}$", preview.SourceHash);
        Assert.Matches("^[0-9a-f]{64}$", preview.PreviewFingerprint);
        Assert.Equal(before.ContentFingerprint, preview.DeckFingerprint);
        Assert.True(preview.Complete);
        Assert.Empty(preview.Issues);
        Assert.Equal(
            [(1, DeckSection.Mainboard, 4, "Lightning Bolt", DeckCatalogResolutionStatus.Resolved, (Guid?)LightningBolt), (2, DeckSection.Mainboard, 2, "Island", DeckCatalogResolutionStatus.Resolved, Island)],
            preview.Rows.Select(static row => (row.LineNumber, row.Section, (int)row.Quantity, row.Name, row.Status, row.OracleCard?.Id)));
        Assert.Equal("insert 1, update 1, delete 0, commanders +0 -0, touched mainboard", Summary(preview.MutationSummary));
        Assert.Equal(Shape(before), Shape(await host.ConstructionAsync(owner, deckId)));

        var previewed = host.Event(1850, mark);
        Assert.Equal(
            ("deck_import", "complete", "merge_add", "text", 2, 0, 0),
            (previewed["route"], previewed["outcome"], previewed["mode"], previewed["source"], previewed["rowCount"], previewed["errorCount"], previewed["warningCount"]));
        Assert.Equal([1850], host.EventIds(mark));

        mark = host.Mark();
        var fromFile = await host.PreviewAsync(owner, deckId, DeckImportMode.MergeAdd, Text, DeckImportSource.File);
        Assert.Equal(preview.PreviewFingerprint, fromFile.PreviewFingerprint);
        Assert.Equal("file", host.Event(1850, mark)["source"]);
    }

    [Fact]
    public async Task AnotherUsersDeckIsNotFoundAndEmitsNothing()
    {
        await using var host = await CreateAsync(fixture);
        var owner = await host.NewUserAsync();
        var other = await host.NewUserAsync();
        var deckId = await host.CreateDeckAsync(owner);
        var mark = host.Mark();

        Assert.IsType<DeckImportPreviewOutcome.NotFound>(await host.Import.PreviewAsync(
            other,
            deckId,
            DeckImportMode.ReplaceAll,
            Encoding.UTF8.GetBytes("1 Island"),
            DeckImportSource.Text,
            Cancellation));
        Assert.IsType<DeckImportPreviewOutcome.NotFound>(await host.Import.PreviewAsync(
            owner,
            Guid.NewGuid(),
            DeckImportMode.ReplaceAll,
            Encoding.UTF8.GetBytes("1 Island"),
            DeckImportSource.Text,
            Cancellation));
        Assert.Empty(host.EventIds(mark));
    }

    public static TheoryData<string, string, string[], bool> IssueCases => new()
    {
        { "commander", "1 Nonexistent Relic of Nowhere", ["error:unresolved_card@1:No local catalog card matched the imported card name."], false },
        { "commander", "1 Lightning Bolt (CMD) 269", ["error:unresolved_card@1:No local catalog card matched the imported name and print hint."], false },
        { "commander", "1 Glimmer", ["error:ambiguous_card@1:Multiple local catalog cards matched the imported card name."], false },
        { "commander", "1 Twin Sentry (GLM) 9", ["error:ambiguous_card@1:Multiple local catalog cards matched the imported print hint."], false },
        { "commander", "", ["error:empty_import@-:Paste or upload at least one deck-list card row."], false },
        { "commander", "# only a comment\n\nName: Nothing\n", ["error:empty_import@-:Paste or upload at least one deck-list card row."], false },
        { "commander", "not a card line", ["error:invalid_line@1:Line must look like '<quantity> <card name>'."], false },
        { "commander", "Companion\n1 Island", ["warning:companion_as_sideboard@2:Companion header was imported as sideboard because companion rules are not modeled here."], true },
        { "commander", "1 Island (LEA)", ["warning:set_without_collector@1:Set code was ignored because no collector number was provided."], true },
        { "commander", "1 Hollow Lantern (GLM) 12a", [], true },
        { "modern", "Commander\n1 Krenko, Mob Boss\n\n4 Lightning Bolt", ["error:commander_import_not_supported@-:Commander headers can only be imported into Commander decks."], false },
        { "commander", "Commander\n1 Krenko, Mob Boss\n\n1 Krenko, Mob Boss", ["error:commander_entry_duplicate@-:A card cannot be imported as both a commander and a deck entry."], false },
        { "commander", "Commander\n99999999999999999999 Krenko, Mob Boss", [], true }
    };

    [Theory]
    [MemberData(nameof(IssueCases))]
    public async Task EachIssueCarriesItsSeverityLineAndMessage(string format, string text, string[] issues, bool complete)
    {
        await using var host = await CreateAsync(fixture);
        var owner = await host.NewUserAsync();
        var deckId = await host.CreateDeckAsync(owner, format: format);

        var preview = await host.PreviewAsync(owner, deckId, DeckImportMode.ReplaceAll, text);

        Assert.Equal(issues, preview.Issues.Select(Describe));
        Assert.Equal(complete, preview.Complete);
        Assert.All(
            preview.Issues.Where(static issue => issue.Code is not ("commander_entry_duplicate" or "commander_import_not_supported")),
            static issue => Assert.Empty(issue.Details));
    }

    [Fact]
    public async Task IssueDetailsNameTheFormatAndTheSortedDuplicatedCards()
    {
        await using var host = await CreateAsync(fixture);
        var owner = await host.NewUserAsync();
        var modern = await host.CreateDeckAsync(owner, format: "modern");
        var commander = await host.CreateDeckAsync(owner);

        var unsupported = Assert.Single((await host.PreviewAsync(owner, modern, DeckImportMode.MergeAdd, "Commander\n1 Krenko, Mob Boss")).Issues);
        Assert.Equal(new Dictionary<string, string> { ["format"] = "modern" }, unsupported.Details);

        var duplicate = Assert.Single((await host.PreviewAsync(
            owner,
            commander,
            DeckImportMode.ReplaceAll,
            "Commander\n1 Thrasios, Triton Hero\n1 Krenko, Mob Boss\n\n1 Krenko, Mob Boss\n1 Thrasios, Triton Hero")).Issues);
        Assert.Equal(
            new Dictionary<string, string> { ["oracle_card_ids"] = "3d867016-2601-4a37-a73d-308898d3bd37,68418069-f615-40ef-ae0d-764192acae00" },
            duplicate.Details);
    }

    [Fact]
    public async Task ResolvedRowsKeepTheirPrintCandidatesAndWarnings()
    {
        await using var host = await CreateAsync(fixture);
        var owner = await host.NewUserAsync();
        var deckId = await host.CreateDeckAsync(owner);

        var preview = await host.PreviewAsync(
            owner,
            deckId,
            DeckImportMode.ReplaceAll,
            "1 Command Tower (CMD) 269\n1 Hollow Lantern (GLM) 12a\n1 Glimmer\n1 Island (LEA)");

        Assert.Equal(CommandTowerCmd, preview.Rows[0].CatalogPrintId);
        Assert.Equal(("CMD", "269"), (preview.Rows[0].SetCode, preview.Rows[0].CollectorNumber));
        Assert.Equal(HollowLantern, preview.Rows[1].OracleCard!.Id);
        Assert.Equal(["multiple_prints_same_oracle"], preview.Rows[1].Warnings);
        Assert.Equal(
            ["Glimmer", "Gloam // Glimmer"],
            preview.Rows[2].Candidates.Select(static candidate => candidate.Name));
        Assert.Null(preview.Rows[2].OracleCard);
        Assert.Equal(["set_without_collector"], preview.Rows[3].Warnings);
        Assert.Null(preview.Rows[3].CatalogPrintId);
        Assert.Equal(["warning:set_without_collector@4", "error:ambiguous_card@3"], preview.Issues.Select(static issue => Code(issue)));
    }

    [Fact]
    public async Task AParseErrorSkipsResolutionAndListsEachParseErrorOnce()
    {
        await using var host = await CreateAsync(fixture);
        var owner = await host.NewUserAsync();
        var deckId = await host.CreateDeckAsync(owner);
        var mark = host.Mark();

        var preview = await host.PreviewAsync(owner, deckId, DeckImportMode.MergeAdd, "4 Lightning Bolt\nbad line\n1 Island (LEA)\nalso bad\n");

        Assert.Empty(preview.Rows);
        Assert.False(preview.Complete);
        Assert.Equal(
            ["error:invalid_line@2", "error:invalid_line@4", "warning:set_without_collector@3"],
            preview.Issues.Select(static issue => Code(issue)));
        Assert.Equal("insert 0, update 0, delete 0, commanders +0 -0, touched ", Summary(preview.MutationSummary));
        var previewed = host.Event(1850, mark);
        Assert.Equal(("incomplete", 0, 2, 1), (previewed["outcome"], previewed["rowCount"], previewed["errorCount"], previewed["warningCount"]));
    }

    [Fact]
    public async Task AnUploadThatIsNotUtf8PreviewsIncomplete()
    {
        await using var host = await CreateAsync(fixture);
        var owner = await host.NewUserAsync();
        var deckId = await host.CreateDeckAsync(owner);

        var outcome = await host.Import.PreviewAsync(
            owner,
            deckId,
            DeckImportMode.ReplaceAll,
            new byte[] { 0x31, 0x20, 0xC3, 0x28 },
            DeckImportSource.File,
            Cancellation);

        var preview = Assert.IsType<DeckImportPreviewOutcome.Previewed>(outcome).Preview;
        Assert.Null(preview.SourceText);
        Assert.False(preview.Complete);
        Assert.Equal(["error:invalid_encoding@-"], preview.Issues.Select(static issue => Code(issue)));
    }

    [Fact]
    public async Task OversizedInputPreviewsIncompleteWithInputTooLarge()
    {
        await using var host = await CreateAsync(fixture);
        var owner = await host.NewUserAsync();
        var deckId = await host.CreateDeckAsync(owner);

        var preview = await host.PreviewAsync(owner, deckId, DeckImportMode.ReplaceAll, new string('x', DeckImportTextParser.MaxBytes + 1));

        Assert.False(preview.Complete);
        Assert.Equal(["error:input_too_large@-"], preview.Issues.Select(static issue => Code(issue)));
    }

    public static TheoryData<string, string, string[]> QuantityCases => new()
    {
        { "replace_all", "2147483648 Island", ["error:quantity_too_large@1"] },
        { "replace_all", "2147483647 Island", [] },
        { "replace_all", "1073741824 Island\n1 Lightning Bolt\n1073741824 Island", ["error:quantity_too_large@1"] },
        { "replace_all", "1073741824 Island\nSideboard\n1073741824 Island", [] },
        { "merge_add", "1 Island", ["error:quantity_too_large@1"] },
        { "merge_add", "1 Island (LEA) 288", [] },
        { "replace_touched_sections", "1 Island", [] },
        { "replace_all", "1 Island (LEA)\n2147483648 Island\n1 Nonexistent Relic of Nowhere\n99999999999 Lightning Bolt", ["warning:set_without_collector@1", "error:unresolved_card@3", "error:quantity_too_large@1", "error:quantity_too_large@4"] },
        { "replace_all", "Commander\n99999999999 Krenko, Mob Boss", [] }
    };

    [Theory]
    [MemberData(nameof(QuantityCases))]
    public async Task QuantitiesBeyondTheColumnAreBoundedAfterResolution(string mode, string text, string[] issues)
    {
        await using var host = await CreateAsync(fixture);
        var owner = await host.NewUserAsync();
        var deckId = await host.CreateDeckAsync(owner);
        await host.PutEntryAsync(owner, deckId, "mainboard", Island, int.MaxValue);
        Assert.True(DeckImportModeTokens.TryParse(mode, out var parsed));

        var preview = await host.PreviewAsync(owner, deckId, parsed, text);

        Assert.Equal(issues, preview.Issues.Select(static issue => Code(issue)));
        Assert.Equal(!issues.Any(static issue => issue.StartsWith("error", StringComparison.Ordinal)), preview.Complete);
        Assert.All(
            preview.Issues.Where(static issue => issue.Code == "quantity_too_large"),
            static issue => Assert.Equal("Quantity must be at most 2,147,483,647.", issue.Message));
    }

    [Fact]
    public async Task IntegrityIssuesComeFirstAndTheUnionKeepsCrossStoreReplacementUnsupported()
    {
        await using var host = await CreateAsync(fixture);
        var owner = await host.NewUserAsync();
        var modern = await host.CreateDeckAsync(owner, format: "modern");

        var preview = await host.PreviewAsync(
            owner,
            modern,
            DeckImportMode.ReplaceAll,
            "Commander\n1 Krenko, Mob Boss\n\n1 Krenko, Mob Boss\n1 Nonexistent Relic of Nowhere");
        Assert.Equal(
            ["error:commander_entry_duplicate@-", "error:commander_import_not_supported@-", "error:unresolved_card@5"],
            preview.Issues.Select(static issue => Code(issue)));

        var deckId = await host.CreateDeckAsync(owner);
        await host.PutEntryAsync(owner, deckId, "sideboard", SolRing, 1);
        await host.DesignateAsync(owner, deckId, Atraxa);
        foreach (var mode in new[] { DeckImportMode.ReplaceAll, DeckImportMode.ReplaceTouchedSections, DeckImportMode.MergeAdd })
        {
            var toCommander = await host.PreviewAsync(owner, deckId, mode, "Commander\n1 Sol Ring");
            Assert.Equal(["error:commander_entry_duplicate@-"], toCommander.Issues.Select(static issue => Code(issue)));
            Assert.Equal(SolRing.ToString(), toCommander.Issues[0].Details["oracle_card_ids"]);
            Assert.False(toCommander.Complete);

            var toEntry = await host.PreviewAsync(owner, deckId, mode, "1 Atraxa, Praetors' Voice");
            Assert.Equal(Atraxa.ToString(), Assert.Single(toEntry.Issues).Details["oracle_card_ids"]);
            Assert.False(toEntry.Complete);
        }
    }

    [Fact]
    public async Task TheCatalogNotReadyYieldsNoResolvedRow()
    {
        var parse = DeckImportTextParser.Parse("1 Island\n2 Lightning Bolt"u8);

        var plan = DeckImportPreviewBuilder.Assemble(
            DeckImportMode.ReplaceAll,
            parse,
            new DeckCatalogResolutionResult.CatalogNotSynced(),
            "commander",
            DeckContent.Empty);

        Assert.Empty(plan.Preview.Rows);
        Assert.Empty(plan.Entries);
        Assert.False(plan.Preview.Complete);
        Assert.Equal(
            ["error:catalog_not_synced@-:The local MTG catalog must be synced before deck imports can be resolved."],
            plan.Preview.Issues.Select(Describe));
        await Task.CompletedTask;
    }

    [Fact]
    public async Task FingerprintsFollowTheModeTextAndDeck()
    {
        await using var host = await CreateAsync(fixture);
        var owner = await host.NewUserAsync();
        var deckId = await host.CreateDeckAsync(owner);

        var first = await host.PreviewAsync(owner, deckId, DeckImportMode.MergeAdd, "1 Island");
        var again = await host.PreviewAsync(owner, deckId, DeckImportMode.MergeAdd, "1 Island");
        var otherMode = await host.PreviewAsync(owner, deckId, DeckImportMode.ReplaceAll, "1 Island");
        var otherText = await host.PreviewAsync(owner, deckId, DeckImportMode.MergeAdd, "2 Island");
        await host.PutEntryAsync(owner, deckId, "maybeboard", Forest, 1);
        var otherDeck = await host.PreviewAsync(owner, deckId, DeckImportMode.MergeAdd, "1 Island");

        Assert.Equal(first.PreviewFingerprint, again.PreviewFingerprint);
        Assert.Equal(first.DeckFingerprint, otherMode.DeckFingerprint);
        Assert.Equal(
            5,
            new[] { first, otherMode, otherText, otherDeck }.Select(static preview => preview.PreviewFingerprint).Append(otherDeck.DeckFingerprint).Distinct().Count());
        Assert.NotEqual(first.DeckFingerprint, otherDeck.DeckFingerprint);
    }

    internal static string Summary(DeckImportMutationSummary summary) =>
        $"insert {summary.EntriesToInsert}, update {summary.EntriesToUpdate}, delete {summary.EntriesToDelete}, " +
        $"commanders +{summary.CommandersToInsert} -{summary.CommandersToDelete}, touched " +
        string.Join(",", summary.TouchedSections.Select(DeckConstructionTokens.ToToken));

    internal static string Code(DeckImportIssue issue) =>
        $"{(issue.Severity == DeckImportIssueSeverity.Error ? "error" : "warning")}:{issue.Code}@{issue.LineNumber?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "-"}";

    private static string Describe(DeckImportIssue issue) => $"{Code(issue)}:{issue.Message}";
}
