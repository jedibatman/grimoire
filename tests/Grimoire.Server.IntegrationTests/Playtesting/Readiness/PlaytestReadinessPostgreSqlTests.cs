using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Capabilities;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.Persistence;
using Grimoire.Server.Features.Decks.Contracts;
using Grimoire.Server.Features.Playtesting.Internal.Adapter;
using Grimoire.Server.Features.Playtesting.Internal.Persistence;
using Grimoire.Server.Features.Playtesting.Internal.Readiness;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.Extensions.DependencyInjection;
using static Grimoire.Server.IntegrationTests.Decks.Construction.DeckCards;
using static Grimoire.Server.IntegrationTests.Playtesting.Readiness.PlaytestReadinessTestHost;
using Codes = Grimoire.Server.Features.Playtesting.Internal.Readiness.PlaytestReadinessCodes;

namespace Grimoire.Server.IntegrationTests.Playtesting.Readiness;

/// <summary>
/// Readiness through the real Decks and Catalog contracts and the ruleset reader: a ready
/// table loaded once, a ban reported once, the withheld-legality case, construction and
/// capability blockers, a catalog that is not Commander-ready, the rules shape gate, the
/// setup read, and each unavailable dependency.
/// </summary>
[Collection(PlaytestReadinessPostgreSqlTestGroup.Name)]
public sealed class PlaytestReadinessPostgreSqlTests(PostgreSqlFixture fixture)
{
    private static readonly Guid UnresolvedSnapshot = Guid.Parse("e2200000-0000-4000-8000-000000000002");

    private static IReadOnlyList<PlaytestReadinessBlocker> DeckBlockers(PlaytestReadinessReport report, Guid deckId) =>
        [.. report.Blockers.Where(blocker => blocker.DeckId == deckId)];

    [Fact]
    public async Task AReadyTableLoadsEachInputOnceAndBuildsTheTableFromThem()
    {
        await using var host = await CreateAsync(fixture);
        var owner = await host.NewUserAsync();
        var (human, opponents) = await host.ReadyTableAsync(owner);
        host.ResetCounts();

        var prepared = await host.PreparedAsync(owner, human, opponents);

        var report = prepared.Report;
        Assert.True(report.Ready, string.Join(", ", report.Blockers.Select(static blocker => blocker.Code)));
        Assert.Empty(report.Blockers);

        // One load of each input.
        Assert.Equal([human, .. opponents], host.Reader.Reads);
        Assert.Equal(0, host.Reader.Lists);
        Assert.Equal((1, 1, 1, 1), (host.Rulesets.Reads, host.Banlists.Reads, host.CatalogReadiness.Reads, host.Cards.Reads));
        // One batch of the distinct cards of all four decks; the contract takes a set, so order is not compared.
        Assert.Equal(new[] { Bears, Island }.Order(), host.Cards.LastOracleCardIds.Order());
        Assert.Equal([human, .. opponents], host.Validation.Calls.Select(static call => call.DeckId));
        Assert.All(host.Validation.Calls, static call => Assert.Equal((null, true), (call.Snapshot, call.CommanderReady)));

        // The report and the table come from the same values.
        var table = prepared.Table;
        Assert.Equal(Seed, table.Seed);
        Assert.Equal(table.SessionFingerprint, report.Facts.SessionFingerprint);
        Assert.Equal(table.Bundle.Digest(), report.Facts.SnapshotDigest);
        Assert.Equal(
            [("p1", human), ("p2", opponents[0]), ("p3", opponents[1]), ("p4", opponents[2])],
            table.Assignments.Select(static assignment => (assignment.PlayerId, assignment.DeckId)));
        Assert.Equal(RulesVersion, table.Bundle.Ruleset!.RulesVersion);
        Assert.Equal(CleanSnapshot.ToString("D"), table.Bundle.Banlist!.Id);
        Assert.Equal(
            ("completed", RulesVersion, (Guid?)CleanSnapshot, "completed", 0, true, table.Bundle.Capabilities!.Version, 0),
            (report.Facts.RulesetStatus, report.Facts.RulesetVersion, report.Facts.BanlistSnapshotId, report.Facts.BanlistStatus,
                report.Facts.BanlistUnresolvedEntryCount, report.Facts.CatalogReady, report.Facts.CapabilityBundleVersion,
                report.Facts.UnsupportedCardCount));
        Assert.All(table.Seats, static seat => Assert.Equal((1, 99, 40L), (seat.Commanders.Length, seat.Library.Length, seat.Life!.Value)));

        // A second preview with the same seed evaluates the same inputs to the same table.
        var again = await host.PreparedAsync(owner, human, opponents);
        Assert.Equal(table.SessionFingerprint, again.Table.SessionFingerprint);
    }

