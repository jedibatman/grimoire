using System.Diagnostics;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Decks.Contracts;
using Grimoire.Server.Infrastructure.Diagnostics;
using Grimoire.Server.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Grimoire.Server.Features.Decks.Internal.Persistence;

/// <summary>
/// One deck availability observation. Every member is a fixed token; none carries deck data,
/// a manifest value read from the database, or a connection string.
/// </summary>
/// <param name="State">The deck state.</param>
/// <param name="Reason">The fixed reason token behind <paramref name="State"/>.</param>
/// <param name="ObjectClass">
/// What failed, for an unavailable state: <c>decks_shape</c>, <c>catalog_shape</c>,
/// <c>database_marker</c>, or <c>probe</c>; <c>none</c> when available.
/// </param>
internal sealed record DecksAvailability(DecksState State, string Reason, string ObjectClass)
{
    public bool IsAvailable => State == DecksState.Available;
}

/// <summary>
/// The feature-local deck gate every deck browser operation and published deck contract
/// consults before it touches a deck table. Decks is available only when the readiness gate
/// is open (the database marker matched this server and database), the <c>decks</c> shape
/// row names the deck manifest version, and the <c>catalog</c> shape row names the catalog
/// manifest version this build expects. It reads only <c>grimoire_platform.shape_versions</c>,
/// with no cache, and it is not an input to the application readiness gate. Catalog import
/// readiness is not consulted.
/// </summary>
internal interface IDecksAvailabilityGate
{
    /// <summary>
    /// Observes the deck state. When it is unavailable, emits the deck-unavailable event for
    /// <paramref name="transport"/> (<see cref="DiagnosticEvents.DecksBrowserTransport"/> or
    /// <see cref="DiagnosticEvents.DecksContractTransport"/>).
    /// </summary>
    Task<DecksAvailability> CheckAsync(string transport, CancellationToken cancellationToken);
}

internal sealed class DecksAvailabilityGate(
    IDbContextFactory<PlatformDbContext> platformContexts,
    IReadinessGate gate,
    ILogger<DecksAvailabilityGate> logger) : IDecksAvailabilityGate
{
    public const string AvailableReason = "decks_available";
    public const string ShapeAbsentReason = "decks_shape_absent";
    public const string ShapeIncompatibleReason = "decks_shape_incompatible";
    public const string CatalogShapeIncompatibleReason = "decks_catalog_shape_incompatible";
    public const string MarkerUnverifiedReason = "decks_marker_unverified";
    public const string ProbeFailedReason = "decks_probe_failed";

    public const string NoObjectClass = "none";
    public const string DecksShapeObjectClass = "decks_shape";
    public const string CatalogShapeObjectClass = "catalog_shape";
    public const string MarkerObjectClass = "database_marker";
    public const string ProbeObjectClass = "probe";

    public async Task<DecksAvailability> CheckAsync(string transport, CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        var availability = await ObserveAsync(cancellationToken);
        if (!availability.IsAvailable)
        {
            DiagnosticEvents.DecksUnavailable(
                logger,
                transport,
                DecksStateTokens.ToToken(availability.State),
                availability.ObjectClass,
                stopwatch.Elapsed.TotalMilliseconds);
        }

        return availability;
    }

    private async Task<DecksAvailability> ObserveAsync(CancellationToken cancellationToken)
    {
        IReadOnlyDictionary<string, string> versions;
        try
        {
            versions = await ReadShapeVersionsAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return new DecksAvailability(DecksState.Incompatible, ProbeFailedReason, ProbeObjectClass);
        }

        if (!versions.TryGetValue(DeckShape.ShapeName, out var decks))
        {
            return new DecksAvailability(DecksState.Absent, ShapeAbsentReason, DecksShapeObjectClass);
        }

        if (!string.Equals(decks, DeckShape.ManifestVersion, StringComparison.Ordinal))
        {
            return new DecksAvailability(DecksState.Incompatible, ShapeIncompatibleReason, DecksShapeObjectClass);
        }

        if (!versions.TryGetValue(CatalogShapeVersion.ShapeName, out var catalog) ||
            !string.Equals(catalog, CatalogShapeVersion.ManifestVersion, StringComparison.Ordinal))
        {
            return new DecksAvailability(DecksState.Incompatible, CatalogShapeIncompatibleReason, CatalogShapeObjectClass);
        }

        return gate.IsOpen
            ? new DecksAvailability(DecksState.Available, AvailableReason, NoObjectClass)
            : new DecksAvailability(DecksState.Incompatible, MarkerUnverifiedReason, MarkerObjectClass);
    }

    /// <summary>
    /// The versions the <c>decks</c> and <c>catalog</c> rows name; empty when there is no
    /// shape-version table yet (platform migrations have not created it).
    /// </summary>
    private async Task<IReadOnlyDictionary<string, string>> ReadShapeVersionsAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var context = await platformContexts.CreateDbContextAsync(cancellationToken);
            return await context.ShapeVersions
                .AsNoTracking()
                .Where(version =>
                    version.Shape == DeckShape.ShapeName ||
                    version.Shape == CatalogShapeVersion.ShapeName)
                .ToDictionaryAsync(
                    static version => version.Shape,
                    static version => version.ManifestVersion,
                    StringComparer.Ordinal,
                    cancellationToken);
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.UndefinedTable)
        {
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }
    }
}
