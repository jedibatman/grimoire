using System.Globalization;
using System.Text.Json;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.Http;
using Grimoire.Server.Features.Catalog.Internal.Persistence;
using Grimoire.Server.Features.Catalog.Internal.Reading;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.IntegrationTests.Persistence;
using Npgsql;

namespace Grimoire.Server.IntegrationTests.Catalog;

/// <summary>
/// The real catalog read service over a migrated database holding the read fixture, read
/// as the web role through the production read-only interceptor, against a fixed clock
/// (2026-11-17 12:00 UTC unless a test moves it). Covers the read-owned
/// <c>catalog-management</c> scenarios, the presentation scenarios, query edge cases,
/// statement capture, privilege loss, and cancellation.
/// </summary>
[Collection(CatalogReadPostgreSqlTestGroup.Name)]
public sealed class CatalogReadPostgreSqlTests(PostgreSqlFixture fixture)
{
    private static readonly Guid LightningBolt = Guid.Parse("4457ed35-7c10-48c8-9776-456485fdf070");
    private static readonly Guid BurstLightning = Guid.Parse("ac2086fe-98ee-4280-9c7c-c5c2d6548a8b");
    private static readonly Guid BurstLightningArtSeries = Guid.Parse("75cd48bf-7596-4fdf-9749-1bb1158735d3");
    private static readonly Guid EarthRumble = Guid.Parse("f04a7763-5fba-42e5-a45a-b3dc2daba902");
    private static readonly Guid EarthRumbleArtSeries = Guid.Parse("87444b1a-fbd8-46bf-af77-9d68355b1e1f");
    private static readonly Guid BrazenBorrower = Guid.Parse("c7b044c3-3cfa-407e-bf20-2875e8e04b7b");
    private static readonly Guid TamiyosJournal = Guid.Parse("20591a83-7138-4876-b088-035bd3788be3");
    private static readonly Guid TamiyoSoi265 = Guid.Parse("b474378c-5fa8-418f-8d76-23e78003ed18");
    private static readonly Guid TamiyoPsoi265s = Guid.Parse("0b8510d8-55dc-432f-9d6a-a65209c1c2ce");
    private static readonly Guid PathToExile = Guid.Parse("d683d985-9888-4d21-8b5f-69e69ce4a03b");
    private static readonly Guid PathToExilePza1 = Guid.Parse("ae0397e7-796b-412b-afec-d22759b610db");
    private static readonly Guid PathToExileSoc159 = Guid.Parse("90b690f4-9647-4e67-b7cb-b2692ea149b1");
    private static readonly Guid Treasure = Guid.Parse("3c549374-6c37-42e0-8d88-a8555d46732d");
    private static readonly Guid TreasureBlankToken = Guid.Parse("60000000-0000-4000-8000-000000000e01");
    private static readonly Guid LedgerClerk = Guid.Parse("60000000-0000-4000-8000-000000000001");
    private static readonly Guid LedgerClerkLdg2 = Guid.Parse("60000000-0000-4000-8000-000000000a02");
    private static readonly Guid HorizonHerald = Guid.Parse("60000000-0000-4000-8000-000000000002");
    private static readonly Guid Odysseus = Guid.Parse("60000000-0000-4000-8000-000000000003");
    private static readonly Guid GlyphOddity = Guid.Parse("60000000-0000-4000-8000-000000000004");
    private static readonly Guid LostEtchingPrint = Guid.Parse("60000000-0000-4000-8000-000000000d03");
    private static readonly Guid PartialPortraitPrint = Guid.Parse("60000000-0000-4000-8000-000000000d04");
    private static readonly Guid MirrorWardenLow = Guid.Parse("7fffffff-ffff-4fff-bfff-fffffffffffe");
    private static readonly Guid MirrorWardenHigh = Guid.Parse("80000000-0000-4000-8000-000000000002");
    private static readonly Guid OtherProviderConcept = Guid.Parse("50000000-0000-0000-0000-000000000001");
    private static readonly Guid OtherProviderPrint = Guid.Parse("50000000-0000-0000-0000-000000000101");
    private static readonly Guid NivMizzetReborn = Guid.Parse("10764b35-5c6c-4161-8579-1124d5963a0e");
    private static readonly Guid NivMizzetMul53 = Guid.Parse("cf0d7769-d98e-4cf2-900e-11dc74142c0d");
    private static readonly Guid NivMizzetRvr459 = Guid.Parse("efc37d65-cea5-411e-9234-bdae5fdfdc30");
    private static readonly Guid LlanowarElves = Guid.Parse("68954295-54e3-4303-a6bc-fc4547a4e3a3");
    private static readonly Guid LlanowarElvesHaloFoil = Guid.Parse("de7e17bc-9d4e-40c8-b8eb-a28882143d67");

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    // Browse and paging (catalog-management: A ready catalog is browsed without text).

    [Theory]
    [InlineData("")]
    [InlineData("q=*")]
    [InlineData("q=%20%20")]
    public async Task ABrowseReturnsDeterministicPagesOfTwenty(string query)
    {
        await using var host = await CatalogReadTestHost.CreateAsync(fixture);

        var first = await host.SearchAsync(query);
        var again = await host.SearchAsync(query);

        Assert.Equal(CatalogSearchMode.Browse, first.Meta.Mode);
        Assert.Equal((1, 20, 81, 5, true, (int?)2), (first.Meta.Page, first.Meta.PageSize, first.Meta.TotalEntries, first.Meta.TotalPages, first.Meta.HasMore, first.Meta.NextPage));
        Assert.Equal(20, first.Data.Count);
        Assert.Equal(first.Data.Select(static card => card.Id), again.Data.Select(static card => card.Id));
        Assert.Equal("The One Ring", first.Data[0].Name);
    }

    [Fact]
    public async Task BrowsePagesCoverEveryOrdinaryConceptOnceInReleaseOrder()
    {
        await using var host = await CatalogReadTestHost.CreateAsync(fixture);

        var all = await host.AllAsync(string.Empty);

        Assert.Equal(81, all.Count);
        Assert.Equal(81, all.Select(static card => card.Id).Distinct().Count());
        Assert.DoesNotContain(all, static card => card.Id == OtherProviderConcept);
        Assert.DoesNotContain(all, static card => card.Id == EarthRumbleArtSeries || card.Id == BurstLightningArtSeries);

        // Released first, newest first; the unreleased Horizon Herald comes last.
        Assert.Equal(HorizonHerald, all[^1].Id);
        Assert.Equal(CatalogReleaseStatus.Preview, all[^1].ReleaseStatus);
        var released = all.Take(80).Select(static card => card.ReleasedAt!.Value).ToList();
        Assert.Equal(released.OrderDescending(), released);

        // Equal names and dates break by id. The fixture pairs straddle the
        // signed 32-bit boundary, which uuid order (and so SQL) still ranks low first.
        var wardens = all.Where(static card => card.Name == "Mirror Warden").Select(static card => card.Id).ToList();
        Assert.Equal([MirrorWardenLow, MirrorWardenHigh], wardens);
        var alphas = all.Where(static card => card.Name == "Alpha Card").Select(static card => card.Id.ToString()).ToList();
        Assert.Equal(["20000000-0000-0000-0000-000000000001", "20000000-0000-0000-0000-000000000002"], alphas);
    }

    [Fact]
    public async Task ThePageAfterTheLastIsEmptyAndTheLastPageHasNoNext()
    {
        await using var host = await CatalogReadTestHost.CreateAsync(fixture);

        var last = await host.SearchAsync("page=5");
        var beyond = await host.SearchAsync("page=6");
        var far = await host.SearchAsync("page=2147483647");

        Assert.Equal((1, false, (int?)null), (last.Data.Count, last.Meta.HasMore, last.Meta.NextPage));
        Assert.Empty(beyond.Data);
        Assert.Equal((6, 81, 5, false, (int?)null), (beyond.Meta.Page, beyond.Meta.TotalEntries, beyond.Meta.TotalPages, beyond.Meta.HasMore, beyond.Meta.NextPage));
        Assert.Empty(far.Data);
        Assert.Equal(int.MaxValue, far.Meta.Page);
    }

