using System.Collections.Immutable;
using System.Text.Json;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Snapshots;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Playtesting.Internal.Adapter;
using Grimoire.Server.Features.Playtesting.Internal.Coverage;
using Grimoire.Server.Features.Playtesting.Internal.Readiness;
using Grimoire.Server.IntegrationTests.Catalog.Support;
using static Grimoire.Server.IntegrationTests.Playtesting.Readiness.ReadinessInputsFixture;

namespace Grimoire.Server.IntegrationTests.Playtesting.Coverage;

/// <summary>
/// The coverage reports on explicit inputs: the selected-table report built from a readiness
/// evaluation, the catalog report built a batch at a time, the derived seed, and the output's
/// two forms.
/// </summary>
public sealed class PlaytestCoverageReportsTests
{
    private static readonly DeckCatalogCardFacts Political = Facts(
        PlaytestCoverageTestHost.PoliticalName,
        "Legendary Creature — Human Advisor",
        "{2}{U}",
        ["U"],
        PlaytestCoverageTestHost.PoliticalText,
        power: "2",
        toughness: "3");

    private static readonly IReadOnlyDictionary<Guid, DeckCatalogCardFacts> FactsWithPolitical =
        new Dictionary<Guid, DeckCatalogCardFacts>(AllFacts) { [CardId(Political)] = Political };

    private static PlaytestTableCoverage PoliticalTable(out PlaytestPreparation.Prepared prepared)
    {
        prepared = Evaluate(Inputs(
            human: Deck("Political Human", Political, (Island, 99)),
            opponents: ImmutableArray.Create(
                Deck("Political A", Political, (Island, 99)),
                Deck("Political B", Political, (Island, 99)),
                Deck("Political C", Political, (Island, 99))),
            facts: FactsWithPolitical));
        return PlaytestCoverageReports.ForTable(prepared);
    }

    /// <summary>The old "coverage report groups unsupported cards by mechanic requirements" test.</summary>
    [Fact]
    public void TheTableReportGroupsEachSeatsUnsupportedCardsByRequirement()
    {
        var coverage = PoliticalTable(out var prepared);

        Assert.False(coverage.Readiness.Ready);
        Assert.Equal(4, coverage.UnsupportedCardCount);
        Assert.Equal((0, 4), (coverage.TableBlockerCount, coverage.DeckBlockerCount));
        Assert.Equal(["p1", "p2", "p3", "p4"], coverage.Decks.Select(static deck => deck.Readiness.PlayerId));

        var human = coverage.Decks[0];
        var card = Assert.Single(human.UnsupportedCards);
        Assert.Equal(PlaytestCoverageTestHost.PoliticalName, card.Name);
        Assert.Equal(Political.OracleCardId, card.OracleCardId);
        Assert.Equal(SupportStatus.Unsupported, card.SupportStatus);
        Assert.Equal(["Creature"], card.CardTypes);
        Assert.Equal(["capability_not_assessed"], card.Reasons);
        var codes = card.Requirements.Select(static requirement => requirement.Code).ToList();
        Assert.All(PlaytestCoverageTestHost.PoliticalCodes, code => Assert.Contains(code, codes));

        // Grouping, ordering, and counts are the rules library's over the seat's cards.
        var expected = CoverageGrouping.Group(human.UnsupportedCards);
        Assert.Equal(expected.Select(static group => (group.Code, group.Category, group.Confidence, group.Count)),
            human.RequirementGroups.Select(static group => (group.Code, group.Category, group.Confidence, group.Count)));
        var staticGroup = Assert.Single(human.RequirementGroups, static group => group.Code == "static_modifier");
        Assert.Equal(1, staticGroup.Count);
        Assert.Equal([KeyValuePair.Create("Creature", 1L)], staticGroup.CardTypeCounts);
        Assert.Equal([KeyValuePair.Create("unsupported", 1L)], staticGroup.SupportStatusCounts);
        Assert.Equal(PlaytestCoverageTestHost.PoliticalName, Assert.Single(staticGroup.Cards).Name);

        Assert.Equal(human.RequirementGroups.Length, coverage.RequirementGroupCount);
        Assert.Same(prepared.Table, coverage.Table);
    }

