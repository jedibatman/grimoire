using Grimoire.Server.Features.Catalog.Internal.Reading;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.IntegrationTests.Persistence;

namespace Grimoire.Server.IntegrationTests.Catalog.Keywords;

/// <summary>
/// The catalog keyword filter (catalog-management "Print-Aware Catalog Filtering", keyword part;
/// add-mechanic-glossary design Decision 10) over the catalog read fixture plus synthetic keyword
/// cards: any-match, whole-keyword equality, letter case on both sides, a synthetic keyword with an
/// uppercase non-ASCII letter, combination with the other filters, and the spelling cache.
/// </summary>
[Collection(CatalogKeywordPostgreSqlTestGroup.Name)]
public sealed class CatalogKeywordFilterPostgreSqlTests(PostgreSqlFixture fixture)
{
    private const string Marsh = "Keyword Probe Marsh";
    private const string Fen = "Keyword Probe Fen";
    private const string Shore = "Keyword Probe Shore";
    private const string Fjord = "Keyword Probe Fjord";

    [Fact]
    public async Task AnyKeywordMatchesAndANearMissDoesNot()
    {
        await using var host = await CatalogKeywordTestHost.CreateAsync(fixture);

        var names = Names(await host.AllAsync("keywords[]=swampwalk&keywords[]=Islandwalk"));

        Assert.Contains(Marsh, names);
        Assert.Contains(Shore, names);
        Assert.DoesNotContain(Fen, names);
        Assert.Equal(await ExpectedAsync(host, "swampwalk", "islandwalk"), names);
    }

