using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Capabilities;
using Grimoire.Server.Features.Decks.Contracts;
using Grimoire.Server.Features.Decks.Internal.Validation;
using Grimoire.Server.Features.Playtesting.Internal.Adapter;
using Grimoire.Server.Features.Playtesting.Internal.Readiness;
using static Grimoire.Server.IntegrationTests.Playtesting.Readiness.ReadinessInputsFixture;
using Codes = Grimoire.Server.Features.Playtesting.Internal.Readiness.PlaytestReadinessCodes;

namespace Grimoire.Server.IntegrationTests.Playtesting.Readiness;

/// <summary>
/// Readiness on explicit inputs: each table and deck blocker of the four-seat table, the facts
/// the report records, a ban reported once, and a withheld legality that only warns.
/// </summary>
public sealed class PlaytestReadinessEvaluatorTests
{
    private static string[] CodesOf(IEnumerable<PlaytestReadinessBlocker> blockers) => [.. blockers.Select(static blocker => blocker.Code)];

    private static IEnumerable<PlaytestReadinessBlocker> TableBlockers(PlaytestReadinessReport report) =>
        report.Blockers.Where(static blocker => blocker.Scope == PlaytestBlockerScopes.Table);

    private static RulesValue Detail(PlaytestReadinessBlocker blocker, string key) => blocker.Details.Entries[key];

    private static ImmutableArray<RulesValue> Items(RulesValue value) => Assert.IsType<RulesList>(value).Items;

    private static string Text(RulesValue value) => Assert.IsType<RulesText>(value).Value;

    private static RulesMap MapOf(RulesValue value) => Assert.IsType<RulesMap>(value);

    [Fact]
    public void AReadyTableHasNoBlockerAndRecordsItsFacts()
    {
        var (evaluator, validation) = Evaluator();
        var inputs = Inputs();

        var prepared = evaluator.Evaluate(inputs);
        var report = prepared.Report;

        Assert.True(report.Ready);
        Assert.Empty(report.Blockers);
        Assert.Equal(
            [("p1", PlaytestSeatController.Human), ("p2", PlaytestSeatController.Ai), ("p3", PlaytestSeatController.Ai), ("p4", PlaytestSeatController.Ai)],
            report.DeckResults.Select(static result => (result.PlayerId, result.Controller)));
        Assert.Equal(
            [inputs.HumanDeck.Id, .. inputs.OpponentDecks.Select(static deck => deck.Id)],
            report.DeckResults.Select(static result => result.DeckId));
        Assert.All(report.DeckResults, static result =>
        {
            Assert.True(result.Ready);
            Assert.Empty(result.Blockers);
            Assert.Equal(DeckCommanderValidationStatus.Valid, result.ValidationStatus);
            Assert.Equal("commander", result.Format);
        });
        Assert.Equal(["Human", "Opponent A", "Opponent B", "Opponent C"], report.DeckResults.Select(static result => result.DeckName));

        var facts = report.Facts;
        Assert.Equal(prepared.Table.SessionFingerprint, facts.SessionFingerprint);
        Assert.Equal(prepared.Table.Bundle.Digest(), facts.SnapshotDigest);
        Assert.Equal(("completed", "explicit-rules-v1"), (facts.RulesetStatus, facts.RulesetVersion));
        Assert.Equal((SnapshotId, "completed", 0), (facts.BanlistSnapshotId!.Value, facts.BanlistStatus, facts.BanlistUnresolvedEntryCount));
        Assert.True(facts.CatalogReady);
        Assert.Equal(prepared.Table.Bundle.Capabilities!.Version, facts.CapabilityBundleVersion);
        Assert.Matches("^capabilities-[0-9a-f]{64}$", facts.CapabilityBundleVersion);
        Assert.Equal(0, facts.UnsupportedCardCount);
        Assert.Equal(Seed, prepared.Table.Seed);

        // Each deck is validated once through the explicit form, with no banlist snapshot.
        Assert.Equal(report.DeckResults.Select(static result => result.DeckId), validation.Calls.Select(static call => call.DeckId));
        Assert.All(validation.Calls, static call => Assert.Equal((null, true), (call.Snapshot, call.CommanderReady)));
    }

