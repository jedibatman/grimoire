using System.Reflection;
using Grimoire.Server.Infrastructure.Diagnostics;
using Microsoft.Extensions.Logging;

namespace Grimoire.Server.IntegrationTests.Diagnostics;

/// <summary>The registry checks for the decks block, 1800–1899.</summary>
public sealed partial class DiagnosticEventRegistryTests
{
    /// <summary>
    /// The decks block, <c>1800</c>–<c>1899</c>:
    /// three contiguous, disjoint sub-blocks, an unused tail no event may use, and every decks
    /// event inside its sub-blocks.
    /// </summary>
    [Fact]
    public void DecksEventsSitInTheirSubBlocks()
    {
        (int First, int Last)[] subBlocks =
        [
            (DiagnosticEvents.DecksPersistenceFirstEventId, DiagnosticEvents.DecksPersistenceLastEventId),
            (DiagnosticEvents.DecksConstructionFirstEventId, DiagnosticEvents.DecksConstructionLastEventId),
            (DiagnosticEvents.DecksImportFirstEventId, DiagnosticEvents.DecksImportLastEventId)
        ];
        Assert.Equal([(1800, 1819), (1820, 1849), (1850, 1879)], subBlocks);
        Assert.Equal((1800, 1899), (DiagnosticEvents.DecksFirstEventId, DiagnosticEvents.DecksLastEventId));

        var outside = Events
            .Where(static entry => entry.Id is >= DiagnosticEvents.DecksFirstEventId and <= DiagnosticEvents.DecksLastEventId)
            .Where(entry => !subBlocks.Any(block => entry.Id >= block.First && entry.Id <= block.Last))
            .Select(static entry => $"{entry.Id} {entry.Method}");

        Assert.Empty(outside);
    }

    /// <summary>Exactly the declared deck events, each with its fixed id and name.</summary>
    [Fact]
    public void DecksEventsAreDeclaredInTheRegistry()
    {
        var decks = Events
            .Where(static entry => entry.Id is >= DiagnosticEvents.DecksFirstEventId and <= DiagnosticEvents.DecksLastEventId)
            .OrderBy(static entry => entry.Id)
            .Select(static entry => (entry.Id, entry.Name))
            .ToList();

        Assert.Equal(
            [
                (1800, "DeckShapeCreated"),
                (1801, "DeckShapeVerified"),
                (1802, "DeckShapeRefused"),
                (1803, "DeckShapeOwnershipRefused"),
                (1804, "DecksUnavailable"),
                (1820, "DeckCreated"),
                (1821, "DeckUpdated"),
                (1822, "DeckDeleted"),
                (1823, "DeckEntryChanged"),
                (1824, "DeckCommanderChanged"),
                (1825, "DeckConstructionDeadlockRetried"),
                (1850, "DeckImportPreviewed"),
                (1851, "DeckImportApplied"),
                (1852, "DeckImportStale"),
                (1853, "DeckImportIncomplete")
            ],
            decks);
    }