    [Theory]
    [InlineData("walk")]
    [InlineData("Swamp")]
    [InlineData("Swampwalker")]
    [InlineData("Keyword Probe Marsh")]
    [InlineData("Unknownkeyword")]
    public async Task OnlyAWholeKeywordMatchesAndANonMatchRunsNoSearch(string keyword)
    {
        await using var host = await CatalogKeywordTestHost.CreateAsync(fixture);
        host.Statements.Clear();

        var response = await host.SearchAsync("keywords[]=" + Uri.EscapeDataString(keyword));

        Assert.Empty(response.Data);
        Assert.Equal(0, response.Meta.TotalEntries);
        Assert.Equal(1, response.Meta.TotalPages);
        Assert.False(response.Meta.HasMore);
        Assert.DoesNotContain(host.Statements.All, static sql => sql.Contains("count(", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("Swampwalk")]
    [InlineData("swampwalk")]
    [InlineData("SWAMPWALK")]
    [InlineData("%20sWaMpWaLk%20")]
    public async Task LetterCaseDiffersOnEitherSide(string keyword)
    {
        await using var host = await CatalogKeywordTestHost.CreateAsync(fixture);

        Assert.Equal([Marsh], Names(await host.AllAsync("keywords[]=" + keyword)));
        // The stored spelling is lowercase and the fixture's other Islandwalk cards are capitalized.
        var islandwalk = Names(await host.AllAsync("keywords=ISLANDWALK"));
        Assert.Contains(Shore, islandwalk);
        Assert.True(islandwalk.Count > 1);
    }

    [Theory]
    [InlineData("SKJ%C3%86RSTEP")]
    [InlineData("Skj%C3%86rstep")]
    [InlineData("skj%C3%A6rstep")]
    public async Task ASyntheticKeywordWithAnUppercaseNonAsciiLetterMatchesItsLowercaseForm(string keyword)
    {
        await using var host = await CatalogKeywordTestHost.CreateAsync(fixture);

        Assert.Equal([Fjord], Names(await host.AllAsync("keywords[]=" + keyword)));
    }

    [Fact]
    public async Task KeywordsCombineWithEveryOtherFilter()
    {
        await using var host = await CatalogKeywordTestHost.CreateAsync(fixture);
        var flying = await host.AllAsync("keywords[]=flying");
        Assert.True(flying.Count > 3);

        var blue = await host.AllAsync("keywords[]=flying&colors[]=U");
        Assert.NotEmpty(blue);
        Assert.Equal(
            Names(flying.Where(static card => card.ColorIdentity.Contains("U"))),
            Names(blue));

        var creatures = await host.AllAsync("keywords[]=flying&types[]=creature");
        Assert.NotEmpty(creatures);
        Assert.Equal(
            Names(flying.Where(static card => card.TypeLine?.Contains("creature", StringComparison.OrdinalIgnoreCase) == true)),
            Names(creatures));

        // A search keeps its own ranking; the keyword only narrows it.
        var search = await host.AllAsync("q=keyword%20probe&keywords[]=trample&keywords[]=swampwalk");
        Assert.Equal([Marsh, Shore], Names(search).Order(StringComparer.Ordinal));

        // A set filter: the matching print is the displayed one, and every result still has the keyword.
        var setCode = flying.First(static card => card.DisplayPrint is not null).DisplayPrint!.SetCode;
        var set = await host.AllAsync("keywords[]=flying&sets[]=" + Uri.EscapeDataString(setCode));
        Assert.NotEmpty(set);
        Assert.All(set, card =>
        {
            Assert.Contains("flying", card.Keywords.Select(static keyword => keyword.ToLowerInvariant()));
            Assert.Equal(setCode, card.DisplayPrint?.SetCode, StringComparer.OrdinalIgnoreCase);
        });
    }

    [Fact]
    public async Task BlankKeywordsAreDroppedAndBrowseIsUnchanged()
    {
        await using var host = await CatalogKeywordTestHost.CreateAsync(fixture);

        var browse = await host.SearchAsync(string.Empty);
        var blank = await host.SearchAsync("keywords[]=%20&keywords=");

        Assert.Equal(browse.Meta.TotalEntries, blank.Meta.TotalEntries);
        Assert.Equal(browse.Data.Select(static card => card.Id), blank.Data.Select(static card => card.Id));
    }

    [Fact]
    public async Task SpellingsAreReadOncePerImportAndEveryStatementIsARead()
    {
        await using var host = await CatalogKeywordTestHost.CreateAsync(fixture);
        Assert.Null(host.Spellings.HeldImportId);

        await host.SearchAsync("keywords[]=flying");
        var held = host.Spellings.HeldImportId;
        Assert.NotNull(held);
        host.Statements.Clear();
        await host.SearchAsync("keywords[]=swampwalk");

        Assert.Equal(held, host.Spellings.HeldImportId);
        Assert.DoesNotContain(host.Statements.All, static sql => sql.Contains("DISTINCT jsonb_array_elements_text", StringComparison.Ordinal));
        Assert.Contains(host.Statements.All, static sql => sql.Contains("k.value = ANY(@keyword_spellings)", StringComparison.Ordinal));
        Assert.All(host.Statements.All, static sql => Assert.True(ReadOnlyCommandPolicy.IsRead(sql), sql));
    }

    /// <summary>
    /// A newer completed mtg/scryfall import makes the next keyword search read the spellings
    /// again, so a keyword first stored by that import matches. The test removes its import and card
    /// afterwards, so the collection's other tests see the fixture unchanged.
    /// </summary>
    [Fact]
    public async Task ANewerCompletedImportReadsTheSpellingsAgain()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await CatalogKeywordTestHost.CreateAsync(fixture);
        var newerImport = Guid.Parse("10000000-0000-4000-8000-00000000c0de");
        var newCard = (Id: Guid.Parse("70000000-0000-4000-8000-00000000c005"), Name: "Keyword Probe Tarn", Keywords: new[] { "Tarnwade" });

        var before = await host.SearchAsync("keywords[]=tarnwade");
        var held = host.Spellings.HeldImportId;
        Assert.NotNull(held);
        Assert.Empty(before.Data);

        try
        {
            // The fixture's latest import has no finish time, so a newer one must also have none and
            // a later insert time to sort first.
            await fixture.ExecuteMigratorAsync(
                $"""
                INSERT INTO public.catalog_imports
                    (id, game, provider, dataset_type, source_kind, selection, status, set_count,
                     started_at, finished_at, inserted_at, updated_at)
                VALUES ('{newerImport:D}', 'mtg', 'scryfall', 'default_cards', 'snapshot', 'full_default_cards', 'completed', 42,
                        TIMESTAMP '2026-11-01 00:00:00', NULL, TIMESTAMP '2026-11-01 00:00:00', TIMESTAMP '2026-11-01 00:00:00');
                {CatalogKeywordTestHost.InsertCardSql(newCard.Id, newCard.Name, newCard.Keywords)}
                """,
                cancellationToken);
            host.Statements.Clear();

            var after = await host.SearchAsync("keywords[]=tarnwade");

            Assert.Equal(newerImport, host.Spellings.HeldImportId);
            Assert.Contains(host.Statements.All, static sql => sql.Contains("DISTINCT jsonb_array_elements_text", StringComparison.Ordinal));
            Assert.Equal([newCard.Name], Names(after.Data));
            Assert.All(host.Statements.All, static sql => Assert.True(ReadOnlyCommandPolicy.IsRead(sql), sql));
        }
        finally
        {
            await fixture.ExecuteMigratorAsync(
                $"""
                DELETE FROM public.catalog_oracle_cards WHERE id = '{newCard.Id:D}';
                DELETE FROM public.catalog_imports WHERE id = '{newerImport:D}';
                """,
                CancellationToken.None);
        }
    }

    private static List<string> Names(IEnumerable<CatalogOracleCardSummary> cards)
    {
        return [.. cards.Select(static card => card.Name)];
    }

    /// <summary>The browse's cards, in browse order, with a keyword equal to any of <paramref name="keys"/>.</summary>
    private static async Task<List<string>> ExpectedAsync(CatalogKeywordTestHost host, params string[] keys)
    {
        return Names((await host.AllAsync(string.Empty))
            .Where(card => card.Keywords.Any(keyword => keys.Contains(keyword.ToLowerInvariant(), StringComparer.Ordinal))));
    }
}