    [Fact]
    public void MissingTableInputsBlockInOrder()
    {
        var report = Evaluate(Inputs(withRuleset: false, withBanlist: false, catalogReady: false)).Report;

        Assert.False(report.Ready);
        Assert.Equal([Codes.RulesetMissing, Codes.BanlistSnapshotMissing, Codes.CatalogInsufficient], CodesOf(report.Blockers));
        Assert.Equal(
            [
                "No completed Magic ruleset snapshot is available.",
                "No Commander banlist snapshot is available.",
                "The local MTG catalog is not ready for Commander playtesting.",
            ],
            report.Blockers.Select(static blocker => blocker.Message));
        Assert.All(report.Blockers, static blocker =>
        {
            Assert.Equal((PlaytestBlockerScopes.Table, null, null, 1), (blocker.Scope, blocker.DeckId, blocker.DeckName, blocker.Count));
            Assert.Empty(blocker.Details.Entries);
        });
        Assert.All(report.DeckResults, static result => Assert.True(result.Ready));
        Assert.Equal((null, null, null, null, 0, false), (
            report.Facts.RulesetStatus,
            report.Facts.RulesetVersion,
            report.Facts.BanlistSnapshotId,
            report.Facts.BanlistStatus,
            report.Facts.BanlistUnresolvedEntryCount,
            report.Facts.CatalogReady));
    }

    [Fact]
    public void IncompleteInputsAndUnresolvedEntriesBlockWithTheirDetails()
    {
        var banlist = Snapshot(
            "started",
            Entry("Mystery Card", null, resolutionStatus: "unresolved"),
            Entry("Twin Card", null, resolutionStatus: "ambiguous"),
            Entry("Conspiracy cards", null, "category", "category"));

        var report = Evaluate(Inputs(ruleset: Ruleset with { Status = "failed" }, banlist: banlist, catalogReady: false)).Report;

        // Every table blocker at once, in their fixed order: ruleset, banlist, entries, catalog.
        Assert.Equal(
            [Codes.RulesetIncomplete, Codes.BanlistSnapshotIncomplete, Codes.BanlistUnresolvedEntries, Codes.CatalogInsufficient],
            CodesOf(report.Blockers));
        Assert.All(report.Blockers, static blocker => Assert.Equal((PlaytestBlockerScopes.Table, (Guid?)null), (blocker.Scope, blocker.DeckId)));
        var blockers = report.Blockers;
        Assert.Equal("The selected Magic ruleset snapshot is not completed.", blockers[0].Message);
        Assert.Equal("failed", Text(Detail(blockers[0], "status")));
        Assert.Equal("The selected Commander banlist snapshot is not completed.", blockers[1].Message);
        Assert.Equal("started", Text(Detail(blockers[1], "status")));
        Assert.Equal(("The Commander banlist has unresolved entries.", 2), (blockers[2].Message, blockers[2].Count));
        Assert.Empty(blockers[2].Details.Entries);
        Assert.Equal("The local MTG catalog is not ready for Commander playtesting.", blockers[3].Message);
        Assert.Equal(("failed", "started", 2, false), (report.Facts.RulesetStatus, report.Facts.BanlistStatus, report.Facts.BanlistUnresolvedEntryCount, report.Facts.CatalogReady));
    }

