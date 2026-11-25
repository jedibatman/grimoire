using System.Globalization;
using System.Text.Json;
using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Snapshots;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Decks.Contracts;
using Grimoire.Server.Features.Playtesting.Internal.Adapter;
using Grimoire.Server.Features.Playtesting.Internal.Coverage;
using Grimoire.Server.Features.Playtesting.Internal.Persistence;
using Grimoire.Server.Features.Playtesting.Internal.Readiness;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using static Grimoire.Server.IntegrationTests.Playtesting.Coverage.PlaytestCoverageTestHost;
using static Grimoire.Server.IntegrationTests.Playtesting.Readiness.PlaytestReadinessTestHost;

namespace Grimoire.Server.IntegrationTests.Playtesting.Coverage;

/// <summary>
/// The <c>playtest-coverage</c> mode delegate on a prepared database, resolved from the
/// production registrations of <see cref="Infrastructure.Persistence.RuntimeMode.PlaytestCoverage"/>:
/// both modes, standard output purity with <c>--json</c>, the refusal and unavailable exits,
/// an unchanged database after every run, and the values no event or summary carries.
/// </summary>
[Collection(PlaytestCoveragePostgreSqlTestGroup.Name)]
public sealed class PlaytestCoverageModePostgreSqlTests(PostgreSqlFixture fixture)
{
    private const int ReadinessEvaluatedEvent = 2150;
    private const int RequestRejectedEvent = 2151;
    private const int DependencyUnavailableEvent = 2152;
    private const int CompletedEvent = 2190;
    private const int RefusedEvent = 2191;

