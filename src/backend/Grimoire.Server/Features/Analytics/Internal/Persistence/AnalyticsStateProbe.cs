using Grimoire.Server.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Grimoire.Server.Features.Analytics.Internal.Persistence;

/// <summary>
/// Derives the analytics state from the database alone, with no cache: the
/// <c>analytics</c> shape row must name v1 and the readiness gate must be open (the marker
/// matched this server and database). It reads only the <c>analytics</c> row of
/// <c>grimoire_platform.shape_versions</c> and logs nothing; each consumer logs its own
/// unavailable outcome.
/// </summary>
internal sealed class AnalyticsStateProbe(
    IDbContextFactory<PlatformDbContext> platformContexts,
    IReadinessGate gate) : IAnalyticsStateProbe
{
    public async Task<AnalyticsStateResult> ObserveAsync(CancellationToken cancellationToken)
    {
        string? version;
        try
        {
            version = await ReadShapeVersionAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return new AnalyticsStateResult(AnalyticsState.Incompatible, AnalyticsStateReasons.ProbeFailed);
        }

        if (version is null)
        {
            return new AnalyticsStateResult(AnalyticsState.Absent, AnalyticsStateReasons.ShapeAbsent);
        }

        if (!string.Equals(version, AnalyticsShape.ManifestVersion, StringComparison.Ordinal))
        {
            return new AnalyticsStateResult(AnalyticsState.Incompatible, AnalyticsStateReasons.ShapeIncompatible);
        }

        return gate.IsOpen
            ? new AnalyticsStateResult(AnalyticsState.Available, AnalyticsStateReasons.Available)
            : new AnalyticsStateResult(AnalyticsState.Incompatible, AnalyticsStateReasons.MarkerUnverified);
    }

    /// <summary>
    /// The version the <c>analytics</c> row names; null when there is no row, or no
    /// shape-version table yet (platform migrations have not created it).
    /// </summary>
    private async Task<string?> ReadShapeVersionAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var context = await platformContexts.CreateDbContextAsync(cancellationToken);
            return await context.ShapeVersions
                .AsNoTracking()
                .Where(static version => version.Shape == AnalyticsShape.ShapeName)
                .Select(static version => version.ManifestVersion)
                .SingleOrDefaultAsync(cancellationToken);
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.UndefinedTable)
        {
            return null;
        }
    }
}
