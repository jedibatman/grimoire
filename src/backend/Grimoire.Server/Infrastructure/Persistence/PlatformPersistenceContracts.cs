using Grimoire.Server.Infrastructure.Persistence.TargetDatabase;
using Npgsql;

namespace Grimoire.Server.Infrastructure.Persistence;

/// <summary>
/// Runs <c>migrate</c>: the target-database guard, platform migrations, every
/// <see cref="ITargetMigrationStep"/> in order, the web-role grants, and the
/// post-grant fact check, all under one session advisory lock.
/// </summary>
public interface IPlatformMigrationRunner
{
    Task RunAsync(TargetMigrationArguments arguments, CancellationToken cancellationToken);
}

public interface IPlatformReadinessProbe
{
    Task<PlatformReadinessResult> CheckAsync(CancellationToken cancellationToken);
}

public sealed record PlatformReadinessResult(bool IsReady, string? Reason)
{
    public const string DatabaseUnreachableReason = "target_database_unreachable";
    public const string MigrationsOutOfDateReason = "target_migrations_out_of_date";
    public const string ProbeFailedReason = "target_readiness_probe_failed";
    public const string DatabaseRefusedReason = "target_database_refused";

    public static PlatformReadinessResult Ready { get; } = new(true, null);
}

/// <summary>
/// The process's readiness gate. It starts closed. In <c>web</c> it opens once the
/// target-database guard, the adopted-shape check, and every
/// <see cref="ITargetReadinessCheck"/> pass; in a one-shot mode that runs the guard it
/// opens once the guard passes. While it is closed the gate-aware read-only command
/// interceptor refuses every write, and <c>web</c> skips authentication.
/// </summary>
public interface ITargetReadinessGate
{
    bool IsOpen { get; }

    /// <summary>Completes when the gate opens; background work starts after it.</summary>
    Task WhenOpenAsync(CancellationToken cancellationToken);
}

/// <summary>
/// A <c>migrate</c> step a feature contributes. Steps run in <see cref="Order"/> after
/// the guard and platform migrations and before the grants. A step's raw SQL runs on
/// <see cref="TargetMigrationRun.LockConnection"/>; its EF contexts open their own
/// connections, because EF Core refuses to migrate inside a user transaction.
/// </summary>
public interface ITargetMigrationStep
{
    /// <summary>One of the <see cref="TargetMigrationStepOrder"/> positions.</summary>
    int Order { get; }

    /// <summary>
    /// Read-only checks that run in step 1, after the guard and before platform
    /// migrations, Data Protection key creation, or any step's DDL, so a run this step
    /// would refuse refuses before anything changes. It must not write.
    /// </summary>
    Task PreflightAsync(TargetMigrationRun run, CancellationToken cancellationToken);

    Task RunAsync(TargetMigrationRun run, CancellationToken cancellationToken);

    /// <summary>
    /// Statements that grant the web role what this step's objects need. They run, in
    /// step order, inside the grant transaction after the platform grants.
    /// </summary>
    /// <param name="quotedWebRole">The validated web role as a quoted identifier.</param>
    IReadOnlyList<string> GrantStatements(string quotedWebRole);

    /// <summary>Facts the post-grant check asserts about the web role.</summary>
    IReadOnlyList<TargetPrivilegeFact> PrivilegeFacts { get; }
}

/// <summary>
/// The fixed <c>migrate</c> positions after the guard (step 1) and platform migrations
/// (step 2), and before the grants (step 7) and fact check (step 8).
/// </summary>
public static class TargetMigrationStepOrder
{
    /// <summary>Step 3: create the adopted identity shape, or verify it, and stamp the marker.</summary>
    public const int IdentityShape = 300;

    /// <summary>Step 4: the <c>grimoire_identity</c> EF Core migrations.</summary>
    public const int IdentityMigrations = 400;

    /// <summary>Step 5: provision missing credentials.</summary>
    public const int Credentials = 500;

    /// <summary>
    /// Step 6: reconcile the checked-in client manifest. The provider's client store
    /// arrives with the OpenIddict provider, which contributes the step at this position.
    /// </summary>
    public const int Clients = 600;

    /// <summary>
    /// The <c>grimoire_operations</c> EF Core migrations: the job record and the
    /// Quartz.NET store. They run before the catalog shape step, which references
    /// <c>grimoire_operations.jobs</c>.
    /// </summary>
    public const int OperationsMigrations = 650;

    /// <summary>
    /// Create, upgrade, or verify the target-owned catalog shape (manifest v3) and stamp
    /// its <c>target_shape_versions</c> row. It runs after the Operations migrations,
    /// because the catalog's target job links reference <c>grimoire_operations.jobs</c>.
    /// </summary>
    public const int CatalogShape = 700;