    /// <summary>
    /// Selected-table mode: the report is the readiness assembly of a start for the same table and
    /// seed, two runs print the same bytes, <c>--json</c> leaves standard output to one JSON
    /// document with the summary on standard error, the summary alone goes to standard output
    /// without it, and the database is unchanged.
    /// </summary>
    [Fact]
    public async Task ASelectedTableReportsAStartsReadinessStablyAndChangesNothing()
    {
        await using var host = await PlaytestCoverageTestHost.CreateAsync(fixture);
        var (owner, email) = await host.NewUserAsync();
        var (human, opponents) = await host.PoliticalTableAsync(owner, "Coverage Sentinel");
        var before = await host.StateAsync();

        var first = await host.RunAsync(TableArguments(email, human, opponents, json: true));
        var second = await host.RunAsync(TableArguments(email, human, opponents, json: true));
        var plain = await host.RunAsync(TableArguments(email, human, opponents));

        await host.AssertUnchangedAsync(before);
        Assert.Equal((0, 0, 0), (first.ExitCode, second.ExitCode, plain.ExitCode));
        Assert.Equal(first.Output, second.Output);
        Assert.Equal(first.ErrorOutput, second.ErrorOutput);

        // The readiness a start would build for the same table and the derived seed.
        var seed = PlaytestCoverageCommand.SeedFor(human, [.. opponents.Select(static id => id.ToString("D"))]);
        var expected = Assert.IsType<PlaytestPreparation.Prepared>(
            await host.Readiness.Readiness.PrepareAsync(owner, Request(human, opponents), seed, Cancellation));
        var facts = expected.Report.Facts;
        var table = expected.Table;

        using var report = first.Report();
        var root = report.RootElement;
        Assert.Equal(PlaytestCoverageOutput.TableReportType, root.GetProperty("report_type").GetString());
        Assert.Equal("blocked", root.GetProperty("status").GetString());
        Assert.Equal(4, root.GetProperty("summary").GetProperty("unsupported_card_count").GetInt32());
        Assert.Equal(human.ToString("D"), root.GetProperty("request").GetProperty("human_deck_id").GetString());
        Assert.Equal(
            opponents.Select(static id => id.ToString("D")),
            root.GetProperty("request").GetProperty("opponent_deck_ids").EnumerateArray().Select(static id => id.GetString()));

        var fingerprints = root.GetProperty("fingerprints");
        Assert.Equal(table.SessionFingerprint, fingerprints.GetProperty("session").GetString());
        Assert.Equal(facts.SnapshotDigest, fingerprints.GetProperty("snapshot").GetString());
        Assert.Equal(
            table.DeckFingerprints.Select(static pair => (pair.Key.ToString("D"), pair.Value)),
            fingerprints.GetProperty("decks").EnumerateObject().Select(static pair => (pair.Name, pair.Value.GetString()!)));

        var readiness = root.GetProperty("readiness");
        Assert.Equal(
            (facts.RulesetStatus, facts.RulesetVersion, facts.BanlistSnapshotId?.ToString("D"), facts.BanlistStatus,
                facts.BanlistUnresolvedEntryCount, facts.CatalogReady, facts.CapabilityBundleVersion, facts.UnsupportedCardCount),
            (readiness.GetProperty("ruleset_status").GetString(), readiness.GetProperty("ruleset_version").GetString(),
                readiness.GetProperty("banlist_snapshot_id").GetString(), readiness.GetProperty("banlist_status").GetString(),
                readiness.GetProperty("banlist_unresolved_entry_count").GetInt32(), readiness.GetProperty("catalog_ready").GetBoolean(),
                readiness.GetProperty("capability_bundle_version").GetString(), readiness.GetProperty("unsupported_card_count").GetInt32()));
        Assert.Equal(
            expected.Report.Blockers.Select(static blocker => (blocker.Scope, blocker.DeckId?.ToString("D"), blocker.Code, blocker.Count)),
            readiness.GetProperty("blockers").EnumerateArray().Select(static blocker => (
                blocker.GetProperty("scope").GetString()!,
                blocker.GetProperty("deck_id").GetString(),
                blocker.GetProperty("code").GetString()!,
                blocker.GetProperty("count").GetInt32())));
        Assert.Equal((RulesVersion, CleanSnapshot.ToString("D")), (facts.RulesetVersion, facts.BanlistSnapshotId?.ToString("D")));

        var versions = root.GetProperty("versions");
        Assert.Equal(
            (RulesVersion, table.Bundle.Banlist!.Version, PlaytestTableVersions.Catalog, PlaytestTableVersions.Capabilities, PlaytestTableVersions.AiPolicy),
            (versions.GetProperty("ruleset").GetString(), versions.GetProperty("banlist").GetString(), versions.GetProperty("catalog").GetString(),
                versions.GetProperty("capabilities").GetString(), versions.GetProperty("ai_policy").GetString()));

        var humanReport = root.GetProperty("deck_reports")[0];
        Assert.Equal((human.ToString("D"), "Coverage Sentinel Human", 1), (
            humanReport.GetProperty("deck_id").GetString(),
            humanReport.GetProperty("deck_name").GetString(),
            humanReport.GetProperty("unsupported_count").GetInt32()));
        var card = Assert.Single(humanReport.GetProperty("unsupported_cards").EnumerateArray());
        Assert.Equal((Political.ToString("D"), PoliticalName), (card.GetProperty("oracle_card_id").GetString(), card.GetProperty("name").GetString()));
        var codes = card.GetProperty("requirements").EnumerateArray().Select(static requirement => requirement.GetProperty("code").GetString()).ToList();
        Assert.All(PoliticalCodes, code => Assert.Contains(code, codes));

        // With --json the summary is on standard error; without it, it is the whole of standard output.
        Assert.StartsWith("Playtest coverage: blocked · unsupported cards: 4 · requirement groups: ", first.ErrorOutput, StringComparison.Ordinal);
        Assert.Equal(first.ErrorOutput, plain.Output);
        Assert.Empty(plain.ErrorOutput);
        Assert.DoesNotContain("{", plain.Output, StringComparison.Ordinal);

        // Events: the readiness outcome on the coverage route, then the completed coverage.
        Assert.Equal(
            "playtest_coverage|blocked|0|4",
            Props(first.Event(ReadinessEvaluatedEvent), "route", "outcome", "tableBlockerCount", "deckBlockerCount"));
        Assert.Equal(
            $"playtest_coverage|completed|table|{table.Bundle.Catalog!.CardsByOracleId.Count}|4|{root.GetProperty("summary").GetProperty("requirement_group_count").GetInt32()}",
            Props(first.Event(CompletedEvent), "route", "outcome", "mode", "cardCount", "unsupportedCount", "groupCount"));
        Assert.Empty(first.Events(RefusedEvent));

        // Never logged, and never in the summary: the user, the decks, the cards, the seed, the fingerprints.
        string[] secret =
        [
            email, human.ToString("D"), .. opponents.Select(static id => id.ToString("D")), "Coverage Sentinel",
            Political.ToString("D"), PoliticalName, seed, table.SessionFingerprint, facts.SnapshotDigest,
            .. table.DeckFingerprints.Values,
        ];
        AssertNothingCarries([first, second, plain], secret, includeOutput: false);
        Assert.All(new[] { first.Output, plain.Output }, output =>
        {
            Assert.DoesNotContain(email, output, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(seed, output, StringComparison.Ordinal);
        });
    }

    public static TheoryData<string> Refusals() => ["unknown_user", "foreign_deck", "missing_deck", "duplicate_opponent", "malformed_opponent", "non_commander_opponent"];

    /// <summary>
    /// Each refused table request exits <c>2</c> with only a fixed sentence on standard error,
    /// logs its readiness refusal (when readiness ran) and the coverage refusal, and changes
    /// nothing.
    /// </summary>
    [Theory]
    [MemberData(nameof(Refusals))]
    public async Task ARefusedTableRequestExitsTwoAndChangesNothing(string refusal)
    {
        await using var host = await PlaytestCoverageTestHost.CreateAsync(fixture);
        var (owner, email) = await host.NewUserAsync();
        var (stranger, _) = await host.NewUserAsync();
        var (human, opponents) = await host.PoliticalTableAsync(owner, "Refusal Sentinel");
        var foreign = await host.PoliticalDeckAsync(stranger, "Refusal Sentinel Foreign");
        var nonCommander = await host.Readiness.Decks.CreateDeckAsync(owner, "Refusal Sentinel Modern", "modern");
        var opponentTexts = opponents.Select(static id => id.ToString("D")).ToArray();
        (string[] Arguments, string Reason, string? ReadinessReason, string Message) expectation = refusal switch
        {
            "unknown_user" => (TableArguments("nobody-sentinel@example.test", human, opponents), "invalid_input", null, "no user has that email."),
            "foreign_deck" => (TableArguments(email, foreign, opponents), "deck_not_found", "deck_not_found", "the human deck was not found for that user."),
            "missing_deck" => (TableArguments(email, Guid.NewGuid(), opponents), "deck_not_found", "deck_not_found", "the human deck was not found for that user."),
            "duplicate_opponent" => (TableArguments(email, human, new[] { opponents[0], opponents[0], opponents[1] }), "opponents_invalid", "duplicate_opponent", "Choose three different opponent decks."),
            "malformed_opponent" => (TableArguments(email, human, new[] { "not-a-deck-sentinel", opponentTexts[1], opponentTexts[2] }), "opponents_invalid", "malformed_opponent", "One selected deck is no longer available."),
            "non_commander_opponent" => (TableArguments(email, human, new[] { opponents[0], opponents[1], nonCommander }), "opponents_invalid", "opponent_not_commander", "Every selected deck must use the Commander format."),
            _ => throw new ArgumentOutOfRangeException(nameof(refusal), refusal, null),
        };
        var (arguments, reason, readinessReason, message) = expectation;
        var before = await host.StateAsync();

        var run = await host.RunAsync(arguments);

        await host.AssertUnchangedAsync(before);
        Assert.Equal(PlaytestCoverageExitCodes.Refused, run.ExitCode);
        Assert.Empty(run.Output);
        Assert.Equal("playtest-coverage: " + message + Environment.NewLine, run.ErrorOutput);
        Assert.Equal($"playtest_coverage|refused|table|{reason}", Props(run.Event(RefusedEvent), "route", "outcome", "mode", "reason"));
        if (readinessReason is null)
        {
            Assert.Empty(run.Events(RequestRejectedEvent));
        }
        else
        {
            Assert.Equal($"playtest_coverage|{readinessReason}", Props(run.Event(RequestRejectedEvent), "route", "reason"));
        }

        Assert.Empty(run.Events(ReadinessEvaluatedEvent));
        Assert.Empty(run.Events(CompletedEvent));
        AssertNothingCarries(
            [run],
            [email, "nobody-sentinel", "not-a-deck-sentinel", "Refusal Sentinel", human.ToString("D"), foreign.ToString("D"), .. opponentTexts],
            includeOutput: true);
    }

    /// <summary>
    /// An absent rules shape makes the selected table unavailable: exit <c>3</c>, the coverage
    /// refusal <c>unavailable</c>, no readiness event of its own, and nothing changed.
    /// </summary>
    [Fact]
    public async Task AnAbsentRulesShapeExitsThreeAndChangesNothing()
    {
        await using var host = await PlaytestCoverageTestHost.CreateAsync(fixture);
        var (owner, email) = await host.NewUserAsync();
        var (human, opponents) = await host.PoliticalTableAsync(owner, "Unavailable Sentinel");
        await host.Readiness.SetRulesShapeAsync(null);
        try
        {
            var before = await host.StateAsync();

            var run = await host.RunAsync(TableArguments(email, human, opponents, json: true));

            await host.AssertUnchangedAsync(before);
            Assert.Equal(PlaytestCoverageExitCodes.Unavailable, run.ExitCode);
            Assert.Empty(run.Output);
            Assert.StartsWith("playtest-coverage: ", run.ErrorOutput, StringComparison.Ordinal);
            Assert.Equal("table|unavailable", Props(run.Event(RefusedEvent), "mode", "reason"));
            Assert.Empty(run.Events(ReadinessEvaluatedEvent));
            Assert.Empty(run.Events(DependencyUnavailableEvent));
            Assert.Empty(run.Events(CompletedEvent));
        }
        finally
        {
            await host.Readiness.SetRulesShapeAsync(RulesShape.ManifestVersion);
        }
    }

    /// <summary>
    /// The Accounts directory answers whatever the confirmation state, so an unconfirmed owner's
    /// table is reported like any other.
    /// </summary>
    [Fact]
    public async Task AnUnconfirmedUsersTableIsReported()
    {
        await using var host = await PlaytestCoverageTestHost.CreateAsync(fixture);
        var (owner, email) = await host.NewUserAsync(confirmed: false);
        var (human, opponents) = await host.PoliticalTableAsync(owner, "Unconfirmed Sentinel");
        var before = await host.StateAsync();

        var run = await host.RunAsync(TableArguments(email, human, opponents, json: true));

        await host.AssertUnchangedAsync(before);
        Assert.Equal(PlaytestCoverageExitCodes.Completed, run.ExitCode);
        using var report = run.Report();
        Assert.Equal(human.ToString("D"), report.RootElement.GetProperty("request").GetProperty("human_deck_id").GetString());
        Assert.Equal(4, report.RootElement.GetProperty("summary").GetProperty("unsupported_card_count").GetInt32());
        Assert.Equal("table", Props(run.Event(CompletedEvent), "mode"));
    }

    public static TheoryData<string> UnavailableDependencies() => ["decks", "catalog"];

    /// <summary>
    /// The selected table's deck reader or catalog card facts answering unavailable (each
    /// replaced in the mode's provider) exits <c>3</c> with the dependency and its state on
    /// standard error, the coverage refusal <c>unavailable</c>, no readiness event, and nothing
    /// changed.
    /// </summary>
    [Theory]
    [MemberData(nameof(UnavailableDependencies))]
    public async Task AnUnavailableDeckOrCatalogDependencyExitsThree(string dependency)
    {
        await using var host = await PlaytestCoverageTestHost.CreateAsync(fixture);
        var (owner, email) = await host.NewUserAsync();
        var (human, opponents) = await host.PoliticalTableAsync(owner, "Dependency Sentinel");
        var before = await host.StateAsync();

        var run = await host.RunAsync(
            services =>
            {
                if (dependency == "decks")
                {
                    services.RemoveAll<IDeckConstructionReader>();
                    services.AddSingleton<IDeckConstructionReader>(new UnavailableDecks(DecksState.Incompatible));
                }
                else
                {
                    services.RemoveAll<ICatalogDeckCards>();
                    services.AddSingleton<ICatalogDeckCards>(new UnavailableCards(CatalogState.Incompatible));
                }
            },
            TableArguments(email, human, opponents, json: true));

        await host.AssertUnchangedAsync(before);
        Assert.Equal(PlaytestCoverageExitCodes.Unavailable, run.ExitCode);
        Assert.Empty(run.Output);
        var state = dependency == "decks"
            ? DecksStateTokens.ToToken(DecksState.Incompatible)
            : CatalogStateTokens.ToToken(CatalogState.Incompatible);
        Assert.Equal($"playtest-coverage: the {dependency} dependency is {state}.{Environment.NewLine}", run.ErrorOutput);
        Assert.Equal("table|unavailable", Props(run.Event(RefusedEvent), "mode", "reason"));
        Assert.Empty(run.Events(ReadinessEvaluatedEvent));
        Assert.Empty(run.Events(DependencyUnavailableEvent));
        Assert.Empty(run.Events(CompletedEvent));
    }

    /// <summary>
    /// Catalog mode: the report's counts, groups, and unsupported cards equal the rules library's
    /// grouping of every Commander-legal card the published Catalog stream returns, standard
    /// output is one JSON document with <c>--json</c> and the summary without it, two runs agree,
    /// and the database is unchanged.
    /// </summary>
    [Fact]
    public async Task TheCatalogReportIsTheLibraryGroupingOfTheCommanderLegalCards()
    {
        await using var host = await PlaytestCoverageTestHost.CreateAsync(fixture);
        var before = await host.StateAsync();

        var first = await host.RunAsync("--commander-catalog", "--json");
        var second = await host.RunAsync("--json", "--commander-catalog");
        var plain = await host.RunAsync("--commander-catalog");

        await host.AssertUnchangedAsync(before);
        Assert.Equal((0, 0, 0), (first.ExitCode, second.ExitCode, plain.ExitCode));
        Assert.Equal(first.Output, second.Output);

        // The expectation, from the published stream and the rules library alone.
        var services = host.Readiness.Decks.Services;
        var adapter = services.GetRequiredService<IPlaytestAdapter>();
        var snapshots = new List<CatalogCardSnapshot>();
        Assert.IsType<CatalogCommanderLegalCardsResult.Completed>(await services.GetRequiredService<ICatalogCommanderLegalCards>().ReadAsync(
            (facts, _) =>
            {
                snapshots.Add(CardSnapshotNormalizer.Normalize(adapter.MapFacts(facts)));
                return ValueTask.CompletedTask;
            },
            Cancellation));
        var bundle = CapabilityBundle.Build(snapshots, PlaytestTableVersions.Capabilities, includeInitialCapabilities: true, builtAt: DateTimeOffset.UnixEpoch);
        var unsupported = snapshots
            .Where(snapshot => bundle.CardsByOracleId[snapshot.OracleCardId].SupportStatus != SupportStatus.Supported)
            .ToList();

        // The library's grouping over cards built here from the snapshot, its capability, and the classifier.
        var groups = CoverageGrouping.Group(unsupported.Select(snapshot => new CoverageCard
        {
            OracleCardId = snapshot.OracleCardId,
            Name = snapshot.Name,
            SupportStatus = bundle.CardsByOracleId[snapshot.OracleCardId].SupportStatus,
            TypeLine = snapshot.TypeLine,
            CardTypes = snapshot.CardTypes,
            Subtypes = snapshot.Subtypes,
            Requirements = CapabilityClassifier.RequirementsFor(snapshot),
        }));
        Assert.Contains(snapshots, static snapshot => snapshot.OracleCardId == Political.ToString("D"));

        using var report = first.Report();
        var root = report.RootElement;
        Assert.Equal(PlaytestCoverageOutput.CatalogReportType, root.GetProperty("report_type").GetString());
        Assert.Equal("incomplete", root.GetProperty("status").GetString());
        var summary = root.GetProperty("summary");
        Assert.Equal(
            (snapshots.Count, snapshots.Count - unsupported.Count, unsupported.Count, groups.Length),
            (summary.GetProperty("commander_legal_card_count").GetInt32(), summary.GetProperty("supported_card_count").GetInt32(),
                summary.GetProperty("unsupported_card_count").GetInt32(), summary.GetProperty("requirement_group_count").GetInt32()));
        // Each unsupported card's fields, in stream order, straight from its snapshot, capability, and requirements.
        Assert.Equal(
            unsupported.Select(snapshot =>
            {
                var capability = bundle.CardsByOracleId[snapshot.OracleCardId];
                return string.Join(
                    "|",
                    snapshot.OracleCardId,
                    snapshot.Name,
                    capability.SupportStatus == SupportStatus.Unsupported ? "unsupported" : "?",
                    snapshot.TypeLine,
                    string.Join(",", snapshot.CardTypes),
                    string.Join(",", snapshot.Subtypes),
                    string.Join(",", capability.UnsupportedReasons),
                    string.Join(",", CapabilityClassifier.RequirementsFor(snapshot).Select(static requirement =>
                        $"{requirement.Code}/{requirement.Category}/{requirement.Confidence}/{requirement.Source}")));
            }),
            root.GetProperty("unsupported_cards").EnumerateArray().Select(static card => string.Join(
                "|",
                card.GetProperty("oracle_card_id").GetString(),
                card.GetProperty("name").GetString(),
                card.GetProperty("support_status").GetString(),
                card.GetProperty("type_line").GetString(),
                Texts(card.GetProperty("card_types")),
                Texts(card.GetProperty("subtypes")),
                Texts(card.GetProperty("reasons")),
                string.Join(",", card.GetProperty("requirements").EnumerateArray().Select(static requirement =>
                    $"{requirement.GetProperty("code").GetString()}/{requirement.GetProperty("category").GetString()}/" +
                    $"{requirement.GetProperty("confidence").GetString()}/{requirement.GetProperty("source").GetString()}")))));
        Assert.Equal(
            groups.Select(static group => string.Join(
                "|",
                group.Code,
                group.Category,
                group.Confidence,
                group.Count.ToString(CultureInfo.InvariantCulture),
                string.Join(",", group.CardTypeCounts.Select(static pair => $"{pair.Key}={pair.Value}")),
                string.Join(",", group.SupportStatusCounts.Select(static pair => $"{pair.Key}={pair.Value}")),
                string.Join(",", group.Cards.Select(static card => card.OracleCardId)))),
            root.GetProperty("requirement_groups").EnumerateArray().Select(static group => string.Join(
                "|",
                group.GetProperty("code").GetString(),
                group.GetProperty("category").GetString(),
                group.GetProperty("confidence").GetString(),
                group.GetProperty("count").GetInt64().ToString(CultureInfo.InvariantCulture),
                Counts(group.GetProperty("card_type_counts"), "card_type"),
                Counts(group.GetProperty("support_status_counts"), "support_status"),
                string.Join(",", group.GetProperty("cards").EnumerateArray().Select(static card => card.GetProperty("oracle_card_id").GetString())))));
        Assert.Equal(
            snapshots.Count(snapshot => bundle.CardsByOracleId[snapshot.OracleCardId].SupportStatus == SupportStatus.Supported) is var supportedCount and > 0
                ? $"supported={supportedCount},unsupported={unsupported.Count}"
                : $"unsupported={unsupported.Count}",
            Counts(root.GetProperty("support_status_counts"), "support_status"));
        var political = root.GetProperty("requirement_groups").EnumerateArray().Single(static group => group.GetProperty("code").GetString() == "political_choice");
        Assert.Contains(political.GetProperty("cards").EnumerateArray(), static card => card.GetProperty("name").GetString() == PoliticalName);
        Assert.Equal(PlaytestTableVersions.Capabilities, root.GetProperty("versions").GetProperty("capabilities").GetString());

        var headline = $"Commander catalog coverage: incomplete · cards: {snapshots.Count} · supported: {snapshots.Count - unsupported.Count} · unsupported: {unsupported.Count} · requirement groups: {groups.Length}";
        Assert.StartsWith(headline + Environment.NewLine, first.ErrorOutput, StringComparison.Ordinal);
        Assert.Equal(first.ErrorOutput, plain.Output);
        Assert.Empty(plain.ErrorOutput);

        Assert.Equal(
            $"catalog|{snapshots.Count}|{unsupported.Count}|{groups.Length}",
            Props(first.Event(CompletedEvent), "mode", "cardCount", "unsupportedCount", "groupCount"));
        Assert.Empty(first.Events(ReadinessEvaluatedEvent));
        AssertNothingCarries([first, second, plain], [Political.ToString("D"), PoliticalName], includeOutput: false);
    }

    /// <summary>An unreadable catalog makes catalog mode unavailable: exit <c>3</c>, the refusal <c>unavailable</c>, and nothing printed.</summary>
    [Fact]
    public async Task AnUnreadableCatalogExitsThree()
    {
        await using var host = await PlaytestCoverageTestHost.CreateAsync(fixture);
        var before = await host.StateAsync();

        var run = await host.RunAsync(
            static services =>
            {
                services.RemoveAll<ICatalogCommanderLegalCards>();
                services.AddSingleton<ICatalogCommanderLegalCards>(new UnavailableCatalog(CatalogState.Incompatible));
            },
            "--commander-catalog",
            "--json");

        await host.AssertUnchangedAsync(before);
        Assert.Equal(PlaytestCoverageExitCodes.Unavailable, run.ExitCode);
        Assert.Empty(run.Output);
        Assert.Equal(
            $"playtest-coverage: the catalog dependency is {CatalogStateTokens.ToToken(CatalogState.Incompatible)}.{Environment.NewLine}",
            run.ErrorOutput);
        Assert.Equal("catalog|unavailable", Props(run.Event(RefusedEvent), "mode", "reason"));
        Assert.Empty(run.Events(CompletedEvent));
    }

    private static string Texts(JsonElement array) =>
        string.Join(",", array.EnumerateArray().Select(static value => value.GetString()));

    private static string Counts(JsonElement array, string key) =>
        string.Join(",", array.EnumerateArray().Select(item =>
            $"{item.GetProperty(key).GetString()}={item.GetProperty("count").GetInt64().ToString(CultureInfo.InvariantCulture)}"));

    /// <summary>The named properties of an event, as invariant text joined by <c>|</c>.</summary>
    private static string Props(IReadOnlyDictionary<string, object?> properties, params string[] keys) =>
        string.Join("|", keys.Select(key => Convert.ToString(properties[key], CultureInfo.InvariantCulture)));

    /// <summary>No captured event, and no standard error (or standard output when <paramref name="includeOutput"/>), contains any of <paramref name="values"/>.</summary>
    private static void AssertNothingCarries(IEnumerable<CoverageRun> runs, IEnumerable<string> values, bool includeOutput)
    {
        var texts = runs
            .SelectMany(run => run.Logs.Entries.Select(static entry => entry.SearchableText)
                .Append(run.ErrorOutput)
                .Concat(includeOutput ? [run.Output] : []))
            .ToArray();
        Assert.NotEmpty(texts);
        foreach (var value in values)
        {
            Assert.All(texts, text => Assert.DoesNotContain(value, text, StringComparison.OrdinalIgnoreCase));
        }
    }

    private sealed class UnavailableCatalog(CatalogState state) : ICatalogCommanderLegalCards
    {
        public Task<CatalogCommanderLegalCardsResult> ReadAsync(
            Func<DeckCatalogCardFacts, CancellationToken, ValueTask> visit,
            CancellationToken cancellationToken) =>
            Task.FromResult<CatalogCommanderLegalCardsResult>(new CatalogCommanderLegalCardsResult.Unavailable(state));
    }

    private sealed class UnavailableDecks(DecksState state) : IDeckConstructionReader
    {
        public Task<DecksResult<DeckConstruction?>> ReadAsync(Guid ownerId, Guid deckId, CancellationToken cancellationToken) =>
            Task.FromResult<DecksResult<DeckConstruction?>>(new DecksResult<DeckConstruction?>.Unavailable(state));

        public Task<DecksResult<IReadOnlyList<DeckSummary>>> ListCommanderDecksAsync(Guid ownerId, CancellationToken cancellationToken) =>
            Task.FromResult<DecksResult<IReadOnlyList<DeckSummary>>>(new DecksResult<IReadOnlyList<DeckSummary>>.Unavailable(state));
    }

    private sealed class UnavailableCards(CatalogState state) : ICatalogDeckCards
    {
        public Task<DeckCatalogCardsResult> GetAsync(
            IReadOnlyCollection<Guid> oracleCardIds,
            IReadOnlyCollection<Guid> printIds,
            CancellationToken cancellationToken) =>
            Task.FromResult<DeckCatalogCardsResult>(new DeckCatalogCardsResult.Unavailable(state));
    }
}