    [Fact]
    public void TheTableJsonCarriesTheReadinessFactsFingerprintsAndVersionsButNoSeed()
    {
        var coverage = PoliticalTable(out var prepared);
        var table = prepared.Table;

        using var json = JsonDocument.Parse(PlaytestCoverageOutput.Json(coverage));
        var root = json.RootElement;

        Assert.Equal(PlaytestCoverageOutput.TableReportType, root.GetProperty("report_type").GetString());
        Assert.Equal("blocked", root.GetProperty("status").GetString());
        Assert.False(root.GetProperty("ready").GetBoolean());

        var request = root.GetProperty("request");
        Assert.Equal(table.Assignments[0].DeckId.ToString("D"), request.GetProperty("human_deck_id").GetString());
        Assert.Equal(
            table.Assignments.Skip(1).Select(static assignment => assignment.DeckId.ToString("D")),
            request.GetProperty("opponent_deck_ids").EnumerateArray().Select(static id => id.GetString()));
        Assert.False(request.TryGetProperty("seed", out _));
        Assert.DoesNotContain(Seed, json.RootElement.GetRawText(), StringComparison.Ordinal);

        var summary = root.GetProperty("summary");
        Assert.Equal(4, summary.GetProperty("unsupported_card_count").GetInt32());
        Assert.Equal(coverage.RequirementGroupCount, summary.GetProperty("requirement_group_count").GetInt32());

        var facts = prepared.Report.Facts;
        var readiness = root.GetProperty("readiness");
        Assert.Equal(facts.RulesetVersion, readiness.GetProperty("ruleset_version").GetString());
        Assert.Equal(facts.BanlistSnapshotId?.ToString("D"), readiness.GetProperty("banlist_snapshot_id").GetString());
        Assert.Equal(facts.CatalogReady, readiness.GetProperty("catalog_ready").GetBoolean());
        Assert.Equal(facts.UnsupportedCardCount, readiness.GetProperty("unsupported_card_count").GetInt32());
        Assert.Equal(
            prepared.Report.Blockers.Select(static blocker => (blocker.Code, blocker.Count)),
            readiness.GetProperty("blockers").EnumerateArray().Select(static blocker => (blocker.GetProperty("code").GetString()!, blocker.GetProperty("count").GetInt32())));

        var fingerprints = root.GetProperty("fingerprints");
        Assert.Equal(table.SessionFingerprint, fingerprints.GetProperty("session").GetString());
        Assert.Equal(table.Bundle.Digest(), fingerprints.GetProperty("snapshot").GetString());
        Assert.Equal(
            table.DeckFingerprints.Select(static pair => (pair.Key.ToString("D"), pair.Value)),
            fingerprints.GetProperty("decks").EnumerateObject().Select(static pair => (pair.Name, pair.Value.GetString()!)));

        var versions = root.GetProperty("versions");
        Assert.Equal(
            (Ruleset.RulesVersion, table.Bundle.Banlist!.Version, PlaytestTableVersions.Catalog, table.Bundle.Capabilities!.Version, PlaytestTableVersions.AiPolicy),
            (versions.GetProperty("ruleset").GetString(), versions.GetProperty("banlist").GetString(), versions.GetProperty("catalog").GetString(),
                versions.GetProperty("capabilities").GetString(), versions.GetProperty("ai_policy").GetString()));

        var human = root.GetProperty("deck_reports")[0];
        Assert.Equal(("p1", "human", "blocked", "valid", 1), (
            human.GetProperty("player_id").GetString(),
            human.GetProperty("controller").GetString(),
            human.GetProperty("status").GetString(),
            human.GetProperty("validation_status").GetString(),
            human.GetProperty("unsupported_count").GetInt32()));
        var card = human.GetProperty("unsupported_cards")[0];
        Assert.Equal("unsupported", card.GetProperty("support_status").GetString());
        var activated = card.GetProperty("requirements").EnumerateArray().Single(static requirement => requirement.GetProperty("code").GetString() == "activated_ability");
        Assert.Equal(JsonValueKind.Object, activated.GetProperty("details").ValueKind);
    }