    /// <summary>
    /// Create or verify the target-owned collection shape (manifest v1, <c>public.cards</c>)
    /// and stamp its <c>target_shape_versions</c> row. It runs after the catalog shape step,
    /// because <c>cards</c> references <c>catalog_prints</c>.
    /// </summary>
    public const int CollectionShape = 750;
}

/// <summary>
/// One post-grant assertion. <see cref="ViolationSql"/> is a boolean SQL expression that
/// is true when the web role violates the fact; it may reference the web role name
/// as the text parameter <c>@role</c>. <see cref="Violation"/> is a fixed phrase naming
/// the object class, never a value.
/// </summary>
public sealed record TargetPrivilegeFact(string Violation, string ViolationSql)
{
    /// <summary>
    /// A violation expression for "the web role holds a forbidden privilege on
    /// <paramref name="table"/>", at table level or on any single column. Both
    /// <c>has_table_privilege</c> and <c>has_any_column_privilege</c> report effective
    /// privileges, so a grant reaching the role through PUBLIC or an inherited role
    /// membership counts the same as a direct one. Callers forbid <c>TRIGGER</c> and
    /// <c>REFERENCES</c> too: a trigger attaches behavior to the table's writes, and a
    /// referencing constraint can block them.
    /// </summary>
    /// <param name="table">The schema-qualified table name.</param>
    /// <param name="tablePrivileges">The comma-separated table privileges, for example <c>INSERT,UPDATE,DELETE,TRUNCATE</c>.</param>
    /// <param name="columnPrivileges">The comma-separated column privileges, a subset of <c>INSERT,UPDATE,REFERENCES</c>.</param>
    public static string CanWrite(string table, string tablePrivileges, string columnPrivileges)
    {
        return $"(has_table_privilege(@role, '{table}', '{tablePrivileges}') " +
            $"OR has_any_column_privilege(@role, '{table}', '{columnPrivileges}'))";
    }
}

/// <summary>
/// A table a feature adopts in place in <c>public</c>. The guard refuses an unmarked
/// database that already has one, and the fact check forbids the web role every
/// <c>public</c> table no feature lists here.
/// </summary>
public sealed record TargetAdoptedTable(string Schema, string Name)
{
    public string QualifiedName => $"{Schema}.{Name}";
}

/// <summary>
/// The target-database connection the platform context, the Accounts context, and the
/// Data Protection key repository bind to in this runtime mode:
/// <c>ConnectionStrings:PlatformMigrations</c> (the migration role) in <c>migrate</c>,
/// and <c>ConnectionStrings:Platform</c> (the web role) in every other mode that opens
/// the target database. It is never a legacy connection.
/// </summary>
public sealed record TargetPlatformConnection(
    TargetRuntimeMode Mode,
    string ConnectionName,
    string ConnectionString);

/// <summary>The outcome of one <see cref="ITargetReadinessCheck"/>.</summary>
public enum TargetReadinessState
{
    Open,
    Pending,
    Refused
}

/// <param name="State">Whether this check lets the gate open.</param>
/// <param name="Reason">A fixed reason token for a pending or refused result.</param>
/// <param name="ObjectClass">A fixed object-class token for a refused result.</param>
public sealed record TargetReadinessCheckResult(
    TargetReadinessState State,
    string? Reason,
    string? ObjectClass)
{
    public static TargetReadinessCheckResult Open { get; } =
        new(TargetReadinessState.Open, null, null);

    public static TargetReadinessCheckResult Pending(string reason) =>
        new(TargetReadinessState.Pending, reason, null);

    public static TargetReadinessCheckResult Refused(string reason, string objectClass) =>
        new(TargetReadinessState.Refused, reason, objectClass);
}

/// <summary>
/// The open web-role connection and transaction a readiness pass runs in. The
/// transaction holds the shared <c>migrate</c> advisory lock, so no migration runs
/// while a check reads, and it is never committed.
/// </summary>
public sealed record TargetReadinessCheckContext(
    NpgsqlConnection Connection,
    NpgsqlTransaction Transaction,
    TargetDatabaseMarkerState Marker);

/// <summary>
/// A feature check the web readiness gate runs after the guard and the platform
/// migration check pass. A <c>42501</c> or <c>42P01</c> it lets escape counts as pending.
/// </summary>
public interface ITargetReadinessCheck
{
    int Order { get; }

    Task<TargetReadinessCheckResult> CheckAsync(
        TargetReadinessCheckContext context,
        CancellationToken cancellationToken);
}