    [Fact]
    public void ConstructionErrorsGroupByCodeOnTheirDeck()
    {
        var empty = Deck("Invalid Commander", null);
        var offColor = Deck("Off Color", Bears, (Island, 97), (RedCardA, 1), (RedCardB, 1));

        var report = Evaluate(Inputs(human: empty, opponents: [offColor, ReadyDeck("Opponent B"), ReadyDeck("Opponent C")])).Report;

        Assert.Empty(TableBlockers(report));
        var invalid = report.DeckResults[0];
        Assert.Equal(DeckCommanderValidationStatus.Invalid, invalid.ValidationStatus);
        Assert.False(invalid.Ready);
        Assert.Equal(["commander_missing", "invalid_deck_size"], CodesOf(invalid.Blockers));
        Assert.All(invalid.Blockers, blocker =>
        {
            Assert.Equal((PlaytestBlockerScopes.Deck, (Guid?)empty.Id, "Invalid Commander", 1), (blocker.Scope, blocker.DeckId, blocker.DeckName, blocker.Count));
            Assert.Single(Items(Detail(blocker, "issues")));
        });
        Assert.Equal("Invalid Commander has a Commander construction issue: commander_missing.", invalid.Blockers[0].Message);
        Assert.Equal(0L, Assert.IsType<RulesInteger>(MapOf(Items(Detail(invalid.Blockers[1], "issues"))[0]).Entries["total_playable_quantity"]).Value);

        var colors = Assert.Single(report.DeckResults[1].Blockers);
        Assert.Equal(("color_identity_violation", 2), (colors.Code, colors.Count));
        Assert.Equal("Off Color has 2 Commander construction issues: color_identity_violation.", colors.Message);
        // A group keeps the validator's own issue order; the evaluator only groups by code.
        var issues = Items(Detail(colors, "issues")).Select(MapOf).ToList();
        var adapter = new PlaytestAdapter(CapabilitySupport);
        var validated = new DeckCommanderValidator(TimeProvider.System, CapabilitySupport).Validate(
            offColor, [.. AllFacts.Values.Select(adapter.MapFacts)], null, commanderReady: true);
        Assert.Equal(
            validated.Errors
                .Where(static issue => issue.Code == "color_identity_violation")
                .Select(static issue => issue.OracleCardId!.Value.ToString("D")),
            issues.Select(issue => Text(issue.Entries["oracle_card_id"])));
        Assert.Equal(
            new[] { CardId(RedCardA).ToString("D"), CardId(RedCardB).ToString("D") }.Order(StringComparer.Ordinal),
            issues.Select(issue => Text(issue.Entries["oracle_card_id"])).Order(StringComparer.Ordinal));
        Assert.All(issues, issue =>
        {
            Assert.Equal(["R"], Items(issue.Entries["colors"]).Select(Text));
            Assert.False(issue.Entries.ContainsKey("code"));
            Assert.False(issue.Entries.ContainsKey("message"));
        });
    }

    /// <summary>
    /// On the real support contract a vanilla legendary commander is granted, since the library
    /// models the legend rule, so a table of its decks is ready.
    /// </summary>
    [Fact]
    public void OnTheRealSupportAVanillaLegendaryCommanderIsReady()
    {
        var (evaluator, _) = Evaluator(CapabilitySupport);

        var prepared = evaluator.Evaluate(Inputs());

        var capability = prepared.Table.Bundle.Capabilities!.CardsByOracleId[Bears.OracleCardId];
        Assert.Equal(SupportStatus.Supported, capability.SupportStatus);
        Assert.Empty(capability.UnsupportedReasons);
        Assert.Equal(["Legendary"], capability.Supertypes);
        Assert.True(prepared.Report.Ready);
        Assert.All(prepared.Report.DeckResults, static result => Assert.Empty(result.Blockers));
        Assert.Equal(0, prepared.Report.Facts.UnsupportedCardCount);
    }

    [Fact]
    public void UnsupportedCardsGroupBySelectedDeck()
    {
        ImmutableArray<DeckConstruction> decks =
        [
            Deck("Unsupported Human", Unsupported, (Island, 99)),
            Deck("Unsupported A", Unsupported, (Island, 99)),
            Deck("Unsupported B", Unsupported, (Island, 99)),
            Deck("Unsupported C", Unsupported, (Island, 99)),
        ];

        var report = Evaluate(Inputs(human: decks[0], opponents: decks[1..])).Report;

        var unsupported = report.Blockers.Where(static blocker => blocker.Code == Codes.UnsupportedCardCapabilities).ToList();
        Assert.Equal(4, unsupported.Count);
        Assert.Equal(decks.Select(static deck => (Guid?)deck.Id), unsupported.Select(static blocker => blocker.DeckId));
        Assert.All(unsupported, static blocker =>
        {
            Assert.Equal((PlaytestBlockerScopes.Deck, 1), (blocker.Scope, blocker.Count));
            Assert.Equal($"{blocker.DeckName} includes cards that are not supported by the playtester capability bundle.", blocker.Message);
            var card = MapOf(Assert.Single(Items(Detail(blocker, "cards"))));
            Assert.Equal("Unsupported Commander", Text(card.Entries["name"]));
            Assert.Equal(CardId(Unsupported).ToString("D"), Text(card.Entries["oracle_card_id"]));
            Assert.Equal([CapabilityUnsupportedReasons.CapabilityNotCovered], Items(card.Entries["reasons"]).Select(Text));
        });
        Assert.Equal(1, report.Facts.UnsupportedCardCount);
    }

