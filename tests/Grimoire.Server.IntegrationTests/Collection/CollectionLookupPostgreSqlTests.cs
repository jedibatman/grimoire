using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.Ingestion;
using Grimoire.Server.Features.Collection.Contracts;
using Grimoire.Server.Features.Collection.Internal.Backup;
using Grimoire.Server.Features.Collection.Internal.Mutation;
using Grimoire.Server.Features.Collection.Internal.Persistence;
using Grimoire.Server.Features.Collection.Internal.Reading;
using Grimoire.Server.Features.Collection.Internal.Rules;
using Grimoire.Server.Infrastructure.Diagnostics;
using Grimoire.Server.IntegrationTests.Catalog;
using Grimoire.Server.IntegrationTests.Catalog.DeckSupport;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using static Grimoire.Server.IntegrationTests.Catalog.Ingestion.IngestionTestSupport;
using static Grimoire.Server.IntegrationTests.Collection.CollectionHttp;
using static Grimoire.Server.IntegrationTests.Collection.CollectionTestDatabase;

namespace Grimoire.Server.IntegrationTests.Collection;

/// <summary>
/// The lookup reads against PostgreSQL 16: search matching over name, set code, and notes
/// with the invariant culture's lower-casing and the whole collection's <c>meta</c>; the
/// unsearched browser list, byte for byte as it was before search; and the owned counts per
/// Oracle card and print, scoped to the caller, in request order, with one catalog query and
/// one count; the create's added copies; and exact add undo, which deletes only the caller's
/// listed copies that are unedited since their insert, under the owner's lock.
/// </summary>
[Collection(CollectionDomainPostgreSqlTestGroup.Name)]
public sealed partial class CollectionLookupPostgreSqlTests(PostgreSqlFixture fixture)
{
    private const string Locale = DisplayLocales.EnglishUnitedStates;
    private const string Transport = DiagnosticEvents.CollectionBrowserTransport;

    private static readonly Guid Unknown = Guid.Parse("0f000000-0000-4000-8000-00000000000f");

    /// <summary>A third print of Oracle card A, whose text sorts before <see cref="P1"/> and <see cref="P2"/>.</summary>
    private static readonly Guid P0 = Guid.Parse("a0000000-0000-4000-8000-000000000000");

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    // Search.

    [Fact]
    public async Task SearchByPartOfANameKeepsTheWholeCollectionMeta()
    {
        await using var database = await CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        var other = await database.AddOwnerAsync(Cancellation);
        await database.InsertCopiesAsync(owner, 2, Cancellation, printId: P1);
        await database.InsertCopiesAsync(owner, 1, Cancellation, collectorNumber: "162", printId: P2);
        await database.InsertCopiesAsync(owner, 1, Cancellation, game: "other", name: "Bolt Bend", setCode: null, collectorNumber: null);
        await database.InsertCopiesAsync(owner, 1, Cancellation, name: "Counterspell", collectorNumber: "55", printId: P3);
        await database.InsertCopiesAsync(other, 1, Cancellation, game: "other", name: "Bolt Ogre", setCode: null, collectorNumber: null);
        var reads = database.Reads();

        foreach (var sort in new[] { CollectionSort.NameIdentity, CollectionSort.ValueDesc })
        {
            var all = await reads.ListAsync(owner, sort, Locale, Cancellation);
            var found = await reads.SearchAsync(owner, sort, "BOLT", Locale, Cancellation);

            Assert.Equal(all.Cards.Where(static card => card.Name.Contains("Bolt", StringComparison.Ordinal)).ToList(), found.Cards);
            Assert.Equal(3, found.Cards.Count);
            Assert.Equal(all.Meta, found.Meta);
            Assert.Equal((4, 3), (found.Meta.Stats.UniqueCards, found.Meta.Stats.DifferentCards));
        }

        var byName = await reads.SearchAsync(owner, CollectionSort.NameIdentity, "BOLT", Locale, Cancellation);
        Assert.Equal(["Bolt Bend", "Lightning Bolt", "Lightning Bolt"], byName.Cards.Select(static card => card.Name));
    }

    [Fact]
    public async Task SearchMatchesSetCodeOrNotesInAnyCase()
    {
        await using var database = await CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        await database.InsertCopiesAsync(owner, 1, Cancellation, game: "other", name: "Alpha", setCode: "M10", collectorNumber: null);
        await database.InsertCopiesAsync(owner, 1, Cancellation, game: "other", name: "Beta", setCode: "m10a", collectorNumber: null, notes: "BINDER 3, page 2");
        await database.InsertCopiesAsync(owner, 1, Cancellation, game: "other", name: "Gamma", setCode: "LDG", collectorNumber: null, notes: "Binder 30");
        await database.InsertCopiesAsync(owner, 1, Cancellation, game: "other", name: "Delta", setCode: null, collectorNumber: null, notes: "binder 2");
        var search = database.Reads();

        var bySet = await search.SearchAsync(owner, CollectionSort.NameIdentity, "m10", Locale, Cancellation);
        var byNotes = await search.SearchAsync(owner, CollectionSort.NameIdentity, "binder 3", Locale, Cancellation);
        var none = await search.SearchAsync(owner, CollectionSort.NameIdentity, "binder 4", Locale, Cancellation);

        Assert.Equal(["Alpha", "Beta"], bySet.Cards.Select(static card => card.Name));
        Assert.Equal(["Beta", "Gamma"], byNotes.Cards.Select(static card => card.Name));
        Assert.Empty(none.Cards);
        Assert.Equal((4, 4), (none.Meta.Stats.UniqueCards, none.Meta.Stats.DifferentCards));
    }

    /// <summary>A group with no set code and no notes is matched on its name and never throws.</summary>
    [Fact]
    public async Task AGroupWithNoSetCodeOrNotesMatchesOnItsName()
    {
        await using var database = await CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        await database.InsertCopiesAsync(owner, 2, Cancellation, game: "pokemon", name: "Abra", setCode: null, collectorNumber: null);
        var search = database.Reads();

        var byName = await search.SearchAsync(owner, CollectionSort.ValueDesc, "abr", Locale, Cancellation);
        var missed = await search.SearchAsync(owner, CollectionSort.ValueDesc, "binder", Locale, Cancellation);

        Assert.Equal(2, Assert.Single(byName.Cards).CopyCount);
        Assert.Empty(missed.Cards);
    }