    [Fact]
    public async Task TheRegisteredServicesPrepareThroughTheRealContracts()
    {
        await using var host = await CreateAsync(fixture);
        var owner = await host.NewUserAsync();
        var (human, opponents) = await host.ReadyTableAsync(owner);

        var readiness = host.Decks.Services.GetRequiredService<IPlaytestReadiness>();
        var freshness = host.Decks.Services.GetRequiredService<IPlaytestDeckFreshness>();
        var prepared = Assert.IsType<PlaytestPreparation.Prepared>(
            await readiness.PrepareAsync(owner, Request(human, opponents), Seed, Cancellation));

        Assert.IsType<PlaytestReadiness>(readiness);
        Assert.True(prepared.Report.Ready);
        Assert.IsType<PlaytestFreshness.Fresh>(await freshness.CheckAsync(owner, prepared.Table, Cancellation));
    }

    [Fact]
    public async Task ABanIsCountedOnceFromTheLoadedBanlist()
    {
        await using var host = await CreateAsync(fixture);
        var owner = await host.NewUserAsync();
        var human = await host.DeckAsync(owner, "Human Ban", Bears, (Island, 98), (SolRing, 1));
        var (_, opponents) = await host.ReadyTableAsync(owner);

        var report = (await host.PreparedAsync(owner, human, opponents)).Report;

        Assert.False(report.Ready);
        var blocker = Assert.Single(report.Blockers);
        Assert.Equal((PlaytestBlockerScopes.Deck, (Guid?)human, "Human Ban", Codes.BanlistViolation, 1), (blocker.Scope, blocker.DeckId, blocker.DeckName, blocker.Code, blocker.Count));
        Assert.Equal("Human Ban includes cards banned in Commander.", blocker.Message);
        Assert.Equal(CleanSnapshot.ToString("D"), Assert.IsType<RulesText>(blocker.Details.Entries["banlist_snapshot_id"]).Value);
        var card = Assert.IsType<RulesMap>(Assert.Single(Assert.IsType<RulesList>(blocker.Details.Entries["cards"]).Items));
        Assert.Equal(SolRing.ToString("D"), Assert.IsType<RulesText>(card.Entries["oracle_card_id"]).Value);
        Assert.Equal(DeckCommanderValidationStatus.Valid, report.DeckResults[0].ValidationStatus);
    }

    [Fact]
    public async Task AWithheldLegalityIsUnavailableNotALegalityError()
    {
        await using var host = await CreateAsync(fixture);
        var owner = await host.NewUserAsync();
        var human = await host.DeckAsync(owner, "Newmoon", Bears, (Island, 98), (NewmoonHerald, 1));
        var (_, opponents) = await host.ReadyTableAsync(owner);
        await host.Decks.SetCatalogDataTimeAsync(new DateTime(2026, 11, 19, 8, 0, 0, DateTimeKind.Unspecified));
        try
        {
            var withheld = (await host.PreparedAsync(owner, human, opponents)).Report;

            Assert.DoesNotContain(DeckBlockers(withheld, human), static blocker => blocker.Code == "commander_legality_violation");

            // The card was kept and validated with its facts: a legality warning, not a missing card.
            Assert.Single(
                host.Validation.LastReport(human).Warnings,
                static issue => issue.Code == DeckCommanderValidationCodes.CommanderLegalityUnavailable &&
                    issue.OracleCardId == NewmoonHerald);
            Assert.DoesNotContain(DeckBlockers(withheld, human), static blocker => blocker.Code == DeckCommanderValidationCodes.CatalogSnapshotMissing);
        }
        finally
        {
            await host.Decks.SetCatalogDataTimeAsync(null);
        }

        // With the catalog data dated after the release, the stored not_legal blocks.
        var stored = (await host.PreparedAsync(owner, human, opponents)).Report;
        var legality = Assert.Single(DeckBlockers(stored, human), static blocker => blocker.Code == "commander_legality_violation");
        var issue = Assert.IsType<RulesMap>(Assert.Single(Assert.IsType<RulesList>(legality.Details.Entries["issues"]).Items));
        Assert.Equal(NewmoonHerald.ToString("D"), Assert.IsType<RulesText>(issue.Entries["oracle_card_id"]).Value);
        Assert.Equal("not_legal", Assert.IsType<RulesText>(issue.Entries["legality"]).Value);
    }

