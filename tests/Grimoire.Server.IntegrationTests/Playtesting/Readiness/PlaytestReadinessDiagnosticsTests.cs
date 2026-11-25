using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Decks.Contracts;
using Grimoire.Server.Features.Playtesting.Internal.Persistence;
using Grimoire.Server.Features.Playtesting.Internal.Readiness;
using Grimoire.Server.IntegrationTests.Diagnostics;
using Microsoft.Extensions.Logging;
using static Grimoire.Server.IntegrationTests.Playtesting.Readiness.ReadinessInputsFixture;
using Rejections = Grimoire.Server.Features.Playtesting.Internal.Readiness.PlaytestRequestRejections;

namespace Grimoire.Server.IntegrationTests.Playtesting.Readiness;

/// <summary>
/// The readiness, setup, and freshness outcomes on the frozen events, and the never-logged
/// list: no deck or card identifier or name, seed, fingerprint, or digest reaches a log.
/// </summary>
public sealed class PlaytestReadinessDiagnosticsTests
{
    private static (IReadOnlyList<CapturedLogEntry> Entries, IReadOnlyDictionary<string, object?> Properties) Logged(Action<ILogger> log)
    {
        var logs = new TestLogCollectorProvider();
        using (var loggers = LoggerFactory.Create(builder => builder.SetMinimumLevel(LogLevel.Trace).AddProvider(logs)))
        {
            log(loggers.CreateLogger("Grimoire.Playtesting"));
        }

        var entries = logs.Entries;
        return (entries, entries.Count == 1 ? entries[0].Properties : new Dictionary<string, object?>());
    }

    private static void AssertEvent(
        IReadOnlyList<CapturedLogEntry> entries,
        int eventId,
        params (string Key, object Value)[] properties)
    {
        var entry = Assert.Single(entries);
        Assert.Equal(eventId, entry.EventId.Id);
        foreach (var (key, value) in properties)
        {
            Assert.Equal(value, entry.Properties[key]);
        }
    }

    [Fact]
    public void APreparedOutcomeLogsItsBlockerCountsByScope()
    {
        var ready = Evaluate(Inputs());
        var blocked = Evaluate(Inputs(
            human: Deck("Blocked Human", Unsupported, (Island, 99)),
            withBanlist: false,
            catalogReady: false));

        var (readyLog, _) = Logged(logger => PlaytestReadinessDiagnostics.Preparation(logger, PlaytestReadinessDiagnostics.ReadinessRoute, ready, 4.5));
        var (blockedLog, _) = Logged(logger => PlaytestReadinessDiagnostics.Preparation(logger, PlaytestReadinessDiagnostics.StartRoute, blocked, 4.5));

        AssertEvent(readyLog, 2150, ("route", "playtest_readiness"), ("outcome", "ready"), ("tableBlockerCount", 0), ("deckBlockerCount", 0));
        AssertEvent(blockedLog, 2150, ("route", "playtest_start"), ("outcome", "blocked"), ("tableBlockerCount", 2), ("deckBlockerCount", 1));
    }

    [Fact]
    public void ARefusalLogsItsReason()
    {
        var (missing, _) = Logged(logger => PlaytestReadinessDiagnostics.Preparation(
            logger, PlaytestReadinessDiagnostics.StartRoute, new PlaytestPreparation.DeckNotFound(), 1));
        AssertEvent(missing, 2151, ("route", "playtest_start"), ("outcome", "rejected"), ("reason", "deck_not_found"));

        foreach (var reason in new[]
        {
            Rejections.MalformedOpponent, Rejections.OpponentCount, Rejections.DuplicateOpponent,
            Rejections.HumanAsOpponent, Rejections.OpponentUnavailable, Rejections.OpponentNotCommander,
        })
        {
            var (refused, _) = Logged(logger => PlaytestReadinessDiagnostics.Preparation(
                logger, PlaytestReadinessDiagnostics.ReadinessRoute, PlaytestRequestChecks.Reject(reason), 1));
            AssertEvent(refused, 2151, ("route", "playtest_readiness"), ("reason", reason));
        }
    }

    [Fact]
    public void AnUnavailableDependencyLogsItsState()
    {
        var (decks, _) = Logged(logger => PlaytestReadinessDiagnostics.Preparation(
            logger, PlaytestReadinessDiagnostics.StartRoute, new PlaytestPreparation.DecksUnavailable(DecksState.Incompatible), 1));
        var (catalog, _) = Logged(logger => PlaytestReadinessDiagnostics.Preparation(
            logger, PlaytestReadinessDiagnostics.ReadinessRoute, new PlaytestPreparation.CatalogUnavailable(CatalogState.Absent), 1));
        var (rules, _) = Logged(logger => PlaytestReadinessDiagnostics.Preparation(
            logger, PlaytestReadinessDiagnostics.ReadinessRoute, new PlaytestPreparation.RulesUnavailable(PlaytestingState.Incompatible), 1));

        AssertEvent(decks, 2152, ("route", "playtest_start"), ("outcome", "unavailable"), ("dependency", "decks"), ("state", "incompatible"));
        AssertEvent(catalog, 2152, ("route", "playtest_readiness"), ("dependency", "catalog"), ("state", "absent"));
        AssertEvent(rules, 2152, ("route", "playtest_readiness"), ("dependency", "rules"), ("state", "incompatible"));
    }