    /// <summary>
    /// The invariant culture lowers <c>I</c> to <c>i</c> and leaves <c>İ</c> and <c>ı</c> as
    /// they are, whatever the thread's culture; the Turkish culture would not.
    /// </summary>
    [Fact]
    public async Task TurkishLettersMatchAsTheInvariantCultureLowersThem()
    {
        await using var database = await CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        foreach (var name in new[] { "İSTANBUL", "KILIÇ", "kılıç" })
        {
            await database.InsertCopiesAsync(owner, 1, Cancellation, game: "other", name: name, setCode: null, collectorNumber: null);
        }

        var search = database.Reads();
        var culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
        try
        {
            async Task<string[]> Names(string query) =>
                [.. (await search.SearchAsync(owner, CollectionSort.NameIdentity, query, Locale, Cancellation)).Cards.Select(static card => card.Name).Order(StringComparer.Ordinal)];

            Assert.Equal(["İSTANBUL"], await Names("İst"));
            Assert.Empty(await Names("ist"));
            Assert.Equal(["KILIÇ"], await Names("kiliç"));
            Assert.Equal(["KILIÇ"], await Names("KILIÇ"));
            Assert.Equal(["kılıç"], await Names("ı"));
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }

    /// <summary>
    /// The browser list without <c>q</c>, with an empty <c>q</c>, and with a <c>q</c> of
    /// spaces answers the same bytes it answered before search existed, recorded here from the
    /// unchanged route, and <c>different_cards</c>, added since; a searched answer has the same shape and <c>meta</c> with fewer groups.
    /// </summary>
    [Fact]
    public async Task TheUnsearchedListAnswersTheSameBytesAsBeforeSearch()
    {
        using var world = await PostgreSqlCollectionTransportWorld.CreateAsync(fixture, Cancellation);
        await SeedFixedGroupsAsync(world.SessionOwner);
        var browser = await world.CreateBrowserAsync(Cancellation);

        var bodies = new List<string>();
        foreach (var query in new[] { "", "?q=", "?q=%20%20", "?sort=name_identity&q=%09" })
        {
            using var response = await SendBrowserAsync(browser, "GET", BrowserCards + query);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            bodies.Add(await response.Content.ReadAsStringAsync(Cancellation));
        }

        Assert.All(bodies, static body => Assert.Equal(UnsearchedListBeforeSearch, body));

        using var searched = await SendBrowserAsync(browser, "GET", $"{BrowserCards}?q=BOLT");
        using var document = JsonDocument.Parse(await searched.Content.ReadAsStringAsync(Cancellation));
        using var unsearched = JsonDocument.Parse(UnsearchedListBeforeSearch);
        Assert.Equal(["data", "meta"], document.RootElement.EnumerateObject().Select(static member => member.Name));
        Assert.Equal(unsearched.RootElement.GetProperty("meta").GetRawText(), document.RootElement.GetProperty("meta").GetRawText());
        Assert.Equal(
            ["Bolt Bend", "Lightning Bolt"],
            document.RootElement.GetProperty("data").EnumerateArray().Select(static card => card.GetProperty("name").GetString()));
    }

    // Owned counts.

    /// <summary>
    /// Through the whole host: another owner holds a copy of the card's print and the signed-in
    /// owner holds none, so the signed-in owner's answer counts zero.
    /// </summary>
    [Fact]
    public async Task TheOwnedCountRouteCountsOnlyTheSignedInOwnersCopies()
    {
        using var world = await PostgreSqlCollectionTransportWorld.CreateAsync(fixture, Cancellation);
        await SeedCatalogPrintAndForeignCopyAsync(world.ForeignOwner);
        var browser = await world.CreateBrowserAsync(Cancellation);

        using var response = await SendBrowserAsync(browser, "GET", $"/app-api/collection/owned-counts?oracle_card_ids={OracleA}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Cancellation));
        var entry = Assert.Single(document.RootElement.GetProperty("data").EnumerateArray());
        Assert.Equal(OracleA.ToString(), entry.GetProperty("oracle_card_id").GetString());
        Assert.Equal(0, entry.GetProperty("copies").GetInt32());
        Assert.Empty(entry.GetProperty("prints").EnumerateArray());
        Assert.Equal(1, await world.CopyCountAsync(world.ForeignOwner, Cancellation));
    }

    /// <summary>
    /// Per card and per print, the prints in identifier text order whatever order the count
    /// rows arrive in: the copies are stored P2, P1, P0, and the count runs on connections
    /// that may not sort, so PostgreSQL groups by hash rather than by the sorted print key.
    /// </summary>
    [Fact]
    public async Task CountCopiesPerCardAndPerPrint()
    {
        await using var database = await CreateAsync(fixture, Cancellation);
        await database.ReplaceCatalogAsync(
            Cancellation,
            PrintA1,
            PrintA2,
            PrintB3,
            Card(P0.ToString(), OracleA.ToString(), "Lightning Bolt", "ldg", "160"));
        var owner = await database.AddOwnerAsync(Cancellation);
        await database.InsertCopiesAsync(owner, 1, Cancellation, collectorNumber: "162", printId: P2);
        await database.InsertCopiesAsync(owner, 3, Cancellation, printId: P1);
        await database.InsertCopiesAsync(owner, 1, Cancellation, printId: P1, finish: "foil", condition: "mint", notes: "trade");
        await database.InsertCopiesAsync(owner, 2, Cancellation, collectorNumber: "160", printId: P0);

        var reads = new CollectionOwnedCountReads(
            database.Probe,
            new UnsortedGroupingContexts(fixture.WebConnectionString),
            database.Catalog.Services.GetRequiredService<ICollectionCatalogOraclePrints>());

        var entries = Counted(await reads.GetOwnedCountsAsync(owner, [OracleA, OracleB], Cancellation));

        Assert.Equal($"{OracleA}:7[{P0}:2,{P1}:4,{P2}:1] {OracleB}:0[]", Describe(entries));
    }

    [Fact]
    public async Task CountOnlyTheCallersCopies()
    {
        await using var database = await CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        var other = await database.AddOwnerAsync(Cancellation);
        await database.InsertCopiesAsync(other, 3, Cancellation, name: "Counterspell", collectorNumber: "55", printId: P3);
        await database.InsertCopiesAsync(other, 2, Cancellation, printId: P1);
        await database.InsertCopiesAsync(owner, 1, Cancellation, printId: P1);

        var entries = Counted(await OwnedCounts(database).GetOwnedCountsAsync(owner, [OracleB, OracleA], Cancellation));

        Assert.Equal($"{OracleB}:0[] {OracleA}:1[{P1}:1]", Describe(entries));
    }

    /// <summary>One entry per distinct identifier in request order; an unknown card answers zero.</summary>
    [Fact]
    public async Task AnswerEachDistinctIdentifierInRequestOrder()
    {
        await using var database = await CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        await database.InsertCopiesAsync(owner, 2, Cancellation, name: "Counterspell", collectorNumber: "55", printId: P3);

        var entries = Counted(await OwnedCounts(database).GetOwnedCountsAsync(owner, [OracleB, Unknown, OracleA, OracleB, Unknown], Cancellation));

        Assert.Equal($"{OracleB}:2[{P3}:2] {Unknown}:0[] {OracleA}:0[]", Describe(entries));
    }

    [Fact]
    public async Task APrintlessCopyNeverCounts()
    {
        await using var database = await CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        await database.InsertCopiesAsync(owner, 2, Cancellation);
        await database.InsertCopiesAsync(owner, 1, Cancellation, collectorNumber: "162", printId: P2);

        var entry = Assert.Single(Counted(await OwnedCounts(database).GetOwnedCountsAsync(owner, [OracleA], Cancellation)));

        Assert.Equal((1, P2), (entry.Copies, Assert.Single(entry.Prints).CatalogPrintId));
    }

    /// <summary>Fifty Oracle cards: one catalog query for their prints and one collection statement for the counts.</summary>
    [Fact]
    public async Task CountOwnedPrintsWithOneCatalogQuery()
    {
        await using var database = await CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        await database.InsertCopiesAsync(owner, 2, Cancellation, printId: P1);
        var catalog = new CountingOraclePrints(database.Catalog.Services.GetRequiredService<ICollectionCatalogOraclePrints>());
        var reads = new CollectionOwnedCountReads(database.Probe, database.Contexts, catalog);
        Guid[] requested = [OracleA, OracleB, .. Enumerable.Range(0, 48).Select(static _ => Guid.NewGuid())];
        database.ClearStatements();

        var entries = Counted(await reads.GetOwnedCountsAsync(owner, requested, Cancellation));

        Assert.Equal(50, entries.Count);
        Assert.Equal((2, 0), (entries[0].Copies, entries[1].Copies));
        Assert.Equal(1, catalog.Queries);
        var statement = Assert.Single(database.Statements);
        Assert.Contains("c.user_id = @owner", statement, StringComparison.Ordinal);
        Assert.Contains("c.catalog_print_id = ANY(@prints)", statement, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnUnavailableCollectionAnswersUnavailableWithoutReading()
    {
        await using var database = await CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        var reads = new CollectionOwnedCountReads(
            new FixedStateProbe(CollectionState.Absent),
            database.Contexts,
            database.Catalog.Services.GetRequiredService<ICollectionCatalogOraclePrints>());
        database.ClearStatements();

        var result = await reads.GetOwnedCountsAsync(owner, [OracleA], Cancellation);

        Assert.Equal(CollectionState.Absent, Assert.IsType<CollectionOwnedCountsResult.Unavailable>(result).State);
        Assert.Empty(database.Statements);
    }

    // Added copy identifiers on create.

    /// <summary>
    /// An owner holding two copies of a print adds three more of it in another condition: the
    /// create reports the three new identifiers, in ordinal text order, first the one the group
    /// answers under, and none of the older copies; the print now has five copies.
    /// </summary>
    [Fact]
    public async Task ReportTheCopiesACreateInserted()
    {
        await using var database = await CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        var other = await database.AddOwnerAsync(Cancellation);
        var older = await database.InsertCopiesAsync(owner, 2, Cancellation, printId: P1);
        await database.InsertCopiesAsync(other, 4, Cancellation, printId: P1);

        var created = Assert.IsType<CollectionMutationOutcome.Succeeded>(await database.Mutations().CreateAsync(
            owner, CollectionTestDatabase.Json($$"""{"catalog_print_id":"{{P1}}","quantity":3,"finish":"nonfoil","condition":"mint"}"""), Transport, Locale, Cancellation));

        var stored = (await database.CopiesAsync(Cancellation, owner)).Select(static copy => copy.Id).Except(older).ToList();
        Assert.Equal(3, created.AddedCopyIds.Count);
        Assert.Equal(stored.Order(Comparer<Guid>.Create(static (x, y) => string.CompareOrdinal(x.ToString(), y.ToString()))), created.AddedCopyIds);
        Assert.Empty(created.AddedCopyIds.Intersect(older));
        Assert.Equal(CollectionResizingProductRule.Lowest(stored), created.AddedCopyIds[0]);
        Assert.Equal(created.Card.Id, created.AddedCopyIds[0]);
        Assert.Equal((3, 5), (created.Card.CopyCount, created.PrintCopyCount));
    }

    [Fact]
    public async Task ReportNoPrintCountForAPrintlessCopy()
    {
        await using var database = await CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        await database.InsertCopiesAsync(owner, 2, Cancellation, game: "other", name: "Manual", setCode: null, collectorNumber: null);

        var created = Assert.IsType<CollectionMutationOutcome.Succeeded>(await database.Mutations().CreateAsync(
            owner, CollectionTestDatabase.Json("""{"game":"other","name":"Manual","quantity":1,"finish":"nonfoil"}"""), Transport, Locale, Cancellation));

        Assert.Null(created.PrintCopyCount);
        Assert.Equal(3, created.Card.CopyCount);
        var added = Assert.Single(created.AddedCopyIds);
        Assert.Equal(created.Card.Id, added);
        Assert.Contains(added, (await database.CopiesAsync(Cancellation, owner)).Select(static copy => copy.Id));
    }

    [Fact]
    public async Task AnUpdateReportsNoAddedCopiesAndNoPrintCount()
    {
        await using var database = await CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        var ids = await database.InsertCopiesAsync(owner, 1, Cancellation, printId: P1);

        var updated = Assert.IsType<CollectionMutationOutcome.Succeeded>(await database.Mutations().UpdateAsync(
            owner, ids[0], CollectionTestDatabase.Json("""{"quantity":3}"""), Transport, Locale, Cancellation));

        Assert.Empty(updated.AddedCopyIds);
        Assert.Null(updated.PrintCopyCount);
    }

    /// <summary>
    /// Through the whole host: the browser create answers <c>data</c>, the lower-case
    /// identifiers of the rows it inserted in ordinal order, and a <c>null</c> print count for a
    /// manual group; the public create of the same card answers only <c>data</c>.
    /// </summary>
    [Fact]
    public async Task TheBrowserCreateAnswersTheRowsItInserted()
    {
        using var world = await PostgreSqlCollectionTransportWorld.CreateAsync(fixture, Cancellation);
        var browser = await world.CreateBrowserAsync(Cancellation);
        const string body = """{"card":{"game":"other","name":"Answer","quantity":3,"finish":"nonfoil"}}""";

        using var response = await SendBrowserAsync(browser, "POST", BrowserCards, body);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Cancellation));
        var root = document.RootElement;
        Assert.Equal(["data", "added_copy_ids", "print_copy_count"], root.EnumerateObject().Select(static member => member.Name));
        var added = root.GetProperty("added_copy_ids").EnumerateArray().Select(static id => id.GetString()!).ToList();
        Assert.Equal(3, added.Count);
        Assert.Equal(added.Order(StringComparer.Ordinal), added);
        Assert.All(added, static id => Assert.Equal(id.ToLowerInvariant(), id));
        Assert.Equal(added[0], root.GetProperty("data").GetProperty("id").GetString());
        Assert.Equal(JsonValueKind.Null, root.GetProperty("print_copy_count").ValueKind);
        Assert.Equal(3, root.GetProperty("data").GetProperty("copy_count").GetInt32());
        Assert.Equal(3, await world.CopyCountAsync(world.SessionOwner, Cancellation));

        using var publicResponse = await SendPublicAsync(
            world.Client, "POST", PublicCards, TestBearerHandler.Token(ApiScopes.CardsWrite), body);
        using var publicDocument = JsonDocument.Parse(await publicResponse.Content.ReadAsStringAsync(Cancellation));
        Assert.Equal(HttpStatusCode.Created, publicResponse.StatusCode);
        Assert.Equal(["data"], publicDocument.RootElement.EnumerateObject().Select(static member => member.Name));
    }

    // The updated_at invariant behind exact undo.

    /// <summary>
    /// An update in the same second as the insert still moves <c>updated_at</c> past
    /// <c>inserted_at</c>, by one second; a later update writes its own time.
    /// </summary>
    [Fact]
    public async Task AnUpdateInTheSameSecondAsTheInsertMovesUpdatedAtPastIt()
    {
        await using var database = await CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        var service = database.Mutations();
        var created = Assert.IsType<CollectionMutationOutcome.Succeeded>(await service.CreateAsync(
            owner, CollectionTestDatabase.Json($$"""{"catalog_print_id":"{{P1}}","quantity":1,"finish":"nonfoil"}"""), Transport, Locale, Cancellation));

        Assert.IsType<CollectionMutationOutcome.Succeeded>(await service.UpdateAsync(
            owner, created.Card.Id, CollectionTestDatabase.Json("""{"condition":"mint"}"""), Transport, Locale, Cancellation));
        var edited = Assert.Single(await database.CopiesAsync(Cancellation, owner));

        Assert.True(edited.UpdatedAt > edited.InsertedAt, $"updated_at {edited.UpdatedAt:O} is not after inserted_at {edited.InsertedAt:O}");
        Assert.Equal(edited.InsertedAt.AddSeconds(1), edited.UpdatedAt);

        database.Catalog.Clock.Now = database.Catalog.Clock.Now.AddMinutes(5);
        Assert.IsType<CollectionMutationOutcome.Succeeded>(await service.UpdateAsync(
            owner, created.Card.Id, CollectionTestDatabase.Json("""{"condition":"light_played"}"""), Transport, Locale, Cancellation));
        var later = Assert.Single(await database.CopiesAsync(Cancellation, owner));

        Assert.Equal(edited.InsertedAt, later.InsertedAt);
        Assert.Equal(edited.InsertedAt.AddMinutes(5), later.UpdatedAt);
    }

    /// <summary>
    /// Every SQL statement in the server that updates <c>public.cards</c> sets <c>updated_at</c>
    /// through <see cref="CollectionSql.UpdatedAtExpression"/>, so exact undo's invariant holds
    /// for any later statement too, with one named exception: the backup restore's
    /// <see cref="CollectionBackupStore.UpdateCopiesSql"/>, which writes each copy's
    /// <c>inserted_at</c> and <c>updated_at</c> exactly as the backup holds them (design
    /// Decision 5). It is the only statement in its file; no other file names it, and only
    /// <c>GrimoireBackupImportProvider</c> calls <see cref="CollectionBackupStore.UpdateCopiesAsync"/>,
    /// which runs it. No file reaches the store's members unqualified, through <c>using static</c>
    /// or an alias, so a qualified name is the only way to call it.
    /// </summary>
    [Fact]
    public void EveryCardsUpdateSetsUpdatedAtThroughTheSharedExpression()
    {
        var server = Path.Combine(RepositoryRoot(), "src", "backend", "Grimoire.Server");
        var exceptionFile = Path.Combine("src", "backend", "Grimoire.Server", "Features", "Collection", "Internal", "Backup", "CollectionBackupStore.cs");
        var files = Directory
            .EnumerateFiles(server, "*.cs", SearchOption.AllDirectories)
            .Where(static file => !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal) &&
                                  !file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Select(file => (File: Path.GetRelativePath(RepositoryRoot(), file), Text: File.ReadAllText(file)))
            .ToList();
        var statements = files
            .SelectMany(static file => CardsUpdate().Matches(file.Text).Select(match => (file.File, Statement: match.Value)))
            .ToList();

        Assert.NotEmpty(statements);
        var exception = Assert.Single(statements, statement => statement.File == exceptionFile);
        Assert.StartsWith(
            Regex.Replace(exception.Statement, @"\s+", " ").Trim(),
            Regex.Replace(CollectionBackupStore.UpdateCopiesSql, @"\s+", " ").Trim(),
            StringComparison.Ordinal);
        Assert.Matches(@"\binserted_at\s*=\s*copy\.inserted_at\b", exception.Statement);
        Assert.Matches(@"\bupdated_at\s*=\s*copy\.updated_at\b", exception.Statement);
        var callerFile = Path.Combine("src", "backend", "Grimoire.Server", "Features", "Collection", "Internal", "Backup", "GrimoireBackupImportProvider.cs");
        Assert.All(files, static file => Assert.DoesNotMatch(StoreImport(), file.Text));
        Assert.All(
            files.Where(file => file.File != exceptionFile && file.File != callerFile),
            static file => Assert.DoesNotMatch(StoreUpdate(), file.Text));
        var callerUses = StoreUpdate().Matches(Assert.Single(files, file => file.File == callerFile).Text);
        Assert.Equal("UpdateCopiesAsync(", Regex.Replace(Assert.Single(callerUses).Groups["member"].Value, @"\s+", ""));
        Assert.All(statements.Where(statement => statement.File != exceptionFile), static statement => Assert.True(
            SetsSharedUpdatedAt().IsMatch(statement.Statement),
            $"{statement.File} updates public.cards without setting updated_at through CollectionSql.UpdatedAtExpression: {statement.Statement}"));
        Assert.Equal("GREATEST(@now, inserted_at + interval '1 second')", CollectionSql.UpdatedAtExpression);
        Assert.Contains($"updated_at = {CollectionSql.UpdatedAtExpression}", CollectionSql.UpdateCopiesSql, StringComparison.Ordinal);
    }

    /// <summary>
    /// The collection writes only through raw SQL that <see cref="EveryCardsUpdateSetsUpdatedAtThroughTheSharedExpression"/>
    /// checks: no file under <c>Features/Collection</c> changes copies through EF Core's
    /// <c>ExecuteUpdate</c> or <c>SaveChanges</c>, which would bypass the shared expression.
    /// </summary>
    [Fact]
    public void TheCollectionNeverWritesCopiesThroughEfCoreChangeTracking()
    {
        var collection = Path.Combine(RepositoryRoot(), "src", "backend", "Grimoire.Server", "Features", "Collection");
        var calls = Directory
            .EnumerateFiles(collection, "*.cs", SearchOption.AllDirectories)
            .SelectMany(static file => EfCoreWrite().Matches(File.ReadAllText(file))
                .Select(match => $"{Path.GetRelativePath(RepositoryRoot(), file)}: {match.Value}"))
            .ToList();

        Assert.True(Directory.EnumerateFiles(collection, "*.cs", SearchOption.AllDirectories).Any());
        Assert.Empty(calls);
    }

    /// <summary>A <c>using static</c> or alias directive that names <c>CollectionBackupStore</c>.</summary>
    [GeneratedRegex(@"\busing\s+(?:static\s+|\w+\s*=\s*)[\w.]*\bCollectionBackupStore\b", RegexOptions.CultureInvariant)]
    private static partial Regex StoreImport();

    /// <summary>Any use of the backup store's update statement or of the method that runs it, with what follows the name.</summary>
    [GeneratedRegex(@"\bCollectionBackupStore\s*\.\s*(?<member>UpdateCopies\w*\s*\(?)", RegexOptions.CultureInvariant)]
    private static partial Regex StoreUpdate();

    /// <summary>A call of EF Core's set-based update or change-tracking save.</summary>
    [GeneratedRegex(@"\b(?:ExecuteUpdate|ExecuteUpdateAsync|SaveChanges|SaveChangesAsync)\s*(?:<[^>]*>)?\s*\(", RegexOptions.CultureInvariant)]
    private static partial Regex EfCoreWrite();

    /// <summary>An <c>UPDATE</c> of the cards table, up to the end of its <c>SET</c> list.</summary>
    [GeneratedRegex(@"\bUPDATE\s+(?:ONLY\s+)?(?:""?public""?\s*\.\s*)?""?cards""?\b[\s\S]*?(?=\bWHERE\b|\bRETURNING\b|\bFROM\b|""""""|;)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CardsUpdate();

    /// <summary>The shared expression, interpolated into the statement by name.</summary>
    [GeneratedRegex(@"\bupdated_at\s*=\s*\{(?:CollectionSql\.)?UpdatedAtExpression\}", RegexOptions.CultureInvariant)]
    private static partial Regex SetsSharedUpdatedAt();

    // Exact add undo.

    /// <summary>
    /// An owner adds two copies beside a copy of the same print they already held: undoing the
    /// add removes both, leaves every other copy exactly as it was, logs <c>1740</c> with the
    /// counts, and tells the observers of one delete.
    /// </summary>
    [Fact]
    public async Task UndoAnAdd()
    {
        await using var database = await CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        await database.InsertCopiesAsync(owner, 1, Cancellation, printId: P1);
        await database.InsertCopiesAsync(owner, 1, Cancellation, name: "Counterspell", collectorNumber: "55", printId: P3);
        var before = await database.CopiesAsync(Cancellation, owner);
        var service = database.Mutations();
        var created = await AddAsync(service, owner, $$"""{"catalog_print_id":"{{P1}}","quantity":2,"finish":"nonfoil","condition":"mint"}""");
        var observer = new RecordingObserver();
        database.Observers.Add(observer);

        var undone = await service.UndoAddAsync(owner, created.AddedCopyIds, Cancellation);

        Assert.Equal(new CollectionUndoOutcome.Undone(2, 0, 0), undone);
        Assert.Equal(before, await database.CopiesAsync(Cancellation, owner));
        Assert.Equal([(owner, CollectionMutationKind.Delete)], observer.Calls);
        var logged = Assert.Single(database.Catalog.Logs.Entries, static entry => entry.EventId.Id == 1740);
        Assert.Equal(
            ("undo_add", "undone", 2, 2, 0, 0),
            (logged.Properties["route"], logged.Properties["outcome"], logged.Properties["requestedCopies"], logged.Properties["removedCopies"],
                logged.Properties["changedCopies"], logged.Properties["missingCopies"]));
        Assert.Equal(1, database.EventCount(1710));
    }

    /// <summary>
    /// A copy edited in the same second it was added is kept with its edit and counted as
    /// changed. Nothing is removed, so the undo rolls back, tells no observer, and still logs
    /// <c>1740</c>.
    /// </summary>
    [Fact]
    public async Task KeepACopyEditedAfterTheAdd()
    {
        await using var database = await CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        var service = database.Mutations();
        var created = await AddAsync(service, owner, $$"""{"catalog_print_id":"{{P1}}","quantity":1,"finish":"nonfoil"}""");
        Assert.IsType<CollectionMutationOutcome.Succeeded>(await service.UpdateAsync(
            owner, created.Card.Id, CollectionTestDatabase.Json("""{"condition":"mint"}"""), Transport, Locale, Cancellation));
        var edited = await database.CopiesAsync(Cancellation, owner);
        var observer = new RecordingObserver();
        database.Observers.Add(observer);

        var undone = await service.UndoAddAsync(owner, created.AddedCopyIds, Cancellation);

        Assert.Equal(new CollectionUndoOutcome.Undone(0, 1, 0), undone);
        Assert.Equal(edited, await database.CopiesAsync(Cancellation, owner));
        Assert.Equal("mint", Assert.Single(edited).Condition);
        Assert.Empty(observer.Calls);
        Assert.Equal(1, database.EventCount(1740));
    }

    /// <summary>Another owner's copy is never touched and is reported only as missing.</summary>
    [Fact]
    public async Task NeverTouchAnotherOwnersCopy()
    {
        await using var database = await CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        var other = await database.AddOwnerAsync(Cancellation);
        var service = database.Mutations();
        var theirs = await AddAsync(service, other, $$"""{"catalog_print_id":"{{P1}}","quantity":1,"finish":"nonfoil"}""");
        var before = await database.CopiesAsync(Cancellation, other);
        var observer = new RecordingObserver();
        database.Observers.Add(observer);

        var undone = await service.UndoAddAsync(owner, theirs.AddedCopyIds, Cancellation);

        Assert.Equal(new CollectionUndoOutcome.Undone(0, 0, 1), undone);
        Assert.Equal(before, await database.CopiesAsync(Cancellation, other));
        Assert.Empty(observer.Calls);
    }

    [Fact]
    public async Task UndoTwice()
    {
        await using var database = await CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        var service = database.Mutations();
        var created = await AddAsync(service, owner, """{"game":"other","name":"Twice","quantity":2,"finish":"nonfoil"}""");

        Assert.Equal(new CollectionUndoOutcome.Undone(2, 0, 0), await service.UndoAddAsync(owner, created.AddedCopyIds, Cancellation));
        Assert.Equal(new CollectionUndoOutcome.Undone(0, 0, 2), await service.UndoAddAsync(owner, created.AddedCopyIds, Cancellation));
        Assert.Empty(await database.CopiesAsync(Cancellation, owner));
        Assert.Equal(2, database.EventCount(1740));
    }

    /// <summary>
    /// One request of every kind, with duplicates: each identifier counts once, the unedited
    /// copy goes, and the edited, foreign, and unknown ones stay where they are.
    /// </summary>
    [Fact]
    public async Task CountEachListedIdentifierOnce()
    {
        await using var database = await CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        var other = await database.AddOwnerAsync(Cancellation);
        var service = database.Mutations();
        var kept = await AddAsync(service, owner, """{"game":"other","name":"Kept","quantity":1,"finish":"nonfoil"}""");
        var gone = await AddAsync(service, owner, """{"game":"other","name":"Gone","quantity":1,"finish":"nonfoil"}""");
        var theirs = await AddAsync(service, other, """{"game":"other","name":"Theirs","quantity":1,"finish":"nonfoil"}""");
        Assert.IsType<CollectionMutationOutcome.Succeeded>(await service.UpdateAsync(
            owner, kept.Card.Id, CollectionTestDatabase.Json("""{"notes":"sleeved"}"""), Transport, Locale, Cancellation));

        var undone = await service.UndoAddAsync(
            owner, [gone.Card.Id, kept.Card.Id, theirs.Card.Id, Unknown, gone.Card.Id, kept.Card.Id, Unknown], Cancellation);

        Assert.Equal(new CollectionUndoOutcome.Undone(1, 1, 2), undone);
        Assert.Equal([kept.Card.Id], (await database.CopiesAsync(Cancellation, owner)).Select(static copy => copy.Id));
        Assert.Equal([theirs.Card.Id], (await database.CopiesAsync(Cancellation, other)).Select(static copy => copy.Id));
        var logged = Assert.Single(database.Catalog.Logs.Entries, static entry => entry.EventId.Id == 1740);
        Assert.Equal(
            (4, 1, 1, 2),
            (logged.Properties["requestedCopies"], logged.Properties["removedCopies"], logged.Properties["changedCopies"],
                logged.Properties["missingCopies"]));
    }

    /// <summary>
    /// A catalog replacement that removes the copy's print clears its reference without moving
    /// <c>updated_at</c>, so the undo still removes it: the owner never changed it.
    /// </summary>
    [Fact]
    public async Task UndoACopyWhosePrintWasReplaced()
    {
        await using var database = await CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        var service = database.Mutations();
        var created = await AddAsync(service, owner, $$"""{"catalog_print_id":"{{P2}}","quantity":1,"finish":"nonfoil"}""");

        Assert.Equal(CatalogImportOutcome.Completed, (await database.ReplaceCatalogAsync(Cancellation, PrintA1, PrintB3)).Outcome);
        var cleared = Assert.Single(await database.CopiesAsync(Cancellation, owner));
        Assert.Equal((null, cleared.InsertedAt), (cleared.CatalogPrintId, cleared.UpdatedAt));

        Assert.Equal(new CollectionUndoOutcome.Undone(1, 0, 0), await service.UndoAddAsync(owner, created.AddedCopyIds, Cancellation));
        Assert.Empty(await database.CopiesAsync(Cancellation, owner));
    }

    /// <summary>
    /// The MODIFIED "Whole-Group Deletion" scenario: an owner holding three copies in one group
    /// adds one more of the same identity and undoes that add; only the added copy goes.
    /// </summary>
    [Fact]
    public async Task UndoLeavesTheRestOfTheGroup()
    {
        await using var database = await CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        var service = database.Mutations();
        const string body = """{"game":"other","name":"Group","quantity":3,"finish":"nonfoil"}""";
        var first = await AddAsync(service, owner, body);
        var second = await AddAsync(service, owner, body.Replace("3", "1", StringComparison.Ordinal));
        Assert.Equal(4, second.Card.CopyCount);

        Assert.Equal(new CollectionUndoOutcome.Undone(1, 0, 0), await service.UndoAddAsync(owner, second.AddedCopyIds, Cancellation));

        Assert.Equal(first.AddedCopyIds.Order(), (await database.CopiesAsync(Cancellation, owner)).Select(static copy => copy.Id).Order());
        var group = Assert.Single((await database.Reads().ListAsync(owner, CollectionSort.NameIdentity, Locale, Cancellation)).Cards);
        Assert.Equal(3, group.CopyCount);
    }

    /// <summary>A deadlock retries the whole undo once, logging <c>1713</c> with kind <c>undo_add</c>.</summary>
    [Fact]
    public async Task ADeadlockedUndoRetriesOnce()
    {
        await using var database = await CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        var service = database.Mutations();
        var created = await AddAsync(service, owner, """{"game":"other","name":"Retry","quantity":2,"finish":"nonfoil"}""");
        database.Faults.Throw(CollectionFaultPoint.AfterDelete, 1, ScriptedFaults.Deadlock());

        Assert.Equal(new CollectionUndoOutcome.Undone(2, 0, 0), await service.UndoAddAsync(owner, created.AddedCopyIds, Cancellation));

        Assert.Empty(await database.CopiesAsync(Cancellation, owner));
        var retried = Assert.Single(database.Catalog.Logs.Entries, static entry => entry.EventId.Id == 1713);
        Assert.Equal(("undo_add", "deadlock"), (retried.Properties["kind"], retried.Properties["reason"]));
        Assert.Equal(0, database.EventCount(1714));
    }

    /// <summary>A second deadlock answers the collection conflict (<c>1714</c>, kind <c>undo_add</c>) and deletes nothing.</summary>
    [Fact]
    public async Task AnExhaustedUndoRetryAnswersConflict()
    {
        await using var database = await CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        var service = database.Mutations();
        var created = await AddAsync(service, owner, """{"game":"other","name":"Conflict","quantity":1,"finish":"nonfoil"}""");
        var before = await database.CopiesAsync(Cancellation, owner);
        var observer = new RecordingObserver();
        database.Observers.Add(observer);
        database.Faults.Throw(CollectionFaultPoint.AfterDelete, 1, ScriptedFaults.Deadlock());
        database.Faults.Throw(CollectionFaultPoint.AfterDelete, 2, ScriptedFaults.Deadlock());

        Assert.IsType<CollectionUndoOutcome.Conflict>(await service.UndoAddAsync(owner, created.AddedCopyIds, Cancellation));

        Assert.Equal(before, await database.CopiesAsync(Cancellation, owner));
        Assert.Equal("undo_add", Assert.Single(database.Catalog.Logs.Entries, static entry => entry.EventId.Id == 1714).Properties["kind"]);
        Assert.Equal((1, 0), (database.EventCount(1713), database.EventCount(1740)));
        Assert.Empty(observer.Calls);
    }

    /// <summary>
    /// A delete cannot trip either foreign key, so the runner's two foreign-key answers are a
    /// defect for the undo: each throws, and nothing is deleted.
    /// </summary>
    [Theory]
    [InlineData("cards_catalog_print_id_fkey")]
    [InlineData("cards_user_id_fkey")]
    public async Task AForeignKeyFailureInAnUndoIsADefect(string constraint)
    {
        await using var database = await CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        var service = database.Mutations();
        var created = await AddAsync(service, owner, $$"""{"catalog_print_id":"{{P1}}","quantity":1,"finish":"nonfoil"}""");
        database.Faults.Throw(CollectionFaultPoint.AfterDelete, 1, ScriptedFaults.ForeignKey(constraint));

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.UndoAddAsync(owner, created.AddedCopyIds, Cancellation));

        Assert.Single(await database.CopiesAsync(Cancellation, owner));
    }

    /// <summary>
    /// The MODIFIED "Serialized Group Mutation" scenario, undo first: the update waits on the
    /// owner lock, then finds the copy gone and answers not found.
    /// </summary>
    [Fact]
    public async Task UndoRacingAnUpdateDeletesTheCopyAndTheUpdateFindsNothing()
    {
        await using var database = await CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        var service = database.Mutations();
        var created = await AddAsync(service, owner, $$"""{"catalog_print_id":"{{P1}}","quantity":1,"finish":"nonfoil"}""");
        var gate = database.Faults.Hold(CollectionFaultPoint.AfterRowsLocked);

        var undo = Background(() => service.UndoAddAsync(owner, created.AddedCopyIds, Cancellation));
        await gate.WaitReachedAsync(Cancellation);
        var update = Background(() => service.UpdateAsync(
            owner, created.Card.Id, CollectionTestDatabase.Json("""{"condition":"mint"}"""), Transport, Locale, Cancellation));
        await database.WaitForOwnerLockWaitersAsync(1, Cancellation);
        Assert.False(update.IsCompleted);
        gate.Open();

        Assert.Equal(new CollectionUndoOutcome.Undone(1, 0, 0), await undo);
        Assert.IsType<CollectionMutationOutcome.NotFound>(await update);
        Assert.Empty(await database.CopiesAsync(Cancellation, owner));
    }

    /// <summary>
    /// The same race, update first: the undo waits on the owner lock, then finds the copy
    /// edited, keeps it with the update's change, and counts it as changed.
    /// </summary>
    [Fact]
    public async Task UpdateRacingAnUndoKeepsTheCopyAsChanged()
    {
        await using var database = await CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        var service = database.Mutations();
        var created = await AddAsync(service, owner, $$"""{"catalog_print_id":"{{P1}}","quantity":1,"finish":"nonfoil"}""");
        var gate = database.Faults.Hold(CollectionFaultPoint.AfterRowsLocked);

        var update = Background(() => service.UpdateAsync(
            owner, created.Card.Id, CollectionTestDatabase.Json("""{"condition":"mint"}"""), Transport, Locale, Cancellation));
        await gate.WaitReachedAsync(Cancellation);
        var undo = Background(() => service.UndoAddAsync(owner, created.AddedCopyIds, Cancellation));
        await database.WaitForOwnerLockWaitersAsync(1, Cancellation);
        Assert.False(undo.IsCompleted);
        gate.Open();

        Assert.Equal(CollectionCondition.Mint, Assert.IsType<CollectionMutationOutcome.Succeeded>(await update).Card.Condition);
        Assert.Equal(new CollectionUndoOutcome.Undone(0, 1, 0), await undo);
        Assert.Equal("mint", Assert.Single(await database.CopiesAsync(Cancellation, owner)).Condition);
    }

    /// <summary>
    /// Through the whole host: the browser undo removes the copies the browser create answered,
    /// counts another owner's copy as missing without touching it, and answers the counts.
    /// </summary>
    [Fact]
    public async Task TheUndoRouteRemovesTheCopiesTheCreateAnswered()
    {
        using var world = await PostgreSqlCollectionTransportWorld.CreateAsync(fixture, Cancellation);
        var browser = await world.CreateBrowserAsync(Cancellation);
        var foreign = await world.SeedGroupAsync(world.ForeignOwner, "Foreign", 1, Cancellation);
        using var created = await SendBrowserAsync(browser, "POST", BrowserCards, """{"card":{"game":"other","name":"Undo","quantity":2,"finish":"nonfoil"}}""");
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var createdBody = JsonDocument.Parse(await created.Content.ReadAsStringAsync(Cancellation));
        var added = createdBody.RootElement.GetProperty("added_copy_ids").EnumerateArray().Select(static id => $"\"{id.GetString()}\"");

        using var response = await SendBrowserAsync(
            browser, "POST", "/app-api/collection/undo-add", $$"""{"copy_ids":[{{string.Join(',', added)}},"{{foreign}}"]}""");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("""{"removed_copies":2,"changed_copies":0,"missing_copies":1}""", await response.Content.ReadAsStringAsync(Cancellation));
        Assert.Equal((0, 1), (await world.CopyCountAsync(world.SessionOwner, Cancellation), await world.CopyCountAsync(world.ForeignOwner, Cancellation)));
    }

    private static async Task<CollectionMutationOutcome.Succeeded> AddAsync(CollectionMutationService service, Guid owner, string card) =>
        Assert.IsType<CollectionMutationOutcome.Succeeded>(
            await service.CreateAsync(owner, CollectionTestDatabase.Json(card), Transport, Locale, Cancellation));

    private static CollectionOwnedCountReads OwnedCounts(CollectionTestDatabase database) =>
        new(database.Probe, database.Contexts, database.Catalog.Services.GetRequiredService<ICollectionCatalogOraclePrints>());

    /// <summary>Each entry as <c>card:copies[print:copies,…]</c>, space-separated, in answer order.</summary>
    private static string Describe(IReadOnlyList<CollectionOwnedCountEntry> entries) =>
        string.Join(
            ' ',
            entries.Select(static entry =>
                $"{entry.OracleCardId}:{entry.Copies}[{string.Join(',', entry.Prints.Select(static print => $"{print.CatalogPrintId}:{print.Copies}"))}]"));

    private static IReadOnlyList<CollectionOwnedCountEntry> Counted(CollectionOwnedCountsResult result) =>
        Assert.IsType<CollectionOwnedCountsResult.Counted>(result).Entries;

    /// <summary>Three manual groups with fixed identifiers, set codes, and notes, so the list's bytes are fixed.</summary>
    private async Task SeedFixedGroupsAsync(Guid owner)
    {
        await using var connection = new NpgsqlConnection(fixture.AdminConnectionString);
        await connection.OpenAsync(Cancellation);
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO public.cards (id, game, name, set_code, collector_number, quantity, finish, condition, notes, user_id, inserted_at, updated_at)
            VALUES ('51000000-0000-4000-8000-000000000001', 'other', 'Lightning Bolt', 'M10', '146', 1, 'nonfoil', 'near_mint', 'Binder 3', @owner, @at, @at),
                   ('51000000-0000-4000-8000-000000000002', 'other', 'Lightning Bolt', 'M10', '146', 1, 'nonfoil', 'near_mint', 'Binder 3', @owner, @at, @at),
                   ('52000000-0000-4000-8000-000000000001', 'other', 'Bolt Bend', NULL, NULL, 1, 'foil', 'light_played', NULL, @owner, @at, @at),
                   ('53000000-0000-4000-8000-000000000001', 'other', 'Counterspell', 'LDG', '55', 1, 'unknown', 'mint', 'binder 3 shelf', @owner, @at, @at)
            """,
            connection);
        command.Parameters.AddWithValue("owner", owner);
        command.Parameters.AddWithValue("at", NpgsqlTypes.NpgsqlDbType.Timestamp, new DateTime(2026, 1, 1, 0, 0, 0));
        await command.ExecuteNonQueryAsync(Cancellation);
    }

    /// <summary>Oracle card A with its print P1 in an empty catalog, and one copy of P1 held by <paramref name="owner"/>.</summary>
    private async Task SeedCatalogPrintAndForeignCopyAsync(Guid owner)
    {
        await using var connection = new NpgsqlConnection(fixture.AdminConnectionString);
        await connection.OpenAsync(Cancellation);
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO public.catalog_oracle_cards (id, game, provider, name, search_text, payload, inserted_at, updated_at)
            VALUES (@oracle, 'mtg', 'scryfall', 'Lightning Bolt', 'lightning bolt', '{}', @at, @at);
            INSERT INTO public.catalog_prints (id, oracle_card_id, game, provider, name, set_code, set_name, collector_number, search_text, payload, inserted_at, updated_at)
            VALUES (@print, @oracle, 'mtg', 'scryfall', 'Lightning Bolt', 'ldg', 'Legends', '161', 'lightning bolt', '{}', @at, @at);
            INSERT INTO public.cards (id, game, name, set_code, collector_number, quantity, finish, condition, catalog_print_id, user_id, inserted_at, updated_at)
            VALUES (gen_random_uuid(), 'mtg', 'Lightning Bolt', 'LDG', '161', 1, 'nonfoil', 'near_mint', @print, @owner, @at, @at);
            """,
            connection);
        command.Parameters.AddWithValue("oracle", OracleA);
        command.Parameters.AddWithValue("print", P1);
        command.Parameters.AddWithValue("owner", owner);
        command.Parameters.AddWithValue("at", NpgsqlTypes.NpgsqlDbType.Timestamp, new DateTime(2026, 1, 1, 0, 0, 0));
        await command.ExecuteNonQueryAsync(Cancellation);
    }

    /// <summary>The browser list of <see cref="SeedFixedGroupsAsync"/>'s groups, recorded from the route before search was added, with the later <c>different_cards</c>.</summary>
    private const string UnsearchedListBeforeSearch =
        """
        {"data":[{"id":"52000000-0000-4000-8000-000000000001","catalog_print_id":null,"game":"other","name":"Bolt Bend","set_code":null,"collector_number":null,"copy_count":1,"quantity":1,"finish":"foil","condition":"light_played","notes":null,"unit_price_usd":null,"unit_price_usd_display":null,"estimated_value_usd":null,"estimated_value_usd_display":null,"valuation_status":"missing_price"},{"id":"53000000-0000-4000-8000-000000000001","catalog_print_id":null,"game":"other","name":"Counterspell","set_code":"LDG","collector_number":"55","copy_count":1,"quantity":1,"finish":"unknown","condition":"mint","notes":"binder 3 shelf","unit_price_usd":null,"unit_price_usd_display":null,"estimated_value_usd":null,"estimated_value_usd_display":null,"valuation_status":"missing_price"},{"id":"51000000-0000-4000-8000-000000000001","catalog_print_id":null,"game":"other","name":"Lightning Bolt","set_code":"M10","collector_number":"146","copy_count":2,"quantity":2,"finish":"nonfoil","condition":"near_mint","notes":"Binder 3","unit_price_usd":null,"unit_price_usd_display":null,"estimated_value_usd":null,"estimated_value_usd_display":null,"valuation_status":"missing_price"}],"meta":{"sort":"name_identity","stats":{"total_value_usd":"0","total_value_usd_display":"$0.00","total_copies":4,"unique_cards":3,"different_cards":3,"priced_groups":0,"missing_finish_groups":0,"missing_price_groups":3},"pricing":{"status":"missing","refreshed_at":null,"refreshed_at_display":null}}}
        """;

    /// <summary>
    /// Contexts over the web role whose connections may not sort or scan an index, so a
    /// grouped count is grouped by hash and its rows come back in no key order. The changed
    /// connection string keeps these connections in a pool of their own.
    /// </summary>
    private sealed class UnsortedGroupingContexts(string connectionString) : IDbContextFactory<CollectionDbContext>
    {
        private readonly DbContextOptions<CollectionDbContext> options = Build(connectionString);

        public CollectionDbContext CreateDbContext() => new(options);

        private static DbContextOptions<CollectionDbContext> Build(string connectionString)
        {
            var unsorted = new NpgsqlConnectionStringBuilder(connectionString)
            {
                Options = "-c enable_sort=off -c enable_indexscan=off -c enable_bitmapscan=off",
            };
            var builder = new DbContextOptionsBuilder<CollectionDbContext>();
            CollectionDbContextOptions.Configure(builder, unsorted.ConnectionString);
            return builder.Options;
        }
    }

    /// <summary>Counts the PostgreSQL commands each call of the catalog contract issues.</summary>
    private sealed class CountingOraclePrints(ICollectionCatalogOraclePrints inner) : ICollectionCatalogOraclePrints
    {
        private int queries;

        public int Queries => Volatile.Read(ref queries);

        public async Task<IReadOnlyDictionary<Guid, Guid>> GetPrintOracleCardsAsync(
            IReadOnlyCollection<Guid> oracleCardIds,
            CancellationToken cancellationToken)
        {
            using var counter = new NpgsqlCommandCounter();
            var answer = await inner.GetPrintOracleCardsAsync(oracleCardIds, cancellationToken);
            Interlocked.Add(ref queries, counter.Count);
            return answer;
        }
    }
}
