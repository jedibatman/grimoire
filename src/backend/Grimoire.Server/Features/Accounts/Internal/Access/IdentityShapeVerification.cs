using System.Data;
using Grimoire.Server.Features.Accounts.Internal.Persistence;
using Grimoire.Server.Infrastructure.Diagnostics;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.Infrastructure.Persistence.Database;
using Npgsql;

namespace Grimoire.Server.Features.Accounts.Internal.Access;

/// <summary>
/// The read-only identity check a writing one-shot mode runs before it writes
/// <c>public.users</c>, as web readiness does: in a read-only transaction, the marker must
/// record the current identity manifest version and the identity shape must match it
/// exactly. A refusal is logged under the mode's route and thrown as
/// <see cref="DatabaseRefusedException"/>; nothing is written either way.
/// </summary>
internal static class IdentityShapeVerification
{
    private const string ManifestVersionSql =
        $"SELECT manifest_version FROM grimoire_platform.{DatabaseMarker.TableName}";

    public static async Task VerifyAsync(
        PlatformConnection platform,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(platform);
        ArgumentNullException.ThrowIfNull(logger);

        try
        {
            await VerifyIdentityShapeAsync(platform.ConnectionString, cancellationToken);
        }
        catch (DatabaseRefusedException refusal)
        {
            DiagnosticEvents.DatabaseRefused(
                logger,
                DiagnosticEvents.RouteFor(platform.Mode),
                refusal.Reason,
                refusal.ObjectClass);
            throw;
        }
    }

    private static async Task VerifyIdentityShapeAsync(string connectionString, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);

        await using (var transaction = await connection.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken))
        {
            await using (var readOnly = new NpgsqlCommand("SET TRANSACTION READ ONLY", connection, transaction))
            {
                await readOnly.ExecuteNonQueryAsync(cancellationToken);
            }

            var reader = new ReadOnlyStatementExecutor(connection, transaction);
            var manifestVersion = await reader.QuerySingleAsync(
                ManifestVersionSql,
                static row => row.GetString(0),
                cancellationToken);
            if (!string.Equals(manifestVersion, IdentityShape.ManifestVersion, StringComparison.Ordinal))
            {
                throw new DatabaseRefusedException(DatabaseRefusalReasons.MarkerVersionUnsupported, "marker");
            }

            var shape = await IdentityShape.CompareAsync(reader, cancellationToken);
            if (!shape.Matches)
            {
                throw new DatabaseRefusedException(
                    DatabaseRefusalReasons.IdentityShapeMismatch,
                    shape.MismatchedObjectClass ?? "unknown");
            }

            await transaction.RollbackAsync(cancellationToken);
        }

        // The type cache is per connection string; citext must be known before EF reads users.
        await connection.ReloadTypesAsync(cancellationToken);
    }
}
