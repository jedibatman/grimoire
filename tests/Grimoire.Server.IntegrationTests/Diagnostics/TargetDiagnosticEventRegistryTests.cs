using System.Reflection;
using Grimoire.Server.Infrastructure.Diagnostics;
using Microsoft.Extensions.Logging;

namespace Grimoire.Server.IntegrationTests.Diagnostics;

/// <summary>
/// The event registry stays collision-free while concurrent lanes add events: every
/// <see cref="LoggerMessageAttribute"/> event id in the server is unique, and every event in
/// the catalog operations block sits in a lane sub-block assigned by task 4.1.
/// </summary>
public sealed class TargetDiagnosticEventRegistryTests
{
    private static readonly IReadOnlyList<(int Id, string Name, string Method)> Events = typeof(TargetDiagnosticEvents).Assembly
        .GetTypes()
        .SelectMany(static type => type.GetMethods(
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly))
        .Select(static method => (Method: method, Attribute: method.GetCustomAttribute<LoggerMessageAttribute>()))
        .Where(static entry => entry.Attribute is not null)
        .Select(static entry => (entry.Attribute!.EventId, entry.Attribute.EventName ?? string.Empty, $"{entry.Method.DeclaringType!.Name}.{entry.Method.Name}"))
        .ToList();

    [Fact]
    public void EveryEventIdAndNameIsUnique()
    {
        Assert.NotEmpty(Events);
        Assert.Empty(Events.GroupBy(static entry => entry.Id).Where(static group => group.Count() > 1).Select(static group => group.Key));
        Assert.Empty(Events.GroupBy(static entry => entry.Name).Where(static group => group.Count() > 1).Select(static group => group.Key));
    }

    [Fact]
    public void CatalogSubBlocksAreDisjointAndInsideTheCatalogOperationsBlock()
    {
        Assert.True(TargetDiagnosticEvents.CatalogOperationsFirstEventId <= TargetDiagnosticEvents.CatalogIngestionFirstEventId);
        Assert.True(TargetDiagnosticEvents.CatalogIngestionLastEventId < TargetDiagnosticEvents.CatalogRecurringFirstEventId);
        Assert.True(TargetDiagnosticEvents.CatalogRecurringLastEventId <= TargetDiagnosticEvents.CatalogOperationsLastEventId);
        Assert.Equal((1550, 1579, 1580, 1599), (
            TargetDiagnosticEvents.CatalogIngestionFirstEventId,
            TargetDiagnosticEvents.CatalogIngestionLastEventId,
            TargetDiagnosticEvents.CatalogRecurringFirstEventId,
            TargetDiagnosticEvents.CatalogRecurringLastEventId));
    }

    [Fact]
    public void EveryCatalogOperationsEventSitsInAnAssignedSubBlock()
    {
        var unassigned = Events
            .Where(static entry =>
                entry.Id is >= TargetDiagnosticEvents.CatalogOperationsFirstEventId and <= TargetDiagnosticEvents.CatalogOperationsLastEventId &&
                entry.Id is not (>= TargetDiagnosticEvents.CatalogIngestionFirstEventId and <= TargetDiagnosticEvents.CatalogIngestionLastEventId) &&
                entry.Id is not (>= TargetDiagnosticEvents.CatalogRecurringFirstEventId and <= TargetDiagnosticEvents.CatalogRecurringLastEventId))
            .Select(static entry => $"{entry.Id} {entry.Method}");

        Assert.Empty(unassigned);
    }

    [Fact]
    public void IngestionEventsAreDeclaredInTheRegistry()
    {
        var ingestion = Events
            .Where(static entry => entry.Id is >= TargetDiagnosticEvents.CatalogIngestionFirstEventId and <= TargetDiagnosticEvents.CatalogIngestionLastEventId)
            .OrderBy(static entry => entry.Id)
            .Select(static entry => (entry.Id, entry.Name))
            .ToList();

        Assert.Equal(
            [
                (1550, "CatalogBulkFileDownloaded"),
                (1551, "CatalogBulkFileReused"),
                (1552, "CatalogImportPathRefused"),
                (1553, "CatalogCardSourceStreamed"),
                (1554, "CatalogSeedRefreshCompleted"),
                (1555, "CatalogSeedRefreshFailed"),
                (1556, "CatalogSymbologyCopyUpdated"),
                (1557, "CatalogImportStarted"),
                (1558, "CatalogImportSkipped"),
                (1559, "CatalogImportNoOp"),
                (1560, "CatalogImportCompleted"),
                (1561, "CatalogImportFailed"),
                (1562, "CatalogWriteLockWaitExpired"),
                (1563, "CatalogImportRefused"),
                (1564, "CatalogWriteLockAcquired"),
                (1565, "CatalogBootstrapFailed")
            ],
            ingestion);
        Assert.All(Events.Where(static entry => entry.Id is >= 1500 and <= 1699), static entry =>
            Assert.StartsWith(nameof(TargetDiagnosticEvents) + ".", entry.Method, StringComparison.Ordinal));
    }
}
