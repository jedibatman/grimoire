using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;

namespace Grimoire.Server.Features.Collection.Internal.Persistence;

/// <summary>
/// The per-owner mutation lock (migrate-collection design Decision 5): a transaction-scoped
/// advisory lock on the two-integer key (<see cref="Namespace"/>, <c>hashtext(owner)</c>), so
/// every create, update, and delete of one owner serializes. A hash collision only
/// serializes two owners. The two-integer key space never collides with the catalog write
/// lock's single 64-bit key.
/// </summary>
internal static class CollectionLocks
{
    /// <summary>The fixed first key, the ASCII bytes of <c>Coll</c>.</summary>
    public const int Namespace = 0x436F6C6C;

    public const string OwnerLockSql =
        "SELECT pg_catalog.pg_advisory_xact_lock(@namespace, pg_catalog.hashtext(@owner::text))";

    /// <summary>Takes the owner lock on <paramref name="context"/>'s open transaction.</summary>
    public static Task AcquireOwnerAsync(CollectionDbContext context, Guid ownerId, CancellationToken cancellationToken)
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
                CollectionSql.Owner(ownerId)
            ],
            cancellationToken);
    }
}

/// <summary>
/// The places the failure-injection suite (migrate-collection design Decisions 5, 10, and
/// 13) can stop, fail, or hold a collection mutation. Production uses
/// <see cref="NoCollectionFaults"/>, which does nothing.
/// </summary>
internal enum CollectionFaultPoint
{
    /// <summary>The owner lock is held; nothing else has been read.</summary>
    AfterOwnerLock,

    /// <summary>The referenced print (if any) is resolved and key-share locked; no collection row is locked.</summary>
    AfterPrintResolved,

    /// <summary>The addressed copy and its group are locked and re-verified (update and delete).</summary>
    AfterRowsLocked,

    /// <summary>The kept copies were rewritten (update).</summary>
    AfterUpdate,

    /// <summary>The surplus copies were deleted (update and delete).</summary>
    AfterDelete,

    /// <summary>New copies were inserted (create and update).</summary>
    AfterInsert,

    /// <summary>Every write ran; the transaction has not committed.</summary>
    BeforeCommit
}

/// <summary>The test-only seam, called at each <see cref="CollectionFaultPoint"/> of each attempt.</summary>
internal interface ICollectionFaults
{
    ValueTask AtAsync(CollectionFaultPoint point, int attempt, CancellationToken cancellationToken);
}

internal sealed class NoCollectionFaults : ICollectionFaults
{
    public static NoCollectionFaults Instance { get; } = new();

    public ValueTask AtAsync(CollectionFaultPoint point, int attempt, CancellationToken cancellationToken) =>
        ValueTask.CompletedTask;
}