    [Fact]
    public async Task TheBrowseComparesTheProviderDateWithTodayAsText()
    {
        // On the preview's release day the browse ranks it as released and newest.
        await using var host = await CatalogReadTestHost.CreateAsync(fixture, new DateTimeOffset(2027, 3, 5, 0, 0, 0, TimeSpan.Zero));

        var first = await host.SearchAsync(string.Empty);

        Assert.Equal(HorizonHerald, first.Data[0].Id);
        Assert.Equal(CatalogReleaseStatus.Released, first.Data[0].ReleaseStatus);
        Assert.True(first.Data[0].IsReleased);
    }

    [Fact]
    public async Task TheBrowseOrdersANonIsoProviderDateAsTextNotAsADate()
    {
        // PostgreSQL casts "2026-2-1" and "2025-9-1" to dates, but as text they compare
        // differently: "2026-2-1" sorts after today's "2026-11-17", so it counts as
        // unreleased and goes last, and "2025-9-1" sorts after "2025-12-05" and before
        // "2026-01-15". As dates they would sit among February 2026 and between
        // 2025-09-23 and 2025-08-01.
        await using var host = await CatalogReadTestHost.CreateAsync(fixture);
        try
        {
            await SeedConceptsAsync(
                new SeededConcept(SeededId(7), "Textual Dawn", [], ReleasedAt: "2026-2-1"),
                new SeededConcept(SeededId(8), "Textual Dusk", [], ReleasedAt: "2025-9-1"));

            var all = await host.AllAsync(string.Empty);

            Assert.Equal(83, all.Count);
            Assert.Equal([HorizonHerald, SeededId(7)], all.TakeLast(2).Select(static card => card.Id));
            var dusk = all.Select(static card => card.Id).ToList().IndexOf(SeededId(8));
            Assert.Equal(("Alpha Card", "Birds of Paradise"), (all[dusk - 1].Name, all[dusk + 1].Name));
        }
        finally
        {
            await fixture.ResetAsync(Cancellation);
        }
    }

    // Name search (catalog-management: A name or face name is searched; weak overlap; rules text).

    [Theory]
    [InlineData("q=lightning%20bolt", "Lightning Bolt")]
    [InlineData("q=LIGHTNING%20BOLT", "Lightning Bolt")]
    [InlineData("q=ightning%20bol", "Lightning Bolt")]
    [InlineData("q=bolt", "Lightning Bolt")]
    [InlineData("q=lightnin%20bolt", "Lightning Bolt")]
    [InlineData("q=the%20lightning%20bolt%20of%20doom", "Lightning Bolt")]
    [InlineData("q=petty%20theft", "Brazen Borrower // Petty Theft")]
    [InlineData("q=borrower%20theft", "Brazen Borrower // Petty Theft")]
    [InlineData("q=j%C3%B6tun", "Jötun Grunt")]
    [InlineData("q=s%C3%A9ance", "Séance")]
    [InlineData("q=counterspel", "Counterspell")]
    public async Task ANameOrFaceNameMatchReturnsTheConceptOnce(string query, string expected)
    {
        await using var host = await CatalogReadTestHost.CreateAsync(fixture);

        var response = await host.SearchAsync(query);

        Assert.Equal(CatalogSearchMode.Search, response.Meta.Mode);
        Assert.Equal(expected, response.Data[0].Name);
        Assert.Single(response.Data, card => card.Name == expected);
    }

    [Fact]
    public async Task ExactAndPrefixMatchesRankBeforeLooserOnes()
    {
        await using var host = await CatalogReadTestHost.CreateAsync(fixture);

        Assert.Equal(
            ["Lightning Bolt", "Burst Lightning", "Lightning Helix", "Lightning Strike"],
            await host.NamesAsync("q=lightning"));
        Assert.Equal(
            ["Lightning Bolt", "Burst Lightning", "Lightning Helix", "Lightning Strike"],
            await host.NamesAsync("q=light"));
        var paged = await host.NamesAsync("q=paged%20card%2001");
        Assert.Equal("Paged Card 01", paged[0]);
    }

    // Typo tolerance. The token predicate allows an edit distance of 1 for a query
    // token of up to 4 characters and 2 for a longer one, and only between tokens with the
    // same first letter. None of these queries is a substring or a prefix of the name, so
    // only the levenshtein_less_equal branch can match them.

    [Theory]
    [InlineData("q=lightnign%20bolt", "Lightning Bolt")] // 9 characters, transposition: distance 2
    [InlineData("q=lightning%20hleix", "Lightning Helix")] // 5 characters, distance 2
    [InlineData("q=lightning%20bilt", "Lightning Bolt")] // 4 characters, distance 1
    public async Task ATypoWithinTheEditDistanceForItsLengthMatches(string query, string expected)
    {
        await using var host = await CatalogReadTestHost.CreateAsync(fixture);

        Assert.Equal([expected], await host.NamesAsync(query));
    }

    [Theory]
    [InlineData("q=lightning%20blot")] // 4 characters, transposition: distance 2
    [InlineData("q=lightning%20hlexi")] // 5 characters, distance 3
    [InlineData("q=lightning%20volt")] // distance 1, but a different first letter
    public async Task ATypoBeyondTheEditDistanceOrWithAnotherFirstLetterDoesNotMatch(string query)
    {
        // "lightning" alone matches four names, so the second token decides; the coverage
        // threshold needs both, and no fuzzy score admits a row.
        await using var host = await CatalogReadTestHost.CreateAsync(fixture);

        Assert.Empty(await host.NamesAsync(query));
    }

    // Ranking buckets. These concepts are inserted for one test and the fixture is reset
    // afterwards. Each pair ties on every later sort key that would otherwise put them in
    // the opposite order, so only the bucket under test orders them.

    [Fact]
    public async Task AnExactFaceNameRanksAheadOfANameTokenMatch()
    {
        await using var host = await CatalogReadTestHost.CreateAsync(fixture);
        try
        {
            // Bucket 1 against bucket 2. Both match both tokens in name and faces, and both
            // have a similarity of 1, so without bucket 1 the higher print count would win.
            await SeedConceptsAsync(
                new SeededConcept(SeededId(1), "Zephyr Quill // Gale Ward", ["Zephyr Quill", "Gale Ward"], PrintCount: 1),
                new SeededConcept(SeededId(2), "Zephyr // Quill", ["Zephyr", "Quill"], PrintCount: 50));

            Assert.Equal(
                ["Zephyr Quill // Gale Ward", "Zephyr // Quill"],
                await host.NamesAsync("q=zephyr%20quill"));
        }
        finally
        {
            await fixture.ResetAsync(Cancellation);
        }
    }

    [Fact]
    public async Task SimilarityBucketsRankAheadOfTokenCountsBelowTheCoverageThreshold()
    {
        await using var host = await CatalogReadTestHost.CreateAsync(fixture);
        try
        {
            // "rnival quasar" is a substring of every name, but only "quasar" matches a token,
            // which is below the two the coverage threshold needs, so these rank in the
            // similarity buckets. Their strong and weak scores are equal:
            // 0.75 (bucket 5), 0.647 and 0.619 (bucket 6), and 0.571 (bucket 7). The
            // two-face concepts also match "quasar" in a face, which wins the face-token key
            // whenever two of them share a bucket. Without bucket 5 the second concept would
            // come first; without bucket 6 the last would come before the third.
            await SeedConceptsAsync(
                new SeededConcept(SeededId(3), "Carnival Quasar", []),
                new SeededConcept(SeededId(4), "Carnival Quasars // Ox", ["Carnival Quasars", "Ox"]),
                new SeededConcept(SeededId(5), "Carnival Quasar Ray", []),
                new SeededConcept(SeededId(6), "Carnival Quasar Hunt // Ox", ["Carnival Quasar Hunt", "Ox"]));

            Assert.Equal(
                ["Carnival Quasar", "Carnival Quasars // Ox", "Carnival Quasar Ray", "Carnival Quasar Hunt // Ox"],
                await host.NamesAsync("q=rnival%20quasar"));
        }
        finally
        {
            await fixture.ResetAsync(Cancellation);
        }
    }

    [Theory]
    [InlineData("q=any%20target")]
    [InlineData("q=deal%203%20damage")]
    public async Task OnlyRulesTextMatchingIsNotASearchMatch(string query)
    {
        await using var host = await CatalogReadTestHost.CreateAsync(fixture);

        var names = await host.NamesAsync(query);

        Assert.DoesNotContain("Lightning Bolt", names);
    }

