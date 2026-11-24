using Grimoire.Server.Features.Decks.Internal.Construction;
using Grimoire.Server.Features.Decks.Internal.Import.Parsing;
using Grimoire.Server.Features.Decks.Internal.Import.Preview;
using Grimoire.Server.IntegrationTests.Decks.Construction;
using Grimoire.Server.IntegrationTests.Persistence;
using static Grimoire.Server.IntegrationTests.Decks.Construction.DeckCards;
using static Grimoire.Server.IntegrationTests.Decks.Construction.DeckServicesTestHost;

namespace Grimoire.Server.IntegrationTests.Decks.Import;

/// <summary>
/// Deck creation with import text: one transaction that inserts the deck and applies the
/// text as <c>replace_all</c>, rolled back whole when the preview is incomplete, stale, or the
/// retry deadlocks again, each with its events.
/// </summary>
[Collection(DeckImportPostgreSqlTestGroup.Name)]
public sealed class DeckCreateWithImportTests(PostgreSqlFixture fixture)
{
    [Fact]
    public async Task ValidImportTextCreatesTheDeckAndItsConstructionTogether()
    {
        await using var host = await CreateAsync(fixture);
        var owner = await host.NewUserAsync();
        var mark = host.Mark();

        var outcome = await host.Construction.CreateAsync(
            owner,
            new DeckCreateRequest("  Krenko Goblins ", null, null, "Commander\n1 Krenko, Mob Boss\n\n4 Lightning Bolt\n2 Island\n2 Lightning Bolt"),
            Cancellation);

        var workspace = Assert.IsType<DeckConstructionOutcome.Created>(outcome).Workspace;
        Assert.Equal(("Krenko Goblins", "commander"), (workspace.Deck.Name, workspace.Deck.Format));
        var construction = await host.ConstructionAsync(owner, workspace.Deck.Id);
        Assert.Equal(
            DeckImportApplyTests.Expect([("mainboard", LightningBolt, null, 6), ("mainboard", Island, null, 2)], [(0, Krenko, null)]),
            Shape(construction));
        Assert.Equal(construction.ContentFingerprint, workspace.DeckFingerprint);
        Assert.Equal(new DateTime(2026, 11, 24, 12, 0, 0, DateTimeKind.Utc), construction.InsertedAt);
        Assert.Equal(construction.InsertedAt, Assert.Single(construction.Commanders).InsertedAt);

        Assert.Equal([1850, 1820, 1851], host.EventIds(mark));
        var previewed = host.Event(1850, mark);
        Assert.Equal(("complete", "replace_all", "create", 4), (previewed["outcome"], previewed["mode"], previewed["source"], previewed["rowCount"]));
        Assert.Equal(true, host.Event(1820, mark)["withImport"]);
        var applied = host.Event(1851, mark);
        Assert.Equal(
            ("create", "replace_all", 3, 0, 0),
            (applied["operation"], applied["mode"], applied["inserted"], applied["updated"], applied["deleted"]));
    }

    [Fact]
    public async Task BlankImportTextCreatesAnEmptyDeckWithoutAnImport()
    {
        await using var host = await CreateAsync(fixture);
        var owner = await host.NewUserAsync();
        var mark = host.Mark();

        var deckId = await host.CreateDeckAsync(owner, importText: " \n\t\n");

        Assert.Equal(" || ", Shape(await host.ConstructionAsync(owner, deckId)));
        Assert.Equal([1820], host.EventIds(mark));
        Assert.Equal(false, host.Event(1820, mark)["withImport"]);
    }

    [Fact]
    public async Task ThePreviewedEventTimesOnlyThePreviewBuild()
    {
        await using var host = await CreateAsync(fixture);
        var owner = await host.NewUserAsync();
        var hold = TimeSpan.FromMilliseconds(1500);
        host.Faults.Run(
            DeckConstructionFaultPoint.BeforeCommit,
            DeckMutationKind.CreateWithImport,
            1,
            async token => await Task.Delay(hold, token));
        var mark = host.Mark();

        await host.CreateDeckAsync(owner, importText: "1 Island");

        Assert.True((double)host.Event(1850, mark)["elapsedMs"]! < hold.TotalMilliseconds);
        Assert.True((double)host.Event(1851, mark)["elapsedMs"]! >= hold.TotalMilliseconds);
    }

    public static TheoryData<string, string, string[]> IncompleteCases => new()
    {
        { "commander", "1 Nonexistent Relic of Nowhere\n1 Island", ["unresolved_card"] },
        { "commander", "not a card line", ["invalid_line"] },
        { "commander", "# just a comment", ["empty_import"] },
        { "modern", "Commander\n1 Krenko, Mob Boss", ["commander_import_not_supported"] },
        { "commander", "Commander\n1 Krenko, Mob Boss\n\n1 Krenko, Mob Boss", ["commander_entry_duplicate"] },
        { "commander", "2147483648 Island", ["quantity_too_large"] }
    };

