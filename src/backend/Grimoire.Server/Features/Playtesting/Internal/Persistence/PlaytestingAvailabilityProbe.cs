using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Grimoire.Server.Features.Playtesting.Internal.Persistence;

/// <summary>
/// Derives the three shape states from the database alone, with no cache, so every call
/// reflects the database at that moment. It reads only the <c>rules</c>, <c>decks</c>, and
/// <c>catalog</c> rows of <c>grimoire_platform.shape_versions</c> and the readiness gate, and
/// logs nothing; each consumer logs its own unavailable outcome.
/// <list type="bullet">
/// <item>An unverified marker (the readiness gate is closed), a missing row, or no
/// shape-version table yet is <see cref="PlaytestingState.Absent"/>.</item>
/// <item>A row naming another version is <see cref="PlaytestingState.Incompatible"/>.</item>
/// <item>A read that fails is <see cref="PlaytestingState.Incompatible"/> for all three, so
/// nothing is read or written; only the caller's cancellation escapes.</item>
/// </list>
/// </summary>
internal sealed class PlaytestingAvailabilityProbe(
    IDbContextFactory<PlatformDbContext> platformContexts,
    IReadinessGate gate) : IPlaytestingAvailabilityProbe
{
    /// <summary>The <c>decks</c> shape-version key and the version the decks feature stamps.</summary>
    public const string DecksShapeName = "decks";

    public const string DecksManifestVersion = "v1";

    public async Task<PlaytestingAvailability> ProbeAsync(CancellationToken cancellationToken)
    {
        if (!gate.IsOpen)
        {
            return new PlaytestingAvailability(PlaytestingState.Absent, PlaytestingState.Absent, PlaytestingState.Absent);
        }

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
            return new PlaytestingAvailability(
                PlaytestingState.Incompatible,
                PlaytestingState.Incompatible,
                PlaytestingState.Incompatible);
        }

        return new PlaytestingAvailability(
            StateOf(versions, RulesShape.ShapeName, RulesShape.ManifestVersion),
            StateOf(versions, DecksShapeName, DecksManifestVersion),
            StateOf(versions, CatalogShapeVersion.ShapeName, CatalogShapeVersion.ManifestVersion));
    }

    private static PlaytestingState StateOf(
        IReadOnlyDictionary<string, string> versions,
        string shape,
        string expectedVersion)
    {
        if (!versions.TryGetValue(shape, out var version))
        {
            return PlaytestingState.Absent;
        }

        return string.Equals(version, expectedVersion, StringComparison.Ordinal)
            ? PlaytestingState.Available
            : PlaytestingState.Incompatible;
    }

    /// <summary>
    /// The versions the <c>rules</c>, <c>decks</c>, and <c>catalog</c> rows name; empty when
    /// there is no shape-version table yet (platform migrations have not created it).
    /// </summary>
    private async Task<IReadOnlyDictionary<string, string>> ReadShapeVersionsAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var context = await platformContexts.CreateDbContextAsync(cancellationToken);
            return await context.ShapeVersions
                .AsNoTracking()
                .Where(static version =>
                    version.Shape == RulesShape.ShapeName ||
                    version.Shape == DecksShapeName ||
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