    /// <summary>
    /// Every deck event carries the trace identifier, the outcome, and the elapsed time, and
    /// every other value is a number, a flag, or a string from a closed set of token names:
    /// no source text, file name, card or deck name, note, identifier, or fingerprint can
    /// reach the log through a parameter.
    /// </summary>
    [Fact]
    public void DecksEventsCarryOnlyTokensAndNumbers()
    {
        string[] tokenNames =
        [
            "traceId", "route", "outcome", "transport", "state", "objectClass", "reason", "manifestVersion", "change",
            "section", "kind", "mode", "source", "operation"
        ];
        Type[] valueTypes = [typeof(bool), typeof(int), typeof(double)];
        var methods = typeof(DiagnosticEvents)
            .GetMethods(BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Where(static method => method.GetCustomAttribute<LoggerMessageAttribute>() is { EventId: >= 1800 and <= 1899 })
            .ToList();
        Assert.Equal(15, methods.Count);

        foreach (var method in methods)
        {
            var parameters = method.GetParameters().Where(static parameter => parameter.ParameterType != typeof(ILogger)).ToList();
            var eventName = method.GetCustomAttribute<LoggerMessageAttribute>()!.EventName;
            Assert.Contains(parameters, static parameter => parameter is { Name: "traceId" });
            Assert.Contains(parameters, static parameter => parameter is { Name: "outcome" });
            Assert.Contains(parameters, static parameter => parameter.Name == "elapsedMs" && parameter.ParameterType == typeof(double));

            foreach (var parameter in parameters)
            {
                var where = $"{eventName}.{parameter.Name}";
                Assert.True(
                    parameter.ParameterType == typeof(string)
                        ? tokenNames.Contains(parameter.Name, StringComparer.Ordinal)
                        : valueTypes.Contains(parameter.ParameterType),
                    $"{where} ({parameter.ParameterType.Name}) is not a token or a number.");
            }
        }
    }

    /// <summary>The deck wrappers reduce every value outside its closed set to a token.</summary>
    [Fact]
    public void DecksEventsReduceHostileValuesToTokens()
    {
        using var logs = new TestLogCollectorProvider();
        var logger = logs.CreateLogger("Decks");
        const string Hostile = "Host=db;Password=secret Lightning Bolt";

        DiagnosticEvents.DeckShapeCreated(logger, Hostile, 1.5);
        DiagnosticEvents.DeckShapeVerified(logger, "v1", 1.5);
        DiagnosticEvents.DeckShapeRefused(logger, Hostile, Hostile, Hostile, 1.5);
        DiagnosticEvents.DeckShapeOwnershipRefused(logger, "decks_ownership", "v1", 1.5);
        DiagnosticEvents.DecksUnavailable(logger, Hostile, Hostile, Hostile, 1.5);
        DiagnosticEvents.DeckCreated(logger, true, 1.5);
        DiagnosticEvents.DeckUpdated(logger, 1.5);
        DiagnosticEvents.DeckDeleted(logger, 1.5);
        DiagnosticEvents.DeckEntryChanged(logger, Hostile, Hostile, 1.5);
        DiagnosticEvents.DeckCommanderChanged(logger, "designated", 2, 1.5);
        DiagnosticEvents.DeckConstructionDeadlockRetried(logger, Hostile, Hostile, 1.5);
        DiagnosticEvents.DeckImportPreviewed(logger, Hostile, Hostile, false, 3, 1, 2, 1.5);
        DiagnosticEvents.DeckImportApplied(logger, "apply", "replace_all", 4, 1, 2, 1.5);
        DiagnosticEvents.DeckImportStale(logger, Hostile, "merge_add", Hostile, 1.5);
        DiagnosticEvents.DeckImportIncomplete(logger, "create", Hostile, 5, 1.5);

        Assert.Equal(
            [1800, 1801, 1802, 1803, 1804, 1820, 1821, 1822, 1823, 1824, 1825, 1850, 1851, 1852, 1853],
            logs.Entries.Select(static entry => entry.EventId.Id));
        Assert.All(logs.Entries, static entry =>
        {
            Assert.DoesNotContain("secret", entry.SearchableText, StringComparison.Ordinal);
            Assert.DoesNotContain("Lightning", entry.SearchableText, StringComparison.Ordinal);
        });
        Assert.Contains("outcome=created manifestVersion=unknown", logs.Entries[0].Message, StringComparison.Ordinal);
        Assert.Contains("reason=database_refused objectClass=unknown manifestVersion=unknown", logs.Entries[2].Message, StringComparison.Ordinal);
        Assert.Contains("transport=unknown state=unknown objectClass=unknown", logs.Entries[4].Message, StringComparison.Ordinal);
        Assert.Contains("withImport=True", logs.Entries[5].Message, StringComparison.Ordinal);
        Assert.Contains("change=unknown section=unknown", logs.Entries[8].Message, StringComparison.Ordinal);
        Assert.Contains("change=designated commanderCount=2", logs.Entries[9].Message, StringComparison.Ordinal);
        Assert.Contains("outcome=unknown kind=unknown", logs.Entries[10].Message, StringComparison.Ordinal);
        Assert.Contains(
            "outcome=incomplete mode=unknown source=unknown rowCount=3 errorCount=1 warningCount=2",
            logs.Entries[11].Message,
            StringComparison.Ordinal);
        Assert.Contains("operation=apply mode=replace_all inserted=4 updated=1 deleted=2", logs.Entries[12].Message, StringComparison.Ordinal);
        Assert.Contains("operation=unknown mode=merge_add reason=unknown", logs.Entries[13].Message, StringComparison.Ordinal);
        Assert.Contains("operation=create mode=unknown errorCount=5", logs.Entries[14].Message, StringComparison.Ordinal);
    }
}