    [Fact]
    public void TheSetupAndFreshnessLogOnlyAnUnavailableDependency()
    {
        var (setupDecks, _) = Logged(logger => PlaytestReadinessDiagnostics.Setup(logger, new PlaytestSetupRead.DecksUnavailable(DecksState.Absent), 1));
        var (setupRules, _) = Logged(logger => PlaytestReadinessDiagnostics.Setup(logger, new PlaytestSetupRead.RulesUnavailable(PlaytestingState.Absent), 1));
        var (setupMissing, _) = Logged(logger => PlaytestReadinessDiagnostics.Setup(logger, new PlaytestSetupRead.DeckNotFound(), 1));
        var (freshDecks, _) = Logged(logger => PlaytestReadinessDiagnostics.Freshness(
            logger, PlaytestReadinessDiagnostics.ActionRoute, new PlaytestFreshness.DecksUnavailable(DecksState.Incompatible), 1));
        var (fresh, _) = Logged(logger => PlaytestReadinessDiagnostics.Freshness(
            logger, PlaytestReadinessDiagnostics.AdvanceRoute, new PlaytestFreshness.Fresh(), 1));
        var (stale, _) = Logged(logger => PlaytestReadinessDiagnostics.Freshness(
            logger, PlaytestReadinessDiagnostics.AdvanceRoute, new PlaytestFreshness.Stale([Guid.NewGuid()]), 1));

        AssertEvent(setupDecks, 2152, ("route", "playtest_setup"), ("dependency", "decks"), ("state", "absent"));
        AssertEvent(setupRules, 2152, ("route", "playtest_setup"), ("dependency", "rules"), ("state", "absent"));
        AssertEvent(freshDecks, 2152, ("route", "playtest_action"), ("dependency", "decks"), ("state", "incompatible"));
        Assert.Empty(setupMissing);
        Assert.Empty(fresh);
        Assert.Empty(stale);
    }

    [Fact]
    public void NoDeckCardSeedOrFingerprintIsLogged()
    {
        var human = Deck("Sentinel Human Deck", Unsupported, (Island, 98), (SolRing, 1));
        var snapshot = Snapshot("completed", Entry("Sol Ring", SolRing));
        var prepared = Evaluate(Inputs(human: human, banlist: snapshot));
        Assert.False(prepared.Report.Ready);
        var table = prepared.Table;
        var staleId = Guid.NewGuid();

        var logs = new TestLogCollectorProvider();
        using (var loggers = LoggerFactory.Create(builder => builder.SetMinimumLevel(LogLevel.Trace).AddProvider(logs)))
        {
            var logger = loggers.CreateLogger("Grimoire.Playtesting");
            foreach (var route in new[] { PlaytestReadinessDiagnostics.ReadinessRoute, PlaytestReadinessDiagnostics.StartRoute, PlaytestReadinessDiagnostics.CoverageRoute })
            {
                PlaytestReadinessDiagnostics.Preparation(logger, route, prepared, 2);
            }

            PlaytestReadinessDiagnostics.Preparation(logger, PlaytestReadinessDiagnostics.StartRoute, PlaytestRequestChecks.Reject(Rejections.OpponentUnavailable), 2);
            PlaytestReadinessDiagnostics.Freshness(logger, PlaytestReadinessDiagnostics.ActionRoute, new PlaytestFreshness.Stale([staleId]), 2);
        }

        var never = new List<string>
        {
            Seed,
            table.SessionFingerprint,
            prepared.Report.Facts.SnapshotDigest,
            staleId.ToString("D"),
            staleId.ToString("N"),
        };
        foreach (var deck in new[] { human }.Concat(ReadyOpponents))
        {
            never.Add(deck.Id.ToString("D"));
            never.Add(deck.Name);
        }

        never.AddRange(table.DeckFingerprints.Values);
        foreach (var card in new[] { Bears, Island, SolRing, Unsupported })
        {
            never.Add(card.OracleCardId);
            never.Add(card.Name);
        }

        Assert.Equal(4, logs.Entries.Count);
        var text = string.Join("\n", logs.Entries.Select(static entry => entry.SearchableText));
        Assert.All(never, value => Assert.DoesNotContain(value, text, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void AnUnknownRouteIsLoggedAsUnknown()
    {
        var (entries, properties) = Logged(logger => PlaytestReadinessDiagnostics.Preparation(
            logger, "playtest_setup", Evaluate(Inputs()), 1));

        Assert.Equal(2150, Assert.Single(entries).EventId.Id);
        Assert.Equal("unknown", properties["route"]);
    }
}
