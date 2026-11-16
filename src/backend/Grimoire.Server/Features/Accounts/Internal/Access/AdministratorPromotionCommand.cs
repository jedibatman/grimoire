using System.Data;
using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.Infrastructure.Diagnostics;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.Infrastructure.Persistence.LegacyIdentity;
using Grimoire.Server.Infrastructure.Persistence.TargetDatabase;
using Npgsql;

namespace Grimoire.Server.Features.Accounts.Internal.Access;

/// <summary>
/// The <c>promote-admin</c> one-shot mode (design Decision 17). It runs only after
/// <see cref="TargetOneShotGuard"/> has refused a missing or mismatched marker and
/// opened the write gate. Before writing <c>public.users</c> it verifies, in a read-only
/// transaction, that the marker records the current manifest version and the adopted
/// shape matches it exactly, as web readiness does; a refusal writes nothing.
/// </summary>
internal sealed class AdministratorPromotionCommand(
    IAccountAccessService access,
    ITargetReadinessGate gate,
    TargetPlatformConnection platform,
    ILogger<AdministratorPromotionCommand> logger) : IAdministratorPromotionCommand
{
    private const string ManifestVersionSql =
        $"SELECT manifest_version FROM grimoire_platform.{TargetDatabaseMarker.TableName}";

    public async Task<AdministratorPromotionResult> RunAsync(string email, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(email);

        if (platform.Mode != TargetRuntimeMode.PromoteAdmin || !gate.IsOpen)
        {
            throw new InvalidOperationException(
                "promote-admin runs only in its own mode, after the target-database guard opens the write gate.");
        }

        try
        {
            await VerifyAdoptedShapeAsync(cancellationToken);
        }
        catch (TargetDatabaseRefusedException refusal)
        {
            TargetDiagnosticEvents.TargetDatabaseRefused(
                logger,
                TargetDiagnosticEvents.RouteFor(platform.Mode),
                refusal.Reason,
                refusal.ObjectClass);
            throw;
        }

        return await access.PromoteAdministratorAsync(email, cancellationToken);
    }

    private async Task VerifyAdoptedShapeAsync(CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(platform.ConnectionString);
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
            if (!string.Equals(manifestVersion, LegacyIdentityShape.ManifestVersion, StringComparison.Ordinal))
            {
                throw new TargetDatabaseRefusedException(TargetDatabaseRefusalReasons.MarkerVersionUnsupported, "marker");
            }

            var shape = await LegacyIdentityShape.CompareAsync(reader, cancellationToken);
            if (!shape.Matches)
            {
                throw new TargetDatabaseRefusedException(
                    TargetDatabaseRefusalReasons.IdentityShapeMismatch,
                    shape.MismatchedObjectClass ?? "unknown");
            }

            await transaction.RollbackAsync(cancellationToken);
        }

        // The type cache is per connection string; citext must be known before EF reads users.
        await connection.ReloadTypesAsync(cancellationToken);
    }
}
