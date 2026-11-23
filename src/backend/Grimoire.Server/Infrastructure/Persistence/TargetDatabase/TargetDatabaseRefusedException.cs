namespace Grimoire.Server.Infrastructure.Persistence.TargetDatabase;

/// <summary>
/// The platform database failed the database guard, the identity shape, or the
/// credential audit. <see cref="Reason"/> and <see cref="ObjectClass"/>
/// are fixed tokens; the message never names a host, database, role, or value.
/// </summary>
public sealed class TargetDatabaseRefusedException(string reason, string objectClass) :
    InvalidOperationException("The target refused the platform database.")
{
    public string Reason { get; } = reason;

    public string ObjectClass { get; } = objectClass;
}

/// <summary>The fixed refusal reasons.</summary>
public static class TargetDatabaseRefusalReasons
{
    /// <summary>The platform role cannot execute <c>pg_control_system()</c>.</summary>
    public const string IdentityUnreadable = "identity_unreadable";

    /// <summary>A writing one-shot mode found no marker.</summary>
    public const string MarkerMissing = "marker_missing";

    /// <summary>The marker names another server identity or database.</summary>
    public const string MarkerMismatch = "marker_mismatch";

    /// <summary>The marker records a manifest version this build cannot verify.</summary>
    public const string MarkerVersionUnsupported = "marker_version_unsupported";

    /// <summary>The <c>public</c> schema has a relation and the database has no marker.</summary>
    public const string UnmarkedPublicSchema = "unmarked_public_schema";

    /// <summary>The re-stamp run was given but no marker exists.</summary>
    public const string RestampMarkerMissing = "restamp_marker_missing";

    /// <summary>The re-stamp value differs from the preflight identity.</summary>
    public const string RestampIdentityMismatch = "restamp_identity_mismatch";

    /// <summary>Another session is connected while a re-stamp run holds the lock.</summary>
    public const string DatabaseBusy = "database_busy";

    /// <summary>The identity shape is partial or differs from the manifest.</summary>
    public const string IdentityShapeMismatch = "identity_shape_mismatch";

    /// <summary>A provisioned credential failed the startup audit.</summary>
    public const string CredentialAuditFailed = "credential_audit_failed";

    /// <summary><c>migrate</c> connected as a superuser.</summary>
    public const string MigrationRoleSuperuser = "migration_role_superuser";
}
