using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;

namespace Grimoire.Server.Features.Analytics.Internal.Persistence;

/// <summary>
/// The per-owner capture lock: a transaction-scoped advisory lock on the two-integer key
/// (<see cref="Namespace"/>, <c>hashtext(owner)</c>), so every capture of one owner
/// serializes while captures of different owners do not wait on each other. A hash
/// collision only serializes two owners. Its namespace differs from the collection owner
/// lock's, so a capture never waits on a collection mutation, and the two-integer key space
/// never collides with a single 64-bit advisory key.
/// </summary>
internal static class AnalyticsLocks
{
    /// <summary>The fixed first key, the ASCII bytes of <c>Anly</c>.</summary>
    public const int Namespace = 0x416E6C79;

    public const string OwnerLockSql =
        "SELECT pg_catalog.pg_advisory_xact_lock(@namespace, pg_catalog.hashtext(@owner::text))";

    /// <summary>Takes the owner lock on <paramref name="context"/>'s open transaction.</summary>
    public static Task AcquireOwnerAsync(AnalyticsDbContext context, Guid ownerId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("The owner lock is transaction-scoped and needs an open transaction.");
        }

        return context.Database.ExecuteSqlRawAsync(
            OwnerLockSql,
            [
                new NpgsqlParameter("namespace", NpgsqlDbType.Integer) { Value = Namespace },
                new NpgsqlParameter("owner", NpgsqlDbType.Uuid) { Value = ownerId }
            ],
            cancellationToken);
    }
}