    [Theory]
    [MemberData(nameof(IncompleteCases))]
    public async Task AnIncompleteImportRollsTheCreationBackAndReturnsThePreview(string format, string text, string[] codes)
    {
        await using var host = await CreateAsync(fixture);
        var owner = await host.NewUserAsync();
        var mark = host.Mark();

        var outcome = await host.Construction.CreateAsync(owner, new DeckCreateRequest("Deck", format, null, text), Cancellation);

        var preview = Assert.IsType<DeckConstructionOutcome.ImportIncomplete>(outcome).Preview;
        Assert.False(preview.Complete);
        Assert.Equal(DeckImportMode.ReplaceAll, preview.Mode);
        Assert.Equal(DeckContentFingerprint.Compute([], []), preview.DeckFingerprint);
        Assert.Equal(codes, preview.Issues.Where(static issue => issue.Severity == DeckImportIssueSeverity.Error).Select(static issue => issue.Code));
        Assert.Empty(await host.Workspaces.ListAsync(owner, Cancellation));
        Assert.Equal([1850, 1853], host.EventIds(mark));
        Assert.Equal("create", host.Event(1850, mark)["source"]);
        var rejected = host.Event(1853, mark);
        Assert.Equal(("create", "replace_all", codes.Length), (rejected["operation"], rejected["mode"], rejected["errorCount"]));
    }

    [Fact]
    public async Task InvalidMetadataIsRejectedBeforeTheImportIsRead()
    {
        await using var host = await CreateAsync(fixture);
        var owner = await host.NewUserAsync();
        var mark = host.Mark();

        var outcome = await host.Construction.CreateAsync(owner, new DeckCreateRequest(" ", "vintage-ish", null, "1 Island"), Cancellation);

        Assert.Equal(["format", "name"], Assert.IsType<DeckConstructionOutcome.Invalid>(outcome).Errors.Keys.Order(StringComparer.Ordinal));
        Assert.Empty(await host.Workspaces.ListAsync(owner, Cancellation));
        Assert.Empty(host.EventIds(mark));
    }

    [Fact]
    public async Task ACatalogForeignKeyViolationRollsTheCreationBackAsStale()
    {
        await using var host = await CreateAsync(fixture);
        var owner = await host.NewUserAsync();
        host.Faults.Run(
            DeckConstructionFaultPoint.BeforeCommit,
            DeckMutationKind.CreateWithImport,
            1,
            _ => throw DeckImportApplyTests.ForeignKeyViolation());
        var mark = host.Mark();

        var outcome = await host.Construction.CreateAsync(owner, new DeckCreateRequest("Deck", null, null, "1 Island"), Cancellation);

        Assert.IsType<DeckConstructionOutcome.ImportStale>(outcome);
        Assert.Empty(await host.Workspaces.ListAsync(owner, Cancellation));
        Assert.Equal([1850, 1852], host.EventIds(mark));
        var stale = host.Event(1852, mark);
        Assert.Equal(("create", "replace_all", "catalog_reference"), (stale["operation"], stale["mode"], stale["reason"]));
    }

    [Fact]
    public async Task OneDeadlockRebuildsTheImportAndCommits()
    {
        await using var host = await CreateAsync(fixture);
        var owner = await host.NewUserAsync();
        host.Faults.Deadlock(DeckConstructionFaultPoint.AfterCatalogLocks, DeckMutationKind.CreateWithImport, 1);
        var mark = host.Mark();

        var outcome = await host.Construction.CreateAsync(owner, new DeckCreateRequest("Deck", null, null, "1 Island"), Cancellation);

        var workspace = Assert.IsType<DeckConstructionOutcome.Created>(outcome).Workspace;
        Assert.Equal(
            DeckImportApplyTests.Expect([("mainboard", Island, null, 1)], []),
            Shape(await host.ConstructionAsync(owner, workspace.Deck.Id)));
        Assert.Single(await host.Workspaces.ListAsync(owner, Cancellation));
        Assert.Equal([1850, 1820, 1851, 1825], host.EventIds(mark));
        var retried = host.Event(1825, mark);
        Assert.Equal(("committed", "create_with_import"), (retried["outcome"], retried["kind"]));
    }

    [Fact]
    public async Task ASecondDeadlockRollsTheCreationBackAsStale()
    {
        await using var host = await CreateAsync(fixture);
        var owner = await host.NewUserAsync();
        host.Faults.Deadlock(DeckConstructionFaultPoint.AfterDeckLock, DeckMutationKind.CreateWithImport, 1);
        host.Faults.Deadlock(DeckConstructionFaultPoint.BeforeCommit, DeckMutationKind.CreateWithImport, 2);
        var mark = host.Mark();

        var outcome = await host.Construction.CreateAsync(owner, new DeckCreateRequest("Deck", null, null, "1 Island"), Cancellation);

        Assert.IsType<DeckConstructionOutcome.ImportStale>(outcome);
        Assert.Empty(await host.Workspaces.ListAsync(owner, Cancellation));
        Assert.Equal([1850, 1852, 1825], host.EventIds(mark));
        Assert.Equal("deadlock", host.Event(1852, mark)["reason"]);
        var retried = host.Event(1825, mark);
        Assert.Equal(("stale", "create_with_import"), (retried["outcome"], retried["kind"]));
    }
}
