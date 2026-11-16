using Grimoire.Server.Infrastructure.Diagnostics;

namespace Grimoire.Server.Infrastructure.Persistence.LegacyIdentity;

/// <summary>
/// The <c>inspect-legacy-identity</c> run: one repeatable-read, read-only transaction
/// on the dedicated inspection connection, with every statement checked by the
/// read-only command policy. It compares the adopted shape with the manifest, counts
/// the inventory only when the shape matches, writes nothing to any database, and
/// emits exactly one redacted event.
/// </summary>
internal sealed class LegacyIdentityInspectionRunner(
    LegacyIdentityInspectionConnectionProvider connectionProvider,
    ILogger<LegacyIdentityInspectionRunner> logger)
{
    public async Task<LegacyIdentityInspectionResult> RunAsync(CancellationToken cancellationToken)
    {
        var dataSource = connectionProvider.GetRequiredDataSource();

        LegacyIdentityShapeComparison comparison;
        LegacyIdentityInventory? inventory = null;

        await using (var session = await ReadOnlyTransactionSession.BeginAsync(
            dataSource,
            cancellationToken))
        {
            comparison = await LegacyIdentityShape.CompareAsync(session.Reader, cancellationToken);

            if (comparison.Matches)
            {
                inventory = await LegacyIdentityInventory.ReadAsync(
                    session.Reader,
                    cancellationToken);
            }
        }

        TargetDiagnosticEvents.LegacyIdentityInspected(
            logger,
            comparison,
            inventory,
            connectionProvider.ConnectionIdentityHash);

        return new LegacyIdentityInspectionResult(comparison, inventory);
    }
}

/// <summary>
/// The inspection outcome: the manifest comparison and, when the shape matches, the
/// aggregate inventory.
/// </summary>
public sealed record LegacyIdentityInspectionResult(
    LegacyIdentityShapeComparison Comparison,
    LegacyIdentityInventory? Inventory);