    [Fact]
    public void TheSummaryNamesSeatsAndCodesButNoDeckOrCard()
    {
        var coverage = PoliticalTable(out var prepared);

        var summary = PlaytestCoverageOutput.Summary(coverage);

        Assert.Equal("Playtest coverage: blocked · unsupported cards: 4 · requirement groups: " + coverage.RequirementGroupCount, summary[0]);
        Assert.Contains("p1 (human): 1 unsupported cards", summary);
        Assert.Contains("p4 (ai): 1 unsupported cards", summary);
        Assert.Contains(summary, static line => line.StartsWith("  static_modifier · ", StringComparison.Ordinal) &&
            line.EndsWith("· 1 cards · types: Creature=1 · status: unsupported=1", StringComparison.Ordinal));
        var text = string.Join("\n", summary);
        Assert.DoesNotContain("Political", text, StringComparison.Ordinal);
        Assert.All(prepared.Table.Assignments, assignment => Assert.DoesNotContain(assignment.DeckId.ToString("D"), text, StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(Political.OracleCardId, text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void TheSeedIsTheCoverageTagOverTheDeckIdentifiersInRequestOrder()
    {
        var human = IdOf("seed-human");
        ImmutableArray<Guid> opponents = [IdOf("seed-a"), IdOf("seed-b"), IdOf("seed-c")];

        var seed = PlaytestCoverageCommand.SeedFor(human, [.. opponents.Select(static id => id.ToString("D"))]);

        Assert.Equal(
            CanonicalHash.Compute(
                "playtest-coverage-seed",
                human.ToString("D"),
                opponents[0].ToString("D"),
                opponents[1].ToString("D"),
                opponents[2].ToString("D")),
            seed);
        Assert.Equal(seed, PlaytestCoverageCommand.SeedFor(human, [.. opponents.Select(static id => id.ToString("D").ToUpperInvariant())]));
        Assert.NotEqual(seed, PlaytestCoverageCommand.SeedFor(human, [.. opponents.Reverse().Select(static id => id.ToString("D"))]));
        Assert.NotEqual(seed, PlaytestCoverageCommand.SeedFor(opponents[0], [human.ToString("D"), opponents[1].ToString("D"), opponents[2].ToString("D")]));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(500)]
    public void TheCatalogReportEqualsTheLibraryGroupingWhateverTheBatchSize(int batchSize)
    {
        // An in-memory manifest with a row for every card but the political commander, which is
        // therefore not assessed.
        var adapter = new PlaytestAdapter(CapabilitySupport);
        var facts = FactsWithPolitical.Values
            .Select(adapter.MapFacts)
            .OrderBy(static card => card.Name.ToLowerInvariant(), StringComparer.Ordinal)
            .ThenBy(static card => card.OracleCardId, StringComparer.Ordinal)
            .ToList();
        var manifest = TestSupportManifests.Covering(facts.Where(static card => card.Name != PlaytestCoverageTestHost.PoliticalName));
        var builder = new PlaytestCatalogCoverageBuilder(TestSupportManifests.Support(manifest), batchSize);
        facts.ForEach(builder.Add);

        var coverage = builder.Build();

        // The expectation: one bundle over every card, then the library's grouping of the unsupported ones.
        var bundle = CapabilityBundle.Compile(facts, manifest.Manifest, DateTimeOffset.UnixEpoch);
        var unsupported = facts
            .Where(card => bundle.CardsByOracleId[card.OracleCardId].SupportStatus != SupportStatus.Supported)
            .Select(card => PlaytestCoverageReports.CatalogCard(CardSnapshotNormalizer.Normalize(card), bundle.CardsByOracleId[card.OracleCardId]))
            .ToImmutableArray();
        var groups = CoverageGrouping.Group(unsupported);

        Assert.Equal(facts.Count, coverage.CardCount);
        Assert.Equal(facts.Count - unsupported.Length, coverage.SupportedCardCount);
        Assert.Equal(unsupported.Select(static card => card.OracleCardId), coverage.UnsupportedCards.Select(static card => card.OracleCardId));
        Assert.Equal(GroupShape(groups), GroupShape(coverage.RequirementGroups));
        Assert.Equal(
            facts.GroupBy(card => PlaytestCoverageReports.StatusToken(bundle.CardsByOracleId[card.OracleCardId].SupportStatus))
                .OrderBy(static group => group.Key, StringComparer.Ordinal)
                .Select(static group => KeyValuePair.Create(group.Key, (long)group.Count())),
            coverage.SupportStatusCounts);
        Assert.False(coverage.Complete);
        Assert.Contains(coverage.RequirementGroups, static group => group.Code == "political_choice" &&
            group.Cards.Single().Name == PlaytestCoverageTestHost.PoliticalName);
        var political = Assert.Single(coverage.UnsupportedCards, static card => card.Name == PlaytestCoverageTestHost.PoliticalName);
        Assert.Equal([CapabilityUnsupportedReasons.CapabilityNotAssessed], political.Reasons);

        // One version over every card, as the bundle over the same cards carries.
        Assert.Matches("^capabilities-[0-9a-f]{64}$", coverage.CapabilityVersion);
        Assert.Equal(bundle.Version, coverage.CapabilityVersion);
    }

    [Fact]
    public void AnEmptyCatalogIsCompleteAndItsJsonSaysSo()
    {
        var coverage = new PlaytestCatalogCoverageBuilder(CapabilitySupport).Build();

        Assert.True(coverage.Complete);
        using var json = JsonDocument.Parse(PlaytestCoverageOutput.Json(coverage));
        Assert.Equal(PlaytestCoverageOutput.CatalogReportType, json.RootElement.GetProperty("report_type").GetString());
        Assert.Equal("complete", json.RootElement.GetProperty("status").GetString());
        Assert.Equal(0, json.RootElement.GetProperty("summary").GetProperty("commander_legal_card_count").GetInt32());
        Assert.Equal(
            ["Commander catalog coverage: complete · cards: 0 · supported: 0 · unsupported: 0 · requirement groups: 0"],
            PlaytestCoverageOutput.Summary(coverage));
    }

    [Fact]
    public void TheReportRecordsPrintNoDeckOrCard()
    {
        var coverage = PoliticalTable(out _);

        var printed = coverage + " " + coverage.Decks[0];

        Assert.DoesNotContain("Political", printed, StringComparison.Ordinal);
        Assert.DoesNotContain(Political.OracleCardId, printed, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Seed, printed, StringComparison.Ordinal);
    }

    private static IEnumerable<string> GroupShape(ImmutableArray<CoverageGroup> groups) =>
        groups.Select(static group =>
            $"{group.Code}|{group.Category}|{group.Confidence}|{group.Count}|" +
            string.Join(",", group.CardTypeCounts.Select(static pair => $"{pair.Key}={pair.Value}")) + "|" +
            string.Join(",", group.SupportStatusCounts.Select(static pair => $"{pair.Key}={pair.Value}")) + "|" +
            string.Join(",", group.Cards.Select(static card => card.OracleCardId)));
}
