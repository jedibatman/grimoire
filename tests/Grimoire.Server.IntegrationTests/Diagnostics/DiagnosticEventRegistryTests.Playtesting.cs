using System.Reflection;
using Grimoire.Server.Infrastructure.Diagnostics;
using Microsoft.Extensions.Logging;

namespace Grimoire.Server.IntegrationTests.Diagnostics;

/// <summary>The registry checks for the playtesting block, 2100–2199.</summary>
public sealed partial class DiagnosticEventRegistryTests
{
    /// <summary>
    /// The playtesting block, <c>2100</c>–<c>2199</c>: six contiguous, disjoint sub-blocks
    /// that cover the block, and every playtesting event inside one.
    /// </summary>
    [Fact]
    public void PlaytestingEventsSitInTheirSubBlocks()
    {
        (int First, int Last)[] subBlocks =
        [
            (DiagnosticEvents.PlaytestStoreFirstEventId, DiagnosticEvents.PlaytestStoreLastEventId),
            (DiagnosticEvents.PlaytestCommandFirstEventId, DiagnosticEvents.PlaytestCommandLastEventId),
            (DiagnosticEvents.PlaytestReadinessFirstEventId, DiagnosticEvents.PlaytestReadinessLastEventId),
            (DiagnosticEvents.PlaytestRulesShapeFirstEventId, DiagnosticEvents.PlaytestRulesShapeLastEventId),
            (DiagnosticEvents.PlaytestIngestFirstEventId, DiagnosticEvents.PlaytestIngestLastEventId),
            (DiagnosticEvents.PlaytestCoverageFirstEventId, DiagnosticEvents.PlaytestCoverageLastEventId)
        ];
        Assert.Equal(
            [(2100, 2119), (2120, 2149), (2150, 2169), (2170, 2179), (2180, 2189), (2190, 2199)],
            subBlocks);
        Assert.Equal((2100, 2199), (DiagnosticEvents.PlaytestingFirstEventId, DiagnosticEvents.PlaytestingLastEventId));
        Assert.True(DiagnosticEvents.AnalyticsLastEventId < DiagnosticEvents.PlaytestingFirstEventId);

        var outside = Events
            .Where(static entry => entry.Id is >= DiagnosticEvents.PlaytestingFirstEventId and <= DiagnosticEvents.PlaytestingLastEventId)
            .Where(entry => !subBlocks.Any(block => entry.Id >= block.First && entry.Id <= block.Last))
            .Select(static entry => $"{entry.Id} {entry.Method}");

        Assert.Empty(outside);
        Assert.All(
            Events.Where(static entry => entry.Id is >= DiagnosticEvents.PlaytestingFirstEventId and <= DiagnosticEvents.PlaytestingLastEventId),
            static entry => Assert.StartsWith(nameof(DiagnosticEvents) + ".", entry.Method, StringComparison.Ordinal));
    }

    /// <summary>Exactly the declared playtesting events, each with its fixed id and name.</summary>
    [Fact]
    public void PlaytestingEventsAreDeclaredInTheRegistry()
    {
        var playtesting = Events
            .Where(static entry => entry.Id is >= DiagnosticEvents.PlaytestingFirstEventId and <= DiagnosticEvents.PlaytestingLastEventId)
            .OrderBy(static entry => entry.Id)
            .Select(static entry => (entry.Id, entry.Name))
            .ToList();

        Assert.Equal(
            [
                (2100, "PlaytestSessionStarted"),
                (2101, "PlaytestSessionEnded"),
                (2102, "PlaytestSessionCapacityRefused"),
                (2103, "PlaytestSessionSweepCompleted"),
                (2120, "PlaytestCommandApplied"),
                (2121, "PlaytestCommandRejected"),
                (2122, "PlaytestCommandConflict"),
                (2123, "PlaytestCommandStale"),
                (2124, "PlaytestCommandReused"),
                (2125, "PlaytestCommandReplayed"),
                (2126, "PlaytestAiAdvanced"),
                (2150, "PlaytestReadinessEvaluated"),
                (2151, "PlaytestRequestRejected"),
                (2152, "PlaytestDependencyUnavailable"),
                (2170, "PlaytestRulesShapeCreated"),
                (2171, "PlaytestRulesShapeVerified"),
                (2172, "PlaytestRulesShapeRefused"),
                (2173, "PlaytestRulesShapeOwnershipRefused"),
                (2174, "PlaytestRulesTextShapeCreated"),
                (2175, "PlaytestRulesTextShapeVerified"),
                (2176, "PlaytestRulesTextShapeRefused"),
                (2177, "PlaytestRulesTextShapeOwnershipRefused"),
                (2180, "RulesIngestCompleted"),
                (2181, "RulesIngestFailed"),
                (2182, "RulesIngestRefused"),
                (2183, "BanlistIngestCompleted"),
                (2184, "BanlistIngestRefused"),
                (2190, "PlaytestCoverageCompleted"),
                (2191, "PlaytestCoverageRefused")
            ],
            playtesting);
    }