    [Fact]
    public async Task ConstructionErrorsBlockTheirDeck()
    {
        await using var host = await CreateAsync(fixture);
        var owner = await host.NewUserAsync();
        var invalid = await host.DeckAsync(owner, "Invalid Commander", null);
        var (_, opponents) = await host.ReadyTableAsync(owner);

        var report = (await host.PreparedAsync(owner, invalid, opponents)).Report;

        Assert.Equal(["commander_missing", "invalid_deck_size"], DeckBlockers(report, invalid).Select(static blocker => blocker.Code));
        Assert.All(DeckBlockers(report, invalid), static blocker => Assert.Equal(1, blocker.Count));
        Assert.Equal(DeckCommanderValidationStatus.Invalid, report.DeckResults[0].ValidationStatus);
        Assert.All(report.DeckResults.Skip(1), static result => Assert.True(result.Ready));
    }

    [Fact]
    public async Task UnsupportedCommandersBlockEachDeck()
    {
        await using var host = await CreateAsync(fixture);
        var owner = await host.NewUserAsync();
        Guid[] decks =
        [
            await host.DeckAsync(owner, "Krenko Human", Krenko, (Mountain, 99)),
            await host.DeckAsync(owner, "Krenko A", Krenko, (Mountain, 99)),
            await host.DeckAsync(owner, "Krenko B", Krenko, (Mountain, 99)),
            await host.DeckAsync(owner, "Krenko C", Krenko, (Mountain, 99)),
        ];

        var report = (await host.PreparedAsync(owner, decks[0], decks[1..])).Report;

        var unsupported = report.Blockers.Where(static blocker => blocker.Code == Codes.UnsupportedCardCapabilities).ToList();
        Assert.Equal(decks, unsupported.Select(static blocker => blocker.DeckId!.Value));
        Assert.All(unsupported, static blocker =>
        {
            var card = Assert.IsType<RulesMap>(Assert.Single(Assert.IsType<RulesList>(blocker.Details.Entries["cards"]).Items));
            Assert.Equal(Krenko.ToString("D"), Assert.IsType<RulesText>(card.Entries["oracle_card_id"]).Value);
        });
        Assert.True(report.Facts.UnsupportedCardCount >= 1);
    }

    /// <summary>
    /// Through the real contracts the vanilla legendary commander is granted, since the library
    /// models the legend rule, so a table of its decks is ready with no blocker.
    /// </summary>
    [Fact]
    public async Task OnTheRealContractsAVanillaLegendaryCommanderIsReady()
    {
        await using var host = await CreateAsync(fixture);
        var owner = await host.NewUserAsync();
        var (human, opponents) = await host.ReadyTableAsync(owner);

        var prepared = await host.PreparedAsync(owner, human, opponents);

        var capability = prepared.Table.Bundle.Capabilities!.CardsByOracleId[Bears.ToString("D")];
        Assert.Equal(SupportStatus.Supported, capability.SupportStatus);
        Assert.Empty(capability.UnsupportedReasons);
        Assert.Equal(["Legendary"], capability.Supertypes);
        var report = prepared.Report;
        Assert.True(report.Ready);
        Assert.Empty(report.Blockers);
        Assert.Equal(0, report.Facts.UnsupportedCardCount);
    }

    [Fact]
    public async Task ACatalogThatIsNotCommanderReadyIsATableBlocker()
    {
        await using var host = await CreateAsync(fixture);
        var owner = await host.NewUserAsync();
        var (human, opponents) = await host.ReadyTableAsync(owner);
        await fixture.SetLatestImportReadyAsync(ready: false, Cancellation);
        try
        {
            host.Decks.Clock.Advance(CatalogReadiness.CacheLifetime);

            var report = (await host.PreparedAsync(owner, human, opponents)).Report;

            var blocker = Assert.Single(report.Blockers);
            Assert.Equal((PlaytestBlockerScopes.Table, Codes.CatalogInsufficient), (blocker.Scope, blocker.Code));
            Assert.False(report.Facts.CatalogReady);
            Assert.All(host.Validation.Calls, static call => Assert.False(call.CommanderReady));
        }
        finally
        {
            await fixture.SetLatestImportReadyAsync(ready: true, Cancellation);
        }
    }