    [Fact]
    public async Task AWeakSharedTokenIsSuppressed()
    {
        await using var host = await CatalogReadTestHost.CreateAsync(fixture);

        // "lightning" alone matches four names; with an unrelated second token the
        // coverage threshold (both tokens) fails and no fuzzy score rescues them.
        Assert.Equal(4, (await host.NamesAsync("q=lightning")).Count);
        Assert.Empty(await host.NamesAsync("q=lightning%20zebra"));
    }

    [Theory]
    [InlineData("q=%25", "Percent % Mage")]
    [InlineData("q=_", "Under_score Adept")]
    [InlineData("q=%5C", "Back\\slash Familiar")]
    [InlineData("q=t%25%20mage", null)]
    [InlineData("q=under_", "Under_score Adept")]
    public async Task WildcardCharactersMatchOnlyLiterally(string query, string? expected)
    {
        // % and _ are escaped, so they match only themselves, never every name.
        await using var host = await CatalogReadTestHost.CreateAsync(fixture);

        var names = await host.NamesAsync(query);

        if (expected is null)
        {
            Assert.DoesNotContain("Percent % Mage", names);
        }
        else
        {
            Assert.Contains(expected, names);
            Assert.True(names.Count <= 2, string.Join(", ", names));
        }
    }

    [Fact]
    public async Task ATokenlessQueryIsAnswered()
    {
        // A query with no search tokens still orders and answers; ordering by a literal 0
        // would make PostgreSQL refuse it (42P10).
        await using var host = await CatalogReadTestHost.CreateAsync(fixture);

        var response = await host.SearchAsync("q=the");

        Assert.Equal(CatalogSearchMode.Search, response.Meta.Mode);
        Assert.All(response.Data, static card => Assert.Contains("the", card.Name, StringComparison.OrdinalIgnoreCase));
        Assert.Contains(response.Data, static card => card.Name == "The One Ring");
    }

    [Fact]
    public async Task GreekNamesMatchTheUnicodeLowercasingWithoutFinalSigma()
    {
        await using var host = await CatalogReadTestHost.CreateAsync(fixture);

        // Upper case lowercases to the stored σ form, so it matches; a typed final ς is a
        // different letter and does not.
        Assert.Equal([Odysseus], (await host.AllAsync("q=%CE%9F%CE%94%CE%A5%CE%A3%CE%A3%CE%95%CE%A5%CE%A3")).Select(static card => card.Id));
        Assert.Equal([Odysseus], (await host.AllAsync("q=%CE%BF%CE%B4%CF%85%CF%83%CF%83%CE%B5%CF%85%CF%83")).Select(static card => card.Id));
        Assert.Empty(await host.AllAsync("q=%CE%BF%CE%B4%CF%85%CF%83%CF%83%CE%B5%CF%85%CF%82"));
    }

    [Fact]
    public async Task AccentedNamesNeedTheirAccents()
    {
        // The SQL side tokenizes names on [^a-z0-9]+, so the unaccented spelling shares no
        // token with the accented name.
        await using var host = await CatalogReadTestHost.CreateAsync(fixture);

        Assert.DoesNotContain("Séance", await host.NamesAsync("q=seance"));
        Assert.DoesNotContain("Jötun Grunt", await host.NamesAsync("q=jotun"));
    }

    [Fact]
    public async Task AnotherProvidersConceptIsNeverRead()
    {
        await using var host = await CatalogReadTestHost.CreateAsync(fixture);

        Assert.Empty(await host.NamesAsync("q=cross%20source%20sentinel"));
        Assert.Null(await host.CardAsync(OtherProviderConcept));
        Assert.Null(await host.PrintsAsync(OtherProviderConcept));
        Assert.Null(await host.PrintAsync(OtherProviderPrint));
        Assert.DoesNotContain((await host.FilterOptionsAsync()).Sets, static set => set.Code == "OTH");
    }

    [Fact]
    public async Task AnUnknownIdentifierReadsAsMissing()
    {
        await using var host = await CatalogReadTestHost.CreateAsync(fixture);

        Assert.Null(await host.CardAsync(Guid.Parse("00000000-0000-4000-8000-000000000000")));
        Assert.Null(await host.PrintsAsync(Guid.Parse("00000000-0000-4000-8000-000000000000")));
        Assert.Null(await host.PrintAsync(Guid.Parse("00000000-0000-4000-8000-000000000000")));
        Assert.Null(await host.PrintAsync(LightningBolt));
    }

    // Special products (catalog-management: A special-product concept is searched).

    [Fact]
    public async Task ArtSeriesConceptsAreLeftOutOfSearchButKeepTheirDetail()
    {
        await using var host = await CatalogReadTestHost.CreateAsync(fixture);

        var rumble = await host.AllAsync("q=earth%20rumble");
        Assert.Equal([EarthRumble], rumble.Select(static card => card.Id));
        Assert.DoesNotContain(BurstLightningArtSeries, (await host.AllAsync("q=burst%20lightning")).Select(static card => card.Id));
        Assert.Contains(BurstLightning, (await host.AllAsync("q=burst%20lightning")).Select(static card => card.Id));

        var detail = await host.CardAsync(EarthRumbleArtSeries);
        Assert.NotNull(detail);
        var prints = await host.PrintsAsync(EarthRumbleArtSeries);
        Assert.Empty(prints!.PrintFamilies);
        var special = Assert.Single(prints.SpecialPrints);
        Assert.True(special.IsSpecialPrint);
        Assert.True((await host.PrintAsync(special.Id))!.IsSpecialPrint);
    }

    // Filters (catalog-management: Print-Aware Catalog Filtering).

    [Fact]
    public async Task SetAndRarityMustBeSatisfiedByTheSamePrint()
    {
        await using var host = await CatalogReadTestHost.CreateAsync(fixture);

        Assert.Contains(PathToExile, (await host.AllAsync("sets[]=SOC")).Select(static card => card.Id));
        Assert.Contains(PathToExile, (await host.AllAsync("rarities[]=mythic")).Select(static card => card.Id));
        Assert.DoesNotContain(PathToExile, (await host.AllAsync("sets[]=SOC&rarities[]=mythic")).Select(static card => card.Id));
    }

    [Fact]
    public async Task AMatchingPrintRepresentsTheConceptOnce()
    {
        await using var host = await CatalogReadTestHost.CreateAsync(fixture);

        var unfiltered = Assert.Single(await host.AllAsync("q=path%20to%20exile"));
        Assert.Equal(PathToExileSoc159, unfiltered.DisplayPrintId);
        Assert.Equal(PathToExileSoc159, unfiltered.FeaturedPrintId);

        var filtered = Assert.Single(await host.AllAsync("q=path%20to%20exile&rarities[]=mythic&colors[]=W&types[]=instant"));
        Assert.Equal(PathToExileSoc159, filtered.FeaturedPrintId);
        Assert.Equal(PathToExilePza1, filtered.DisplayPrintId);
        Assert.Equal(PathToExilePza1, filtered.DisplayPrint!.Id);
        Assert.Equal("mythic", filtered.DisplayPrint.Rarity);
        Assert.Equal(filtered.DisplayPrint.ImageUri, filtered.ImageUri);
    }

    [Fact]
    public async Task AFilteredSetPrefersTheBasePrintOverItsVariations()
    {
        await using var host = await CatalogReadTestHost.CreateAsync(fixture);

        var tamiyo = Assert.Single(await host.AllAsync("sets[]=SOI&rarities[]=rare"));

        Assert.Equal(TamiyosJournal, tamiyo.Id);
        Assert.Equal(TamiyoSoi265, tamiyo.DisplayPrintId);
        Assert.Equal("265", tamiyo.DisplayPrint!.CollectorNumber);
    }

    [Fact]
    public async Task ColorlessAloneMeansAnEmptyIdentityAndWithAColorMeansNothing()
    {
        await using var host = await CatalogReadTestHost.CreateAsync(fixture);

        var colorless = await host.AllAsync("colors[]=C");
        Assert.Equal(12, colorless.Count);
        Assert.All(colorless, static card => Assert.Empty(card.ColorIdentity));
        Assert.All(colorless, static card => Assert.Equal(["{C}"], card.ColorIdentitySymbols.Select(static token => token.Symbol)));

        Assert.Empty(await host.AllAsync("colors[]=C&colors[]=R"));
        Assert.Empty(await host.AllAsync("colors[]=r&colors[]=c"));

        var izzet = await host.AllAsync("colors[]=U&colors[]=R");
        Assert.Equal(["Niv-Mizzet Reborn", "Fire // Ice"], izzet.Select(static card => card.Name));
        Assert.All(izzet, static card => Assert.Superset(new HashSet<string>(["U", "R"]), card.ColorIdentity.ToHashSet()));
    }

