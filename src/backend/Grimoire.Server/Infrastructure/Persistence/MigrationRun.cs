using Grimoire.Server.Infrastructure.Persistence.Database;
using Npgsql;

namespace Grimoire.Server.Infrastructure.Persistence;

/// <summary>What the guard allowed this <c>migrate</c> run to do with the marker.</summary>
public enum MigrationIntent
{
    /// <summary>A marker matches this database; the identity shape is only verified.</summary>
    Verify,

    /// <summary>No marker and an empty <c>public</c> schema: create the shape and stamp the marker.</summary>
    Create,

    /// <summary>The re-stamp run: verify, then record the new identity.</summary>
    Restamp
}

/// <summary>
/// The state one <c>migrate</c> run shares with its <see cref="IMigrationStep"/>s:
/// the dedicated lock connection, which stays open for the whole run and holds the
/// session advisory lock, and what the guard decided about the marker.
/// </summary>
public sealed class MigrationRun
{
    internal MigrationRun(
        NpgsqlConnection lockConnection,
        DatabaseIdentity identity,
        DatabaseMarkerState? marker,
        MigrationIntent intent)
    {
        LockConnection = lockConnection;
        Identity = identity;
        Marker = marker;
        Intent = intent;
    }

    /// <summary>The non-pooled migration-role connection that holds the run's lock.</summary>
    public NpgsqlConnection LockConnection { get; }

    public DatabaseIdentity Identity { get; }

    /// <summary>The marker as the guard read it, or <c>null</c> when none existed.</summary>
    public DatabaseMarkerState? Marker { get; }

    public MigrationIntent Intent { get; }

    internal bool MarkerStamped { get; private set; }

    /// <summary>
    /// Writes the marker this run's intent calls for inside <paramref name="transaction"/>
    /// on <see cref="LockConnection"/>, so a shape step can create or verify the identity
    /// tables and stamp in one transaction. A <see cref="MigrationIntent.Verify"/>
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
            case MigrationIntent.Create:
                await DatabaseMarkerStore.InsertAsync(
                    LockConnection,
                    transaction,
                    Identity,
                    manifestVersion,
                    cancellationToken);
                break;
            case MigrationIntent.Restamp:
                await DatabaseMarkerStore.RestampAsync(
                    LockConnection,
                    transaction,
                    Identity,
                    manifestVersion,
                    cancellationToken);
                break;
            case MigrationIntent.Verify:
                break;
            default:
                throw new InvalidOperationException("Unknown migration intent.");
        }

        MarkerStamped = true;
    }
}