    [Fact]
    public async Task UnresolvedEntriesOfTheLatestBanlistAreATableBlocker()
    {
        await using var host = await CreateAsync(fixture);
        var owner = await host.NewUserAsync();
        var (human, opponents) = await host.ReadyTableAsync(owner);
        await fixture.ExecuteMigratorAsync(
            $$"""
            INSERT INTO public.mtg_banlist_snapshots (
                id, format, source_kind, source_uri, source_version, source_sha256, effective_date, status,
                entry_count, unresolved_entry_count, error_summary, ingested_at, inserted_at, updated_at)
            VALUES ('{{UnresolvedSnapshot}}', 'commander', 'manual', 'manual', 'readiness-unresolved', repeat('d', 64),
                    '2026-11-21', 'completed', 1, 1, NULL, '2026-11-21 10:00:00', '2026-11-21 10:00:00', '2026-11-21 10:00:00');
            INSERT INTO public.mtg_banlist_entries (
                id, banlist_snapshot_id, format, source_name, normalized_name, restriction_kind, condition_text, category,
                oracle_card_id, resolution_status, resolution_notes, inserted_at, updated_at)
            VALUES ('e2200000-0000-4000-8000-000000000001', '{{UnresolvedSnapshot}}', 'commander', 'Mystery Card',
                    'mystery card', 'banned', NULL, NULL, NULL, 'unresolved', NULL,
                    '2026-11-21 10:00:00', '2026-11-21 10:00:00');
            """,
            Cancellation);
        try
        {
            var report = (await host.PreparedAsync(owner, human, opponents)).Report;

            var blocker = Assert.Single(report.Blockers);
            Assert.Equal(
                (PlaytestBlockerScopes.Table, Codes.BanlistUnresolvedEntries, 1, "The Commander banlist has unresolved entries."),
                (blocker.Scope, blocker.Code, blocker.Count, blocker.Message));
            Assert.Equal(((Guid?)UnresolvedSnapshot, 1), (report.Facts.BanlistSnapshotId, report.Facts.BanlistUnresolvedEntryCount));
        }
        finally
        {
            await fixture.ExecuteMigratorAsync(
                $"""
                DELETE FROM public.mtg_banlist_entries WHERE banlist_snapshot_id = '{UnresolvedSnapshot}';
                DELETE FROM public.mtg_banlist_snapshots WHERE id = '{UnresolvedSnapshot}';
                """,
                Cancellation);
        }
    }

    [Fact]
    public async Task AMissingBanlistSnapshotIsATableBlocker()
    {
        await using var host = await CreateAsync(fixture);
        var owner = await host.NewUserAsync();
        var (human, opponents) = await host.ReadyTableAsync(owner);
        host.Banlists.Override = new DecksResult<DeckCommanderBanlistSnapshot?>.Available(null);

        var prepared = await host.PreparedAsync(owner, human, opponents);

        var blocker = Assert.Single(prepared.Report.Blockers);
        Assert.Equal(
            (PlaytestBlockerScopes.Table, Codes.BanlistSnapshotMissing, "No Commander banlist snapshot is available."),
            (blocker.Scope, blocker.Code, blocker.Message));
        Assert.Null(prepared.Table.Bundle.Banlist);
        Assert.Equal(((Guid?)null, (string?)null, 0), (prepared.Report.Facts.BanlistSnapshotId, prepared.Report.Facts.BanlistStatus, prepared.Report.Facts.BanlistUnresolvedEntryCount));
        Assert.All(host.Validation.Calls, static call => Assert.Null(call.Snapshot));
    }

    [Fact]
    public async Task AMissingRulesetIsATableBlockerWhileTheShapeIsPresent()
    {
        await using var host = await CreateAsync(fixture);
        var owner = await host.NewUserAsync();
        var (human, opponents) = await host.ReadyTableAsync(owner);
        host.Rulesets.Override = new PlaytestRulesetRead.Available(null);

        var prepared = await host.PreparedAsync(owner, human, opponents);

        var blocker = Assert.Single(prepared.Report.Blockers);
        Assert.Equal(Codes.RulesetMissing, blocker.Code);
        Assert.Null(prepared.Table.Bundle.Ruleset);
        Assert.Null(prepared.Report.Facts.RulesetStatus);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("v0")]
    public async Task AMissingOrMismatchedRulesShapeAnswersOnlyUnavailable(string? version)
    {
        var expected = version is null ? PlaytestingState.Absent : PlaytestingState.Incompatible;
        await using var host = await CreateAsync(fixture);
        var owner = await host.NewUserAsync();
        var (human, opponents) = await host.ReadyTableAsync(owner);
        await host.SetRulesShapeAsync(version);
        try
        {
            host.ResetCounts();

            var preparation = await host.PrepareAsync(owner, human, opponents);
            var setup = await host.Readiness.ReadSetupAsync(owner, human, Cancellation);

            Assert.Equal(expected, Assert.IsType<PlaytestPreparation.RulesUnavailable>(preparation).State);
            Assert.Equal(expected, Assert.IsType<PlaytestSetupRead.RulesUnavailable>(setup).State);
            Assert.Empty(host.Reader.Reads);
            Assert.Equal((0, 0, 0, 0), (host.Reader.Lists, host.Banlists.Reads, host.Cards.Reads, host.CatalogReadiness.Reads));

            // The rules shape answers first, before the route's deck.
            Assert.IsType<PlaytestPreparation.RulesUnavailable>(await host.PrepareAsync(owner, Guid.NewGuid(), opponents));
        }
        finally
        {
            await host.SetRulesShapeAsync(RulesShape.ManifestVersion);
        }
    }