    [Fact]
    public async Task TypeFragmentsMatchAnySubstringOfTheFullTypeLine()
    {
        await using var host = await CatalogReadTestHost.CreateAsync(fixture);

        // "elf" is not an offered top-level type, yet it matches subtypes as a substring.
        var elves = await host.NamesAsync("types[]=ELF");
        Assert.Equal(["Llanowar Elves", "Under_score Adept"], elves);
        Assert.DoesNotContain("Elf", (await host.FilterOptionsAsync()).Types);

        var either = await host.NamesAsync("types[]=elf&types[]=saga");
        Assert.Superset(elves.ToHashSet(), either.ToHashSet());
        Assert.Contains("History of Benalia", either);

        Assert.Equal(15, (await host.AllAsync("types[]=instant")).Count);
        Assert.Empty(await host.AllAsync("types[]=%25"));
        Assert.Empty(await host.AllAsync("types[]=_"));
    }

    // Detail and grouped prints (catalog-management: Oracle And Print Detail With Variation Families).

    [Fact]
    public async Task OracleDetailHasSeveralPrintFamiliesWithNestedVariations()
    {
        await using var host = await CatalogReadTestHost.CreateAsync(fixture);

        var grouped = (await host.PrintsAsync(TamiyosJournal))!;

        Assert.Equal(TamiyosJournal, grouped.OracleCardId);
        Assert.Equal(TamiyoPsoi265s, grouped.FeaturedPrintId);
        Assert.Equal(
            ["PSOI 265s", "SOI 265", "INR 272", "SIR 260", "J22 800", "PLST SOI-265"],
            grouped.PrintFamilies.Select(static family => $"{family.BasePrint.SetCode} {family.BasePrint.CollectorNumber}"));
        var soi = grouped.PrintFamilies[1];
        Assert.Equal(TamiyoSoi265, soi.RootPrintId);
        Assert.Equal(["265†a", "265†b", "265†c", "265†d", "265†e"], soi.Variations.Select(static print => print.CollectorNumber));
        Assert.All(soi.Variations, static print => Assert.True(print.IsVariation));
        Assert.All(soi.Variations, static print => Assert.Equal(TamiyoSoi265, print.VariationRootPrintId));
        Assert.Equal(["265s†"], grouped.PrintFamilies[0].Variations.Select(static print => print.CollectorNumber));
        Assert.Empty(grouped.SpecialPrints);
    }

    [Fact]
    public async Task ABlankTokenPrintIsGroupedAsSpecialAndReportsItselfSpecialEverywhere()
    {
        await using var host = await CatalogReadTestHost.CreateAsync(fixture);

        var grouped = (await host.PrintsAsync(Treasure))!;
        var special = Assert.Single(grouped.SpecialPrints);
        Assert.Equal(TreasureBlankToken, special.Id);
        Assert.Equal("token", special.Layout);
        Assert.True(special.IsSpecialPrint);
        Assert.All(grouped.PrintFamilies, static family => Assert.False(family.BasePrint.IsSpecialPrint));

        // The print detail reports the same flag the grouping used.
        var detail = (await host.PrintAsync(TreasureBlankToken))!;
        Assert.True(detail.IsSpecialPrint);
        Assert.True(CatalogReadTestHost.Wire(detail).GetProperty("is_special_print").GetBoolean());
    }

    [Fact]
    public async Task LedgerClerkPrintsFollowTheDisplayKey()
    {
        await using var host = await CatalogReadTestHost.CreateAsync(fixture);

        var grouped = (await host.PrintsAsync(LedgerClerk))!;
        var keys = grouped.PrintFamilies
            .Select(static family => $"{family.BasePrint.SetCode} {family.BasePrint.CollectorNumber} {family.BasePrint.Id}")
            .ToList();

        Assert.Equal(
            [
                $"LDG 2 {LedgerClerkLdg2}",
                "LDG 7 00000001-0000-4000-8000-0000000000a1",
                "LDG 7 01000000-0000-4000-8000-0000000000a2",
                "LDG 7 7fffffff-ffff-4fff-bfff-ffffffffffff",
                "LDG 7 80000000-0000-4000-8000-000000000001",
                "LDG 7a 60000000-0000-4000-8000-000000000a7a",
                "LDG 7★ 60000000-0000-4000-8000-000000000a75",
                "LDG 10 60000000-0000-4000-8000-000000000a10",
                "LDG 123456789012345678901234567890 60000000-0000-4000-8000-000000000a99",
                "PVW 1 60000000-0000-4000-8000-000000000b01"
            ],
            keys);
        var preview = grouped.PrintFamilies[^1].BasePrint;
        Assert.Equal((false, CatalogReleaseStatus.Preview), (preview.IsReleased, preview.ReleaseStatus));
    }

    [Fact]
    public async Task APrintIdentifierReturnsThatExactPrint()
    {
        await using var host = await CatalogReadTestHost.CreateAsync(fixture);

        var print = (await host.PrintAsync(LedgerClerkLdg2))!;

        Assert.Equal(LedgerClerkLdg2, print.Id);
        Assert.Equal(LedgerClerk, print.OracleCardId);
        Assert.Equal(("LDG", "Ledger Proving Grounds", "2"), (print.SetCode, print.SetName, print.CollectorNumber));
        Assert.Equal("60000000-0000-4000-8000-000000000a02", print.Payload.GetProperty("id").GetString());
        Assert.Empty(print.PurchaseLinks);
        var wire = CatalogReadTestHost.Wire(print);
        Assert.Equal(JsonValueKind.Object, wire.GetProperty("purchase_links").ValueKind);
        Assert.Equal("0.25", wire.GetProperty("prices").GetProperty("usd").GetString());
    }

    [Fact]
    public async Task OracleDetailTakesReleaseAndTextFromTheConcept()
    {
        await using var host = await CatalogReadTestHost.CreateAsync(fixture);

        var detail = (await host.CardAsync(BrazenBorrower))!;

        Assert.Equal("Brazen Borrower // Petty Theft", detail.Name);
        Assert.Equal(2, detail.FaceCount);
        Assert.Equal(["Brazen Borrower", "Petty Theft"], detail.CardFaces.Select(static face => face.Name));
        Assert.Equal(13, detail.Legalities.Count);
        Assert.Equal(JsonValueKind.Object, detail.Payload.ValueKind);
        Assert.Equal(CatalogReleaseStatus.Released, detail.ReleaseStatus);
    }

    // ADDED presentation scenarios over the fixture.

    [Fact]
    public async Task APreviewPrintBecomesReleasedOnItsReleaseDay()
    {
        var previewPrint = Guid.Parse("60000000-0000-4000-8000-000000000b02");
        await using (var dayBefore = await CatalogReadTestHost.CreateAsync(fixture, new DateTimeOffset(2027, 3, 4, 23, 59, 59, TimeSpan.Zero)))
        {
            var print = (await dayBefore.PrintAsync(previewPrint))!;
            Assert.Equal((false, CatalogReleaseStatus.Preview), (print.IsReleased, print.ReleaseStatus));
            var card = (await dayBefore.CardAsync(HorizonHerald))!;
            Assert.Equal(CatalogReleaseStatus.Preview, card.ReleaseStatus);
        }

        await using (var releaseDay = await CatalogReadTestHost.CreateAsync(fixture, new DateTimeOffset(2027, 3, 5, 0, 0, 0, TimeSpan.Zero)))
        {
            var print = (await releaseDay.PrintAsync(previewPrint))!;
            Assert.Equal((true, CatalogReleaseStatus.Released), (print.IsReleased, print.ReleaseStatus));
            var card = (await releaseDay.CardAsync(HorizonHerald))!;
            Assert.Equal(CatalogReleaseStatus.Released, card.ReleaseStatus);
        }
    }

    // catalog-management "Catalog Data Date". The fixture's latest completed import is the
    // seed ...002, whose null finish time sorts first; ...001 (snapshot) and ...004 (seed)
    // are older completed MTG Scryfall imports, ...003 another provider's, and ...005,
    // ...006, and ...007 are started, failed, and skipped. No row has a source time.

    private static readonly Guid[] FixtureImports =
    [
        .. Enumerable.Range(1, 7).Select(static index => Guid.Parse($"10000000-0000-0000-0000-00000000000{index}"))
    ];