    [Fact]
    public void ABanIsReportedOnceFromTheLoadedEntries()
    {
        var banlist = Snapshot(
            "completed",
            Entry("Sol Ring", SolRing),
            Entry("Island", Island, restrictionKind: "restricted"),
            Entry("Mystery Card", null, resolutionStatus: "unresolved"));
        var human = Deck("Human Ban", Bears, (Island, 97), (SolRing, 2));
        ImmutableArray<DeckConstruction> opponents =
        [
            Deck("Ban A", Bears, (Island, 98), (SolRing, 1)),
            Deck("Ban B", Bears, (Island, 98), (SolRing, 1)),
            Deck("Ban C", Bears, (Island, 98), (SolRing, 1)),
        ];

        var report = Evaluate(Inputs(human: human, opponents: opponents, banlist: banlist)).Report;

        Assert.Equal([Codes.BanlistUnresolvedEntries], CodesOf(TableBlockers(report)));
        var bans = report.Blockers.Where(static blocker => blocker.Code == Codes.BanlistViolation).ToList();
        Assert.Equal(4, bans.Count);
        Assert.Equal([human.Id, .. opponents.Select(static deck => deck.Id)], bans.Select(static blocker => blocker.DeckId!.Value));
        Assert.All(bans, static blocker =>
        {
            Assert.Equal(1, blocker.Count);
            Assert.Equal($"{blocker.DeckName} includes cards banned in Commander.", blocker.Message);
            Assert.Equal(SnapshotId.ToString("D"), Text(Detail(blocker, "banlist_snapshot_id")));
            var card = MapOf(Assert.Single(Items(Detail(blocker, "cards"))));
            Assert.Equal(("Sol Ring", CardId(SolRing).ToString("D")), (Text(card.Entries["name"]), Text(card.Entries["oracle_card_id"])));
        });

        // The opponents' validation saw no snapshot, so no second ban appears there.
        Assert.All(report.DeckResults.Skip(1), static result =>
        {
            Assert.Equal(DeckCommanderValidationStatus.Valid, result.ValidationStatus);
            Assert.Equal([Codes.BanlistViolation], CodesOf(result.Blockers));
        });

        // Two copies are one banned card; the extra copy is a construction issue of its own.
        Assert.Equal(["singleton_violation", Codes.BanlistViolation], CodesOf(report.DeckResults[0].Blockers));
    }

    [Fact]
    public void AWithheldLegalityWarnsAndAStoredOneBlocks()
    {
        var human = Deck("Legality", Bears, (Island, 97), (Withheld, 1), (NotLegal, 1));

        var (evaluator, validation) = Evaluator();
        var report = evaluator.Evaluate(Inputs(human: human)).Report;

        // The withheld card reached the validator with its facts and only warns.
        var warning = Assert.Single(
            validation.LastReport(human.Id).Warnings,
            static issue => issue.Code == DeckCommanderValidationCodes.CommanderLegalityUnavailable);
        Assert.Equal(CardId(Withheld), warning.OracleCardId);
        Assert.DoesNotContain(DeckCommanderValidationCodes.CatalogSnapshotMissing, CodesOf(report.Blockers));

        var blocker = Assert.Single(report.DeckResults[0].Blockers);
        Assert.Equal(("commander_legality_violation", 1), (blocker.Code, blocker.Count));
        var issue = MapOf(Assert.Single(Items(Detail(blocker, "issues"))));
        Assert.Equal(CardId(NotLegal).ToString("D"), Text(issue.Entries["oracle_card_id"]));
        Assert.Equal("not_legal", Text(issue.Entries["legality"]));
    }

    [Fact]
    public void ACardWithoutCatalogFactsBlocksItsDeck()
    {
        var facts = AllFacts.Where(static pair => pair.Key != CardId(SolRing)).ToDictionary();
        var human = Deck("Missing Facts", Bears, (Island, 98), (SolRing, 1));

        var report = Evaluate(Inputs(human: human, facts: facts)).Report;

        Assert.Contains("catalog_snapshot_missing", CodesOf(report.DeckResults[0].Blockers));
        Assert.All(report.DeckResults.Skip(1), static result => Assert.True(result.Ready));
    }

    [Fact]
    public void TheInputsRecordPrintsNoSeedOrDeck()
    {
        var text = Inputs().ToString();

        Assert.DoesNotContain(Seed, text, StringComparison.Ordinal);
        Assert.DoesNotContain("Human", text, StringComparison.Ordinal);
        Assert.Contains("CatalogReady = true", text, StringComparison.Ordinal);
    }
}
