using Grimoire.Server.Features.Catalog.Contracts;
using Npgsql;

namespace Grimoire.Server.Features.Catalog.Internal.Persistence;

/// <summary>
/// Classifies legacy catalog read failures that mean the catalog is unavailable rather
/// than broken. A privilege lost after inspection surfaces as PostgreSQL
/// <c>42501</c> (insufficient_privilege) mid-read; readers turn it into the
/// catalog-unavailable outcome (<c>503</c>), never an unhandled error (<c>500</c>).
/// </summary>
internal static class CatalogReadFailures
{
    public const string PrivilegeDeniedReason = "legacy_catalog_privilege_denied";
    public const string PrivilegeObjectClass = "privilege";

    /// <summary>
    /// True when <paramref name="exception"/> or any exception it wraps is a PostgreSQL
    /// insufficient-privilege error.
    /// </summary>
    public static bool IsPrivilegeDenied(Exception? exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is PostgresException { SqlState: PostgresErrorCodes.InsufficientPrivilege })
            {
                return true;
            }

            if (current is AggregateException aggregate &&
                aggregate.InnerExceptions.Any(IsPrivilegeDenied))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// The unavailable state reported for a read refused with <c>42501</c>, keeping the
    /// manifest and connection identity of the observation the read started from.
    /// </summary>
    public static CatalogStateResult PrivilegeDenied(CatalogStateResult observed)
    {
        ArgumentNullException.ThrowIfNull(observed);

        return observed with
        {
            State = CatalogState.Incompatible,
            Reason = PrivilegeDeniedReason,
            ObjectClass = PrivilegeObjectClass
        };
    }
}