    private static Guid FixtureImport(int index) => FixtureImports[index - 1];

    private async Task RestoreImportSourceTimesAsync()
    {
        foreach (var import in FixtureImports)
        {
            await fixture.SetImportSourceUpdatedAtAsync(import, null, CancellationToken.None);
        }
    }

    [Fact]
    public async Task TheLatestCompletedImportsSourceTimeDatesTheDetail()
    {
        await using var host = await CatalogReadTestHost.CreateAsync(fixture);
        try
        {
            await fixture.SetImportSourceUpdatedAtAsync(FixtureImport(2), new DateTime(2026, 6, 14, 23, 30, 0), Cancellation);

            // Older completed imports, and imports that did not complete or belong to
            // another provider, all hold later source times; none of them decides.
            await fixture.SetImportSourceUpdatedAtAsync(FixtureImport(1), new DateTime(2026, 9, 1, 0, 0, 0), Cancellation);
            await fixture.SetImportSourceUpdatedAtAsync(FixtureImport(4), new DateTime(2026, 9, 2, 0, 0, 0), Cancellation);
            await fixture.SetImportSourceUpdatedAtAsync(FixtureImport(3), new DateTime(2026, 10, 3, 0, 0, 0), Cancellation);
            await fixture.SetImportSourceUpdatedAtAsync(FixtureImport(5), new DateTime(2026, 10, 5, 0, 0, 0), Cancellation);
            await fixture.SetImportSourceUpdatedAtAsync(FixtureImport(6), new DateTime(2026, 10, 6, 0, 0, 0), Cancellation);
            await fixture.SetImportSourceUpdatedAtAsync(FixtureImport(7), new DateTime(2026, 10, 7, 0, 0, 0), Cancellation);

            var us = (await host.CardAsync(LightningBolt, DisplayLocales.EnglishUnitedStates))!;
            var gb = (await host.CardAsync(LightningBolt, DisplayLocales.EnglishGreatBritain))!;

            var expected = new DateTimeOffset(2026, 6, 14, 23, 30, 0, TimeSpan.Zero);
            Assert.Equal(expected, us.CatalogDataAsOf);
            Assert.Equal(TimeSpan.Zero, us.CatalogDataAsOf!.Value.Offset);
            Assert.Equal("Jun 14, 2026", us.CatalogDataAsOfDisplay);
            Assert.Equal("14 Jun 2026", gb.CatalogDataAsOfDisplay);
            Assert.Equal("2026-06-14T23:30:00+00:00", CatalogReadTestHost.Wire(us).GetProperty("catalog_data_as_of").GetString());
        }
        finally
        {
            await RestoreImportSourceTimesAsync();
        }
    }

    [Fact]
    public async Task AnUntimedLatestImportLeavesTheDateUnknownWithoutFallingBack()
    {
        await using var host = await CatalogReadTestHost.CreateAsync(fixture);

        var untimed = (await host.CardAsync(LightningBolt))!;
        Assert.Null(untimed.CatalogDataAsOf);
        Assert.Null(untimed.CatalogDataAsOfDisplay);
        var wire = CatalogReadTestHost.Wire(untimed);
        Assert.Equal(JsonValueKind.Null, wire.GetProperty("catalog_data_as_of").ValueKind);
        Assert.Equal(JsonValueKind.Null, wire.GetProperty("catalog_data_as_of_display").ValueKind);

        try
        {
            // An older completed import's time is not a stand-in for the latest one's.
            await fixture.SetImportSourceUpdatedAtAsync(FixtureImport(1), new DateTime(2026, 9, 1, 0, 0, 0), Cancellation);

            var detail = (await host.CardAsync(LightningBolt))!;
            Assert.Null(detail.CatalogDataAsOf);
            Assert.Null(detail.CatalogDataAsOfDisplay);
        }
        finally
        {
            await RestoreImportSourceTimesAsync();
        }
    }

    [Fact]
    public async Task AnAbsentCardReadsNoImport()
    {
        await using var host = await CatalogReadTestHost.CreateAsync(fixture);

        Assert.Null(await host.CardAsync(Guid.Parse("00000000-0000-4000-8000-000000000000")));

        Assert.NotEmpty(host.Statements.All);
        Assert.DoesNotContain(host.Statements.All, static statement => statement.Contains("catalog_imports", StringComparison.Ordinal));
    }

    [Fact]
    public async Task OracleTextSymbolsCarrySeedMetadata()
    {
        await using var host = await CatalogReadTestHost.CreateAsync(fixture);

        var glyph = (await host.CardAsync(GlyphOddity))!;

        // {Z} is in the checked-in symbology copy, so it is known;
        // the unknown-symbol defaults are covered by the rule tests.
        Assert.Equal(["{2}", "{Z}"], glyph.ManaSymbols.Select(static token => token.Symbol));
        var line = glyph.OracleTextLines[0];
        Assert.Equal("{T}, {Q}: Add {C}{Z}.", line.Text);
        Assert.All(
            line.Segments.Where(static segment => segment.Kind == CatalogOracleTextSegmentKind.Symbol),
            static segment => Assert.IsType<CatalogKnownSymbolToken>(segment.Token));
        Assert.Equal(["{C}"], glyph.ColorIdentitySymbols.Select(static token => token.Symbol));
    }

    [Fact]
    public async Task OnlyEurPricesDisplayEurosForAUsEnglishReader()
    {
        await using var host = await CatalogReadTestHost.CreateAsync(fixture);

        var print = (await host.PrintAsync(PartialPortraitPrint, DisplayLocales.EnglishUnitedStates))!;

        Assert.Equal(new CatalogPricesDisplay(Eur: "€0.35", EurFoil: "€1.20"), print.PricesDisplay);
        Assert.Equal(new CatalogPrices(null, null, null, 0.35m, 1.20m, null), print.Prices);
        var wire = CatalogReadTestHost.Wire(print).GetProperty("prices_display");
        Assert.False(wire.TryGetProperty("usd", out _));
        Assert.False(wire.TryGetProperty("tix", out _));
    }

    [Fact]
    public async Task ABritishEnglishReaderSeesEurosAndDayMonthYearDates()
    {
        await using var host = await CatalogReadTestHost.CreateAsync(fixture);

        var british = (await host.PrintAsync(LedgerClerkLdg2, DisplayLocales.EnglishGreatBritain))!;
        var american = (await host.PrintAsync(LedgerClerkLdg2, DisplayLocales.EnglishUnitedStates))!;

        Assert.Equal(new CatalogPricesDisplay(Eur: "€0.20", EurFoil: "€0.90"), british.PricesDisplay);
        Assert.Equal("26 Sep 2025", british.ReleasedAtDisplay);
        Assert.Equal(new CatalogPricesDisplay(Usd: "$0.25", UsdFoil: "$1.10"), american.PricesDisplay);
        Assert.Equal("Sep 26, 2025", american.ReleasedAtDisplay);

        // public-api "Prefer the saved actor locale": only the display fields follow the
        // locale; the raw prices and release date are the same for both readers.
        Assert.Equal(american.Prices, british.Prices);
        Assert.Equal(american.ReleasedAt, british.ReleasedAt);
        Assert.Equal(new DateOnly(2025, 9, 26), british.ReleasedAt);
        Assert.True(JsonElement.DeepEquals(
            CatalogReadTestHost.Wire(american).GetProperty("prices"),
            CatalogReadTestHost.Wire(british).GetProperty("prices")));
        Assert.Equal(
            CatalogReadTestHost.Wire(american).GetProperty("released_at").GetString(),
            CatalogReadTestHost.Wire(british).GetProperty("released_at").GetString());
    }