    [Fact]
    public async Task TheSetupListsTheOwnersOtherCommanderDecks()
    {
        await using var host = await CreateAsync(fixture);
        var owner = await host.NewUserAsync();
        var other = await host.NewUserAsync();
        var zeta = await host.ReadyDeckAsync(owner, "Zeta");
        var alpha = await host.ReadyDeckAsync(owner, "alpha");
        var route = await host.ReadyDeckAsync(owner, "Beta");
        var modern = await host.Decks.CreateDeckAsync(owner, "Modern", "modern");
        await host.ReadyDeckAsync(other, "Foreign");

        var setup = Assert.IsType<PlaytestSetupRead.Available>(await host.Readiness.ReadSetupAsync(owner, route, Cancellation)).Setup;

        Assert.Equal((route, "Beta", "commander"), (setup.Deck.Id, setup.Deck.Name, setup.Deck.Format));
        Assert.True(setup.Supported);
        Assert.Equal([alpha, zeta], setup.OpponentCandidates.Select(static summary => summary.Id));

        var modernSetup = Assert.IsType<PlaytestSetupRead.Available>(await host.Readiness.ReadSetupAsync(owner, modern, Cancellation)).Setup;
        Assert.False(modernSetup.Supported);
        Assert.Equal([alpha, route, zeta], modernSetup.OpponentCandidates.Select(static summary => summary.Id));

        Assert.IsType<PlaytestSetupRead.DeckNotFound>(await host.Readiness.ReadSetupAsync(other, route, Cancellation));
        Assert.IsType<PlaytestSetupRead.DeckNotFound>(await host.Readiness.ReadSetupAsync(owner, Guid.NewGuid(), Cancellation));
    }

    [Fact]
    public async Task AnUnavailableDecksGateAnswersDecksUnavailable()
    {
        await using var host = await CreateAsync(fixture);
        var owner = await host.NewUserAsync();
        var (human, opponents) = await host.ReadyTableAsync(owner);

        host.Reader.Unavailable = DecksState.Incompatible;
        Assert.Equal(DecksState.Incompatible, Assert.IsType<PlaytestPreparation.DecksUnavailable>(await host.PrepareAsync(owner, human, opponents)).State);
        Assert.Equal(DecksState.Incompatible, Assert.IsType<PlaytestSetupRead.DecksUnavailable>(await host.Readiness.ReadSetupAsync(owner, human, Cancellation)).State);
        host.Reader.Unavailable = null;

        host.Banlists.Unavailable = DecksState.Absent;
        host.ResetCounts();
        Assert.Equal(DecksState.Absent, Assert.IsType<PlaytestPreparation.DecksUnavailable>(await host.PrepareAsync(owner, human, opponents)).State);
        Assert.Equal((0, 0), (host.CatalogReadiness.Reads, host.Cards.Reads));
    }

    [Fact]
    public async Task AnUnreadableCatalogAnswersCatalogUnavailable()
    {
        await using var host = await CreateAsync(fixture);
        var owner = await host.NewUserAsync();
        var (human, opponents) = await host.ReadyTableAsync(owner);

        host.CatalogReadiness.Override = new CatalogReadinessSnapshot(CatalogState.Absent, "catalog_absent", false, false);
        Assert.Equal(CatalogState.Absent, Assert.IsType<PlaytestPreparation.CatalogUnavailable>(await host.PrepareAsync(owner, human, opponents)).State);
        Assert.Equal(0, host.Cards.Reads);
        host.CatalogReadiness.Override = null;

        host.Cards.Unavailable = CatalogState.Incompatible;
        Assert.Equal(CatalogState.Incompatible, Assert.IsType<PlaytestPreparation.CatalogUnavailable>(await host.PrepareAsync(owner, human, opponents)).State);
        Assert.Empty(host.Validation.Calls);
    }
}
