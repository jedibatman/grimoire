namespace Grimoire.Server.Infrastructure.Persistence.TargetDatabase;

/// <summary>
/// The platform database failed the target-database guard, the adopted identity
/// shape, or the credential audit. <see cref="Reason"/> and <see cref="ObjectClass"/>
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
    public const string IdentityUnreadable = "target_identity_unreadable";

    /// <summary>The platform connection reaches a configured legacy database.</summary>
    public const string LegacyDatabase = "target_database_is_legacy";

    /// <summary>Phoenix tables exist and no <c>adopted</c> marker or opt-in allows them.</summary>
    public const string PhoenixMarkers = "target_phoenix_markers_present";

    /// <summary>An adopted table exists without a marker and without the opt-in.</summary>
    public const string AdoptedTablesUnmarked = "target_adopted_tables_unmarked";

    /// <summary>A writing one-shot mode found no marker.</summary>
    public const string MarkerMissing = "target_marker_missing";

    /// <summary>The marker names another server identity or database.</summary>
    public const string MarkerMismatch = "target_marker_mismatch";

    /// <summary>The marker records a manifest version this build cannot verify.</summary>
    public const string MarkerVersionUnsupported = "target_marker_version_unsupported";

    /// <summary>The opt-in value differs from the preflight identity.</summary>
    public const string OptInMismatch = "target_opt_in_mismatch";

    /// <summary>The adoption opt-in was given while a marker exists.</summary>
    public const string OptInMarkerPresent = "target_opt_in_marker_present";

    /// <summary>The adoption opt-in was given but no adopted table exists.</summary>
    public const string OptInNothingToAdopt = "target_opt_in_nothing_to_adopt";

    /// <summary>The re-stamp opt-in was given but no marker exists.</summary>
    public const string RestampMarkerMissing = "target_restamp_marker_missing";

    /// <summary>Another session is connected while an opt-in run holds the lock.</summary>
    public const string DatabaseBusy = "target_database_busy";

    /// <summary>The adopted identity shape is partial or differs from the manifest.</summary>
    public const string IdentityShapeMismatch = "target_identity_shape_mismatch";

    /// <summary>A provisioned credential failed the startup audit.</summary>
    public const string CredentialAuditFailed = "target_credential_audit_failed";
}