    [Fact]
    public async Task APrintWithNoImageAtAnySizeHasNullImages()
    {
        await using var host = await CatalogReadTestHost.CreateAsync(fixture);

        var lost = (await host.PrintAsync(LostEtchingPrint))!;
        Assert.Null(lost.ImageUri);
        Assert.Null(lost.ThumbnailUri);
        var face = Assert.Single(lost.CardFaces);
        Assert.Equal((null, null, null), (face.ImageUri, face.ModalImageUri, face.ThumbnailUri));
        Assert.Contains(lost.Id, (await host.AllAsync("q=lost%20etching")).Select(static card => card.DisplayPrintId!.Value));

        // A missing normal image falls back to the large one on the face, while the print's
        // own image_uri is the stored link, which is null here.
        var partial = (await host.PrintAsync(PartialPortraitPrint))!;
        Assert.Null(partial.ImageUri);
        Assert.EndsWith(".jpg?1767225600", partial.CardFaces[0].ImageUri, StringComparison.Ordinal);
        Assert.Contains("/large/", partial.CardFaces[0].ImageUri, StringComparison.Ordinal);
        Assert.Contains("/small/", partial.ThumbnailUri, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FilterOptionsListSetsNewestFirstRaritiesByRankAndTopLevelTypes()
    {
        await using var host = await CatalogReadTestHost.CreateAsync(fixture);

        var options = await host.FilterOptionsAsync();

        Assert.Equal(["common", "uncommon", "rare", "mythic", "special"], options.Rarities);
        Assert.Equal(
            ["Artifact", "Basic", "Battle", "Creature", "Enchantment", "Instant", "Kindred", "Land", "Legendary", "Planeswalker", "Snow", "Sorcery", "Token"],
            options.Types);
        Assert.Equal("PVW", options.Sets[0].Code);
        Assert.Equal(["HOC", "THOB"], options.Sets.Skip(1).Take(2).Select(static set => set.Code));
        Assert.Equal("PMEI", options.Sets[^1].Code);
        Assert.DoesNotContain(options.Sets, static set => set.Code == "TST");
        var dates = options.Sets.Select(static set => set.ReleasedAt).ToList();
        Assert.Equal(NewestFirstUndatedFirst(dates), dates);
    }

    [Fact]
    public async Task UndatedSetsComeFirstInTheFilterOptionsInCodeOrder()
    {
        // Sets order by released_at descending, and PostgreSQL puts NULL first under DESC.
        // The fixture has no undated set, so two are inserted, each with one print.
        await using var host = await CatalogReadTestHost.CreateAsync(fixture);
        try
        {
            await ExecuteAsMigratorAsync(
                $"""
                INSERT INTO public.catalog_sets (code, scryfall_id, name, released_at, icon_svg_uri, inserted_at, updated_at) VALUES
                    ('UNB', '70000000-0000-4000-8000-000000000b01', 'Undated B', NULL, NULL, '2026-01-01', '2026-01-01'),
                    ('UNA', '70000000-0000-4000-8000-000000000b02', 'Undated A', NULL, NULL, '2026-01-01', '2026-01-01');
                {CopyPrintSql(LedgerClerkLdg2, Guid.Parse("70000000-0000-4000-8000-000000000a01"), "UNB", "Undated B")}
                {CopyPrintSql(LedgerClerkLdg2, Guid.Parse("70000000-0000-4000-8000-000000000a02"), "UNA", "Undated A")}
                """,
                Cancellation);

            var options = await host.FilterOptionsAsync();

            Assert.Equal(["UNA", "UNB", "PVW"], options.Sets.Take(3).Select(static set => set.Code));
            Assert.All(options.Sets.Take(2), static set => Assert.Null(set.ReleasedAt));
            var dates = options.Sets.Select(static set => set.ReleasedAt).ToList();
            Assert.Equal(NewestFirstUndatedFirst(dates), dates);
        }
        finally
        {
            await fixture.ResetAsync(Cancellation);
        }
    }

    // Read-only statements, NUL handling, privilege loss, and cancellation.

    /// <summary>
    /// modern-dotnet-platform <c>Prove read-only catalog access</c>: every catalog
    /// operation sends only reads, as the web role, and no catalog row changes.
    /// </summary>
    [Fact]
    public async Task EveryStatementTheServiceSendsIsARead()
    {
        await using var host = await CatalogReadTestHost.CreateAsync(fixture);
        var before = await fixture.CaptureCatalogRowDigestAsync(Cancellation);

        foreach (var query in new[]
                 {
                     "", "q=lightning%20bolt", "q=%25", "q=the", "sets[]=SOI&rarities[]=rare",
                     "colors[]=C", "colors[]=C&colors[]=R", "colors[]=U&colors[]=R&types[]=creature&q=niv"
                 })
        {
            await host.SearchAsync(query);
        }

        await host.CardAsync(TamiyosJournal);
        await host.PrintsAsync(TamiyosJournal);
        await host.PrintAsync(TamiyoSoi265);
        await host.FilterOptionsAsync();

        var statements = host.Statements.All;
        Assert.NotEmpty(statements);
        Assert.All(statements, static statement =>
        {
            Assert.True(ReadOnlyCommandPolicy.IsRead(statement), statement);
            Assert.StartsWith("SELECT", statement.TrimStart(), StringComparison.Ordinal);
        });

        // The reads ran as the web role, the role the production catalog context uses.
        await using (var connection = await host.DataSource.OpenConnectionAsync(Cancellation))
        {
            await using var command = new NpgsqlCommand("SELECT current_user", connection);
            Assert.Equal(PostgreSqlFixture.WebRole, await command.ExecuteScalarAsync(Cancellation));
        }

        Assert.Equal(before, await fixture.CaptureCatalogRowDigestAsync(Cancellation));
    }

    [Theory]
    [InlineData("q=bo%00lt")]
    [InlineData("colors[]=%00")]
    [InlineData("sets[]=%00")]
    [InlineData("rarities[]=%00&q=bolt")]
    [InlineData("types[]=elf%00")]
    public async Task ANulValueMatchesNothingWithoutReachingTheDatabase(string query)
    {
        await using var host = await CatalogReadTestHost.CreateAsync(fixture);

        var response = await host.SearchAsync(query);

        Assert.Empty(response.Data);
        Assert.Equal((0, 1, false, (int?)null), (response.Meta.TotalEntries, response.Meta.TotalPages, response.Meta.HasMore, response.Meta.NextPage));
        Assert.Empty(host.Statements.All);
    }

    [Fact]
    public async Task ANulAlongsideStorableFilterValuesIsADroppedAlternative()
    {
        await using var host = await CatalogReadTestHost.CreateAsync(fixture);

        var tamiyo = await host.AllAsync("sets[]=S%00OI&sets[]=SOI&rarities[]=rare");

        Assert.Equal([TamiyosJournal], tamiyo.Select(static card => card.Id));
        Assert.All(host.Statements.All, static statement => Assert.DoesNotContain('\0', statement));
    }

    [Fact]
    public async Task APrivilegeLostMidServiceInvalidatesReadinessAndReportsUnavailable()
    {
        await using var host = await CatalogReadTestHost.CreateAsync(fixture);
        Assert.NotEmpty((await host.SearchAsync(string.Empty)).Data);

        try
        {
            await ExecuteAsMigratorAsync(
                "REVOKE SELECT ON TABLE public.catalog_prints FROM grimoire_web;",
                Cancellation);

            var search = await Assert.ThrowsAsync<CatalogReadUnavailableException>(() => host.SearchAsync(string.Empty));
            Assert.Equal(CatalogState.Incompatible, search.State);
            Assert.Equal(CatalogReadFailures.PrivilegeDeniedReason, search.Reason);
            Assert.Equal(1, host.Invalidations.Count);

            await Assert.ThrowsAsync<CatalogReadUnavailableException>(() => host.PrintAsync(TamiyoSoi265));
            await Assert.ThrowsAsync<CatalogReadUnavailableException>(() => host.PrintsAsync(TamiyosJournal));
            await Assert.ThrowsAsync<CatalogReadUnavailableException>(() => host.FilterOptionsAsync());
            Assert.Equal(4, host.Invalidations.Count);
        }
        finally
        {
            await fixture.ResetAsync(Cancellation);
        }
    }

    [Fact]
    public async Task APreCancelledReadSendsNothing()
    {
        await using var host = await CatalogReadTestHost.CreateAsync(fixture);
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            host.Service.SearchAsync(CatalogReadTestHost.Search("q=bolt"), DisplayLocales.EnglishUnitedStates, cancellation.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            host.Service.GetCardAsync(new CatalogIdentifier(LightningBolt), DisplayLocales.EnglishUnitedStates, cancellation.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            host.Service.GetGroupedPrintsAsync(new CatalogIdentifier(LightningBolt), DisplayLocales.EnglishUnitedStates, cancellation.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            host.Service.GetPrintAsync(new CatalogIdentifier(TamiyoSoi265), DisplayLocales.EnglishUnitedStates, cancellation.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            host.Service.GetFilterOptionsAsync(DisplayLocales.EnglishUnitedStates, cancellation.Token));

        Assert.Empty(host.Statements.All);
        Assert.Equal(0, host.Invalidations.Count);
    }

    [Fact]
    public async Task ACancellationDuringAReadStopsIt()
    {
        await using var host = await CatalogReadTestHost.CreateAsync(fixture);

        using (var cancellation = CancellationTokenSource.CreateLinkedTokenSource(Cancellation))
        {
            host.Statements.CancelOnNextCommand = cancellation;
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                host.Service.SearchAsync(CatalogReadTestHost.Search("q=lightning"), DisplayLocales.EnglishUnitedStates, cancellation.Token));
        }

        using (var cancellation = CancellationTokenSource.CreateLinkedTokenSource(Cancellation))
        {
            host.Statements.CancelOnNextCommand = cancellation;
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                host.Service.GetGroupedPrintsAsync(new CatalogIdentifier(TamiyosJournal), DisplayLocales.EnglishUnitedStates, cancellation.Token));
        }

        Assert.Equal(0, host.Invalidations.Count);

        // The service stays usable after a cancelled read.
        Assert.NotEmpty((await host.SearchAsync("q=lightning")).Data);
    }

    // Scenario gaps named by the read-side review: treatments, a stored image link with no
    // sizes, standard-family fields, provider provenance, flavor text, and plain repeated
    // set keys.

    /// <summary>
    /// catalog-management <c>A print has several treatments</c>: the first promotion type,
    /// the first frame effect, the joined finish list, and a non-normal layout, in that
    /// order, on the print detail, its wire form, and the grouped prints.
    /// </summary>
    [Theory]
    [InlineData("cf0d7769-d98e-4cf2-900e-11dc74142c0d", new[] { "Ravnicacity", "Legendary", "Nonfoil / Foil" })]
    [InlineData("ed39ecb5-6c7c-428d-8ff3-7bd30edf00d5", new[] { "Boosterfun", "Inverted", "Nonfoil / Foil", "Adventure" })]
    public async Task APrintsTreatmentLabelsReachItsRepresentationInOrder(string printId, string[] expected)
    {
        await using var host = await CatalogReadTestHost.CreateAsync(fixture);
        var id = Guid.Parse(printId);

        var print = (await host.PrintAsync(id))!;

        Assert.Equal(expected, print.TreatmentLabels);
        Assert.Equal(
            expected,
            CatalogReadTestHost.Wire(print).GetProperty("treatment_labels").EnumerateArray().Select(static label => label.GetString()));

        var grouped = (await host.PrintsAsync(print.OracleCardId))!;
        var listed = grouped.PrintFamilies
            .SelectMany(static family => family.Variations.Prepend(family.BasePrint))
            .Concat(grouped.SpecialPrints)
            .Single(candidate => candidate.Id == id);
        Assert.Equal(expected, listed.TreatmentLabels);
    }

    /// <summary>
    /// catalog-management <c>A print has no image at any size</c>: with a stored
    /// <c>image_uri</c> but no provider image at any size, the print reports the stored
    /// link while its thumbnail and every face image stay <c>null</c>.
    /// </summary>
    [Fact]
    public async Task AStoredImageLinkWithNoImageSizesIsReportedWhileEveryImageStaysNull()
    {
        const string storedLink = "https://cards.scryfall.io/normal/front/6/0/60000000-0000-4000-8000-000000000d03.jpg?1767225600";
        try
        {
            await ExecuteAsMigratorAsync(
                $"UPDATE public.catalog_prints SET image_uri = {Literal(storedLink)} WHERE id = '{LostEtchingPrint}'::uuid;",
                Cancellation);
            await using var host = await CatalogReadTestHost.CreateAsync(fixture);

            var lost = (await host.PrintAsync(LostEtchingPrint))!;

            Assert.Equal(storedLink, lost.ImageUri);
            Assert.Null(lost.ThumbnailUri);
            var face = Assert.Single(lost.CardFaces);
            Assert.Equal((null, null, null), (face.ImageUri, face.ModalImageUri, face.ThumbnailUri));
            var wire = CatalogReadTestHost.Wire(lost);
            Assert.Equal(storedLink, wire.GetProperty("image_uri").GetString());
            Assert.Equal(JsonValueKind.Null, wire.GetProperty("thumbnail_uri").ValueKind);
        }
        finally
        {
            await fixture.ResetAsync(Cancellation);
        }
    }

    /// <summary>
    /// catalog-management <c>A set belongs to a standard family</c>, read side: a print in
    /// a standard family and one outside it report their stored flag and release root, and
    /// the concept reports its stored family print count in search and detail.
    /// </summary>
    [Fact]
    public async Task StandardFamilyFieldsAreReportedAsStored()
    {
        await using var host = await CatalogReadTestHost.CreateAsync(fixture);
        var stored = await ReadStoredFamilyFieldsAsync(NivMizzetMul53, NivMizzetRvr459);
        var storedCount = await ReadStoredScalarAsync<int>(
            $"SELECT standard_family_print_count FROM public.catalog_oracle_cards WHERE id = '{NivMizzetReborn}'::uuid");

        var family = (await host.PrintAsync(NivMizzetMul53))!;
        var other = (await host.PrintAsync(NivMizzetRvr459))!;

        Assert.Equal((true, "MOM"), stored[NivMizzetMul53]);
        Assert.Equal((false, (string?)null), stored[NivMizzetRvr459]);
        Assert.Equal(stored[NivMizzetMul53], (family.IsStandardFamilyPrint, family.StandardReleaseRootCode));
        Assert.Equal(stored[NivMizzetRvr459], (other.IsStandardFamilyPrint, other.StandardReleaseRootCode));
        var otherWire = CatalogReadTestHost.Wire(other);
        Assert.False(otherWire.GetProperty("is_standard_family_print").GetBoolean());
        Assert.Equal(JsonValueKind.Null, otherWire.GetProperty("standard_release_root_code").ValueKind);
        Assert.Equal("MOM", CatalogReadTestHost.Wire(family).GetProperty("standard_release_root_code").GetString());

        var summary = Assert.Single(await host.AllAsync("q=niv-mizzet%20reborn"), static card => card.Id == NivMizzetReborn);
        Assert.Equal(storedCount, summary.StandardFamilyPrintCount);
        Assert.Equal(storedCount, CatalogReadTestHost.Wire(summary).GetProperty("standard_family_print_count").GetInt32());
        Assert.Equal(storedCount, (await host.CardAsync(NivMizzetReborn))!.StandardFamilyPrintCount);
    }

    /// <summary>
    /// catalog-management <c>Provider provenance is inspected</c>: a print reports its
    /// stored provider link and passes its stored payload through unchanged, and its
    /// Oracle concept does the same against the concept row.
    /// </summary>
    [Theory]
    [InlineData("60000000-0000-4000-8000-000000000a02")]
    [InlineData("cf0d7769-d98e-4cf2-900e-11dc74142c0d")]
    [InlineData("60000000-0000-4000-8000-000000000e01")]
    public async Task ProviderProvenanceIsTheStoredLinkAndPayload(string printId)
    {
        await using var host = await CatalogReadTestHost.CreateAsync(fixture);
        var id = Guid.Parse(printId);
        var (storedLink, storedPrintPayload) = await ReadStoredPrintProvenanceAsync(id);

        var print = (await host.PrintAsync(id))!;

        Assert.Equal(storedLink, print.ScryfallUri);
        Assert.True(JsonElement.DeepEquals(storedPrintPayload, print.Payload));
        var wire = CatalogReadTestHost.Wire(print);
        Assert.True(JsonElement.DeepEquals(storedPrintPayload, wire.GetProperty("payload")));
        Assert.Equal(storedLink, wire.GetProperty("scryfall_uri").GetString());

        var storedConceptPayload = await ReadStoredJsonAsync(
            $"SELECT payload::text FROM public.catalog_oracle_cards WHERE id = '{print.OracleCardId}'::uuid");
        var detail = (await host.CardAsync(print.OracleCardId))!;

        Assert.True(JsonElement.DeepEquals(storedConceptPayload, detail.Payload));
        Assert.True(JsonElement.DeepEquals(storedConceptPayload, CatalogReadTestHost.Wire(detail).GetProperty("payload")));
        var conceptLink = storedConceptPayload.TryGetProperty("scryfall_uri", out var link) ? link.GetString() : null;
        Assert.Equal(conceptLink, detail.ScryfallUri);
    }

    /// <summary>
    /// catalog-management <c>Only rules or flavor text matches</c>, flavor half: text that
    /// appears only in a print's flavor text does not return its concept.
    /// </summary>
    [Theory]
    [InlineData("q=tallying%20twig%20snaps")]
    [InlineData("q=carefully%20tallying%20twig%20snaps")]
    public async Task OnlyFlavorTextMatchingIsNotASearchMatch(string query)
    {
        await using var host = await CatalogReadTestHost.CreateAsync(fixture);
        var owners = await ReadStoredGuidsAsync(
            "SELECT DISTINCT oracle_card_id FROM public.catalog_prints WHERE payload->>'flavor_text' LIKE '%tallying twig snaps%'");
        Assert.Equal([LlanowarElves], owners);
        Assert.Contains("tallying twig snaps", (await host.PrintAsync(LlanowarElvesHaloFoil))!.FlavorText, StringComparison.Ordinal);

        var results = await host.AllAsync(query);

        Assert.DoesNotContain(LlanowarElves, results.Select(static card => card.Id));
    }

    /// <summary>
    /// public-api plain repeated keys: <c>sets=SOI&amp;sets=SOC</c> filters the real
    /// catalog to both sets, exactly as the bracket form and the union of each set alone.
    /// </summary>
    [Fact]
    public async Task PlainRepeatedSetKeysFilterRealDataToBothSets()
    {
        await using var host = await CatalogReadTestHost.CreateAsync(fixture);

        var plain = (await host.AllAsync("sets=SOI&sets=SOC")).Select(static card => card.Id).ToList();
        var bracket = (await host.AllAsync("sets[]=SOI&sets[]=SOC")).Select(static card => card.Id).ToList();
        var soi = (await host.AllAsync("sets[]=SOI")).Select(static card => card.Id).ToHashSet();
        var soc = (await host.AllAsync("sets[]=SOC")).Select(static card => card.Id).ToHashSet();

        Assert.Equal(bracket, plain);
        Assert.NotEmpty(soi.Except(soc));
        Assert.NotEmpty(soc.Except(soi));
        Assert.Equal(soi.Union(soc).Order(), plain.Order());
        Assert.Contains(TamiyosJournal, plain);
        Assert.Contains(PathToExile, plain);
    }

    // Helpers for the tests that insert rows. Every caller resets the fixture in a finally
    // block, so inserted rows never reach another test in the collection: the next host
    // migrates and loads the read fixture again.

    private sealed record SeededConcept(Guid Id, string Name, string[] Faces, int PrintCount = 1, string? ReleasedAt = null);

    private static Guid SeededId(int number) =>
        Guid.Parse(string.Create(CultureInfo.InvariantCulture, $"70000000-0000-4000-8000-{number:D12}"));

    /// <summary>
    /// Inserts ordinary concepts with Lightning Bolt's payload (renamed, and redated when
    /// asked), no featured print, and the search text the import derives: the
    /// lowercased name followed by the lowercased face names.
    /// </summary>
    private Task SeedConceptsAsync(params SeededConcept[] concepts)
    {
        var statements = concepts.Select(static concept =>
        {
            var searchText = string.Join(' ', [concept.Name, .. concept.Faces]).ToLowerInvariant();
            var faces = $"ARRAY[{string.Join(", ", concept.Faces.Select(Literal))}]::varchar[]";
            var payload = $"jsonb_set(c.payload, '{{name}}', to_jsonb({Literal(concept.Name)}::text))";
            if (concept.ReleasedAt is not null)
            {
                payload = $"jsonb_set({payload}, '{{released_at}}', to_jsonb({Literal(concept.ReleasedAt)}::text))";
            }

            return string.Create(
                CultureInfo.InvariantCulture,
                $"""
                INSERT INTO public.catalog_oracle_cards
                    (id, game, provider, name, face_names, search_text, featured_print_id, print_count, standard_family_print_count, payload,
                     catalog_import_id, inserted_at, updated_at)
                SELECT '{concept.Id}'::uuid, c.game, c.provider, {Literal(concept.Name)}, {faces}, {Literal(searchText)},
                       NULL, {concept.PrintCount}, {concept.PrintCount}, {payload},
                       c.catalog_import_id, c.inserted_at, c.updated_at
                FROM public.catalog_oracle_cards AS c
                WHERE c.id = '{LightningBolt}'::uuid;
                """);
        });

        return ExecuteAsMigratorAsync(string.Join('\n', statements), Cancellation);
    }

    /// <summary>A copy of an existing print under a new identifier and set.</summary>
    private static string CopyPrintSql(Guid source, Guid id, string setCode, string setName)
    {
        return $"""
            INSERT INTO public.catalog_prints
            SELECT (pg_catalog.jsonb_populate_record(
                NULL::public.catalog_prints,
                pg_catalog.to_jsonb(p) || pg_catalog.jsonb_build_object(
                    'id', '{id}', 'set_code', {Literal(setCode)}, 'set_name', {Literal(setName)}))).*
            FROM public.catalog_prints AS p
            WHERE p.id = '{source}'::uuid;
            """;
    }

    private async Task<Dictionary<Guid, (bool IsStandardFamilyPrint, string? RootCode)>> ReadStoredFamilyFieldsAsync(params Guid[] ids)
    {
        await using var connection = new NpgsqlConnection(fixture.AdminConnectionString);
        await connection.OpenAsync(Cancellation);
        await using var command = new NpgsqlCommand(
            "SELECT id, is_standard_family_print, standard_release_root_code FROM public.catalog_prints WHERE id = ANY (@ids)",
            connection);
        command.Parameters.AddWithValue("ids", ids);
        await using var reader = await command.ExecuteReaderAsync(Cancellation);
        var fields = new Dictionary<Guid, (bool, string?)>();
        while (await reader.ReadAsync(Cancellation))
        {
            fields[reader.GetGuid(0)] = (reader.GetBoolean(1), reader.IsDBNull(2) ? null : reader.GetString(2));
        }

        return fields;
    }

    private async Task<(string? Link, JsonElement Payload)> ReadStoredPrintProvenanceAsync(Guid id)
    {
        await using var connection = new NpgsqlConnection(fixture.AdminConnectionString);
        await connection.OpenAsync(Cancellation);
        await using var command = new NpgsqlCommand(
            "SELECT scryfall_uri, payload::text FROM public.catalog_prints WHERE id = @id",
            connection);
        command.Parameters.AddWithValue("id", id);
        await using var reader = await command.ExecuteReaderAsync(Cancellation);
        Assert.True(await reader.ReadAsync(Cancellation));
        return (reader.IsDBNull(0) ? null : reader.GetString(0), JsonElement.Parse(reader.GetString(1)));
    }

    private async Task<JsonElement> ReadStoredJsonAsync(string sql)
    {
        return JsonElement.Parse(await ReadStoredScalarAsync<string>(sql));
    }

    private async Task<T> ReadStoredScalarAsync<T>(string sql)
    {
        await using var connection = new NpgsqlConnection(fixture.AdminConnectionString);
        await connection.OpenAsync(Cancellation);
        await using var command = new NpgsqlCommand(sql, connection);
        return (T)(await command.ExecuteScalarAsync(Cancellation))!;
    }

    private async Task<List<Guid>> ReadStoredGuidsAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(fixture.AdminConnectionString);
        await connection.OpenAsync(Cancellation);
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync(Cancellation);
        var ids = new List<Guid>();
        while (await reader.ReadAsync(Cancellation))
        {
            ids.Add(reader.GetGuid(0));
        }

        return ids;
    }

    /// <summary>
    /// Runs SQL as the migration role against the loaded read fixture, loading it first
    /// when an earlier test's reset left the database empty.
    /// </summary>
    private async Task ExecuteAsMigratorAsync(string sql, CancellationToken cancellationToken)
    {
        await fixture.EnsureCatalogDataAsync(cancellationToken);
        await fixture.ExecuteMigratorAsync(sql, cancellationToken);
    }

    private static string Literal(string value) => "'" + value.Replace("'", "''", StringComparison.Ordinal) + "'";

    /// <summary>The filter-option set order: undated sets first, then newest release first.</summary>
    private static List<DateOnly?> NewestFirstUndatedFirst(IEnumerable<DateOnly?> dates)
    {
        return [.. dates.OrderByDescending(static date => date is null).ThenByDescending(static date => date)];
    }
}
