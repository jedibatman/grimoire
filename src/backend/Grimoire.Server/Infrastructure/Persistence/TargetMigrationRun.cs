using Grimoire.Server.Infrastructure.Persistence.TargetDatabase;
using Npgsql;

namespace Grimoire.Server.Infrastructure.Persistence;

/// <summary>What the guard allowed this <c>migrate</c> run to do with the marker.</summary>
public enum TargetMigrationIntent
{
    /// <summary>A marker matches this database; the adopted shape is only verified.</summary>
    Verify,

    /// <summary>No marker and no adopted table: create the shape and stamp <c>created</c>.</summary>
    Create,

    /// <summary>The adoption opt-in: verify existing tables and stamp <c>adopted</c>.</summary>
    Adopt,

    /// <summary>The re-stamp opt-in: verify, then record the new identity.</summary>
    Restamp
}

/// <summary>
/// The state one <c>migrate</c> run shares with its <see cref="ITargetMigrationStep"/>s:
/// the dedicated lock connection, which stays open for the whole run and holds the
/// session advisory lock, and what the guard decided about the marker.
/// </summary>
public sealed class TargetMigrationRun
{
    internal TargetMigrationRun(
        NpgsqlConnection lockConnection,
        TargetDatabaseIdentity identity,
        TargetDatabaseMarkerState? marker,
        TargetMigrationIntent intent)
    {
        LockConnection = lockConnection;
        Identity = identity;
        Marker = marker;
        Intent = intent;
    }

    /// <summary>The non-pooled migration-role connection that holds the run's lock.</summary>
    public NpgsqlConnection LockConnection { get; }

    public TargetDatabaseIdentity Identity { get; }

    /// <summary>The marker as the guard read it, or <c>null</c> when none existed.</summary>
    public TargetDatabaseMarkerState? Marker { get; }

    public TargetMigrationIntent Intent { get; }

    internal bool MarkerStamped { get; private set; }

    /// <summary>
    /// Writes the marker this run's intent calls for inside <paramref name="transaction"/>
    /// on <see cref="LockConnection"/>, so a shape step can create or verify the adopted
    /// tables and stamp in one transaction. A <see cref="TargetMigrationIntent.Verify"/>
    /// run writes nothing.
    /// </summary>
    public async Task StampMarkerAsync(
        NpgsqlTransaction transaction,
        string manifestVersion,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        ArgumentException.ThrowIfNullOrWhiteSpace(manifestVersion);

        if (!ReferenceEquals(transaction.Connection, LockConnection))
        {
            throw new InvalidOperationException("The marker is stamped only on the lock connection.");
        }

        if (MarkerStamped)
        {
            throw new InvalidOperationException("The marker was already stamped in this run.");
        }

        switch (Intent)
        {
            case TargetMigrationIntent.Create:
                await TargetDatabaseMarkerStore.InsertAsync(
                    LockConnection,
                    transaction,
                    TargetMarkerOrigin.Created,
                    Identity,
                    manifestVersion,
                    cancellationToken);
                break;
            case TargetMigrationIntent.Adopt:
                await TargetDatabaseMarkerStore.InsertAsync(
                    LockConnection,
                    transaction,
                    TargetMarkerOrigin.Adopted,
                    Identity,
                    manifestVersion,
                    cancellationToken);
                break;
            case TargetMigrationIntent.Restamp:
                await TargetDatabaseMarkerStore.RestampAsync(
                    LockConnection,
                    transaction,
                    Identity,
                    manifestVersion,
                    cancellationToken);
                break;
            case TargetMigrationIntent.Verify:
                break;
            default:
                throw new InvalidOperationException("Unknown migration intent.");
        }

        MarkerStamped = true;
    }
}