    /// <summary>
    /// Every playtesting event carries the trace identifier and the outcome, and every other
    /// value is a number, a flag, a token from a closed set, or a 12-character fingerprint
    /// prefix. No playtesting event carries an identifier of any kind, so no session, deck,
    /// user, card, or action identifier can reach the log through a parameter.
    /// </summary>
    [Fact]
    public void PlaytestingEventsCarryOnlyTokensAndNumbers()
    {
        string[] tokenNames =
        [
            "traceId", "route", "outcome", "reason", "cause", "stopReason", "aiPolicyVersion", "capabilityVersion",
            "fingerprint", "errorCode", "dependency", "state", "objectClass", "sourceKind", "mode"
        ];
        Type[] valueTypes = [typeof(bool), typeof(int), typeof(double)];
        var methods = typeof(DiagnosticEvents)
            .GetMethods(BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Where(static method => method.GetCustomAttribute<LoggerMessageAttribute>() is { EventId: >= 2100 and <= 2199 })
            .ToList();
        Assert.Equal(29, methods.Count);

        foreach (var method in methods)
        {
            var parameters = method.GetParameters().Where(static parameter => parameter.ParameterType != typeof(ILogger)).ToList();
            var eventName = method.GetCustomAttribute<LoggerMessageAttribute>()!.EventName!;
            Assert.Contains(parameters, static parameter => parameter is { Name: "traceId" });
            Assert.Contains(parameters, static parameter => parameter is { Name: "outcome" });

            foreach (var parameter in parameters)
            {
                Assert.True(
                    parameter.ParameterType == typeof(string)
                        ? tokenNames.Contains(parameter.Name, StringComparer.Ordinal)
                        : valueTypes.Contains(parameter.ParameterType),
                    $"{eventName}.{parameter.Name} ({parameter.ParameterType.Name}) is not a token or a number.");
            }
        }
    }

    /// <summary>The playtesting wrappers reduce every value outside its closed set to a token.</summary>
    [Fact]
    public void PlaytestingEventsReduceHostileValuesToTokens()
    {
        using var logs = new TestLogCollectorProvider();
        var logger = logs.CreateLogger("Playtesting");
        const string Hostile = "Host=db;Password=secret Lightning Bolt";
        const string Fingerprint = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

        DiagnosticEvents.PlaytestSessionStarted(logger, 3, 1, true, "playtester-ai-policy-v2", Hostile, Fingerprint, 1.5);
        DiagnosticEvents.PlaytestSessionEnded(logger, Hostile, 2, 60.5, Hostile);
        DiagnosticEvents.PlaytestSessionCapacityRefused(logger, 16, 16);
        DiagnosticEvents.PlaytestSessionSweepCompleted(logger, 1, 2, 1.5);
        DiagnosticEvents.PlaytestCommandApplied(logger, "playtest_action", Hostile, 4, Fingerprint.ToUpperInvariant(), 1.5);
        DiagnosticEvents.PlaytestCommandRejected(logger, Hostile, "unexpected_action_args", 1.5);
        DiagnosticEvents.PlaytestCommandRejected(logger, "playtest_advance", Hostile, 1.5);
        DiagnosticEvents.PlaytestCommandConflict(logger, "playtest_action", Hostile, 1.5);
        DiagnosticEvents.PlaytestCommandStale(logger, "playtest_advance", 2, 1.5);
        DiagnosticEvents.PlaytestCommandReused(logger, Hostile, 1.5);
        DiagnosticEvents.PlaytestCommandReplayed(logger, "playtest_action", 1.5);
        DiagnosticEvents.PlaytestAiAdvanced(logger, "ai_failed", 3, Hostile, Hostile, 1.5);
        DiagnosticEvents.PlaytestAiAdvanced(logger, "budget_exhausted", 25, "playtester-ai-policy-v2", null, 1.5);
        DiagnosticEvents.PlaytestReadinessEvaluated(logger, "playtest_start", Hostile, 1, 2, 1.5);
        DiagnosticEvents.PlaytestRequestRejected(logger, "playtest_readiness", Hostile, 1.5);
        DiagnosticEvents.PlaytestDependencyUnavailable(logger, "playtest_read", "rules", Hostile, 1.5);
        DiagnosticEvents.PlaytestRulesShapeCreated(logger, 1, 1.5);
        DiagnosticEvents.PlaytestRulesShapeVerified(logger, 1, 1.5);
        DiagnosticEvents.PlaytestRulesShapeRefused(logger, Hostile, Hostile, 1, 1.5);
        DiagnosticEvents.PlaytestRulesShapeOwnershipRefused(logger, "ownership", 1, 1.5);
        DiagnosticEvents.PlaytestRulesTextShapeCreated(logger, 1, 1.5);
        DiagnosticEvents.PlaytestRulesTextShapeVerified(logger, 1, 1.5);
        DiagnosticEvents.PlaytestRulesTextShapeRefused(logger, Hostile, Hostile, 1, 1.5);
        DiagnosticEvents.PlaytestRulesTextShapeOwnershipRefused(logger, Hostile, 1, 1.5);
        DiagnosticEvents.RulesIngestCompleted(logger, "url", 3000, 120, 0, false, 1.5);
        DiagnosticEvents.RulesIngestCompleted(logger, Hostile, 3000, 120, 2900, true, 1.5);
        DiagnosticEvents.RulesIngestFailed(logger, Hostile, Hostile, 1.5);
        DiagnosticEvents.RulesIngestRefused(logger, "file", "path_refused", 1.5);
        DiagnosticEvents.BanlistIngestCompleted(logger, 80, 2, 1, 3, 1.5);
        DiagnosticEvents.BanlistIngestRefused(logger, Hostile, 1.5);
        DiagnosticEvents.PlaytestCoverageCompleted(logger, "catalog", 500, 40, 7, 1.5);
        DiagnosticEvents.PlaytestCoverageRefused(logger, Hostile, Hostile, 1.5);

        Assert.Equal(
            [
                2100, 2101, 2102, 2103, 2120, 2121, 2121, 2122, 2123, 2124, 2125, 2126, 2126, 2150, 2151, 2152, 2170, 2171,
                2172, 2173, 2174, 2175, 2176, 2177, 2180, 2180, 2181, 2182, 2183, 2184, 2190, 2191
            ],
            logs.Entries.Select(static entry => entry.EventId.Id));
        Assert.All(logs.Entries, static entry =>
        {
            Assert.DoesNotContain("secret", entry.SearchableText, StringComparison.Ordinal);
            Assert.DoesNotContain("Lightning", entry.SearchableText, StringComparison.Ordinal);
            Assert.DoesNotContain("0123456789abcdef0", entry.SearchableText, StringComparison.Ordinal);
        });
        Assert.Contains(
            "liveCount=3 userLiveCount=1 evicted=True aiPolicyVersion=playtester-ai-policy-v2 capabilityVersion=unknown fingerprint=0123456789ab",
            logs.Entries[0].Message,
            StringComparison.Ordinal);
        Assert.Contains("outcome=ended reason=unknown liveCount=2 ageSeconds=60.5 fingerprint=unknown", logs.Entries[1].Message, StringComparison.Ordinal);
        Assert.Contains("liveCount=16 globalCap=16", logs.Entries[2].Message, StringComparison.Ordinal);
        Assert.Contains("route=playtest_action outcome=applied stopReason=unknown aiSteps=4 fingerprint=unknown", logs.Entries[4].Message, StringComparison.Ordinal);
        Assert.Contains("route=unknown outcome=rejected reason=unexpected_action_args", logs.Entries[5].Message, StringComparison.Ordinal);
        Assert.Contains("route=playtest_advance outcome=rejected reason=unknown", logs.Entries[6].Message, StringComparison.Ordinal);
        Assert.Contains("outcome=conflict cause=unknown", logs.Entries[7].Message, StringComparison.Ordinal);
        Assert.Contains("outcome=stale staleDeckCount=2", logs.Entries[8].Message, StringComparison.Ordinal);
        Assert.Contains("route=unknown outcome=reused", logs.Entries[9].Message, StringComparison.Ordinal);
        Assert.Contains(
            "outcome=failed stopReason=ai_failed steps=3 aiPolicyVersion=unknown errorCode=unknown",
            logs.Entries[11].Message,
            StringComparison.Ordinal);
        Assert.Contains(
            "outcome=advanced stopReason=budget_exhausted steps=25 aiPolicyVersion=playtester-ai-policy-v2 errorCode=none",
            logs.Entries[12].Message,
            StringComparison.Ordinal);
        Assert.Contains("route=playtest_start outcome=unknown tableBlockerCount=1 deckBlockerCount=2", logs.Entries[13].Message, StringComparison.Ordinal);
        Assert.Contains("outcome=rejected reason=unknown", logs.Entries[14].Message, StringComparison.Ordinal);
        Assert.Contains("route=playtest_read outcome=unavailable dependency=rules state=unknown", logs.Entries[15].Message, StringComparison.Ordinal);
        Assert.Contains("outcome=created manifestVersion=1", logs.Entries[16].Message, StringComparison.Ordinal);
        Assert.Contains("reason=database_refused objectClass=unknown manifestVersion=1", logs.Entries[18].Message, StringComparison.Ordinal);
        Assert.Contains("Playtest rules text shape created", logs.Entries[20].Message, StringComparison.Ordinal);
        Assert.Contains("outcome=created manifestVersion=1", logs.Entries[20].Message, StringComparison.Ordinal);
        Assert.Contains("outcome=verified manifestVersion=1", logs.Entries[21].Message, StringComparison.Ordinal);
        Assert.Contains(
            "outcome=refused reason=database_refused objectClass=unknown manifestVersion=1",
            logs.Entries[22].Message,
            StringComparison.Ordinal);
        Assert.Contains("outcome=refused reason=database_refused manifestVersion=1", logs.Entries[23].Message, StringComparison.Ordinal);
        Assert.Contains(
            "outcome=completed sourceKind=url ruleCount=3000 headingCount=120 textRowCount=0",
            logs.Entries[24].Message,
            StringComparison.Ordinal);
        Assert.Contains(
            "outcome=text_added sourceKind=unknown ruleCount=3000 headingCount=120 textRowCount=2900",
            logs.Entries[25].Message,
            StringComparison.Ordinal);
        Assert.Contains("outcome=failed sourceKind=unknown reason=unknown", logs.Entries[26].Message, StringComparison.Ordinal);
        Assert.Contains("outcome=refused sourceKind=file reason=path_refused", logs.Entries[27].Message, StringComparison.Ordinal);
        Assert.Contains("entryCount=80 unresolvedCount=2 ambiguousCount=1 categoryCount=3", logs.Entries[28].Message, StringComparison.Ordinal);
        Assert.Contains("outcome=refused reason=unknown", logs.Entries[29].Message, StringComparison.Ordinal);
        Assert.Contains("mode=catalog cardCount=500 unsupportedCount=40 groupCount=7", logs.Entries[30].Message, StringComparison.Ordinal);
        Assert.Contains("mode=unknown reason=unknown", logs.Entries[31].Message, StringComparison.Ordinal);
    }
}
