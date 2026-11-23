using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.Infrastructure.Persistence.TargetDatabase;
using Npgsql;

namespace Grimoire.Server.Features.Accounts.Internal.Persistence;

/// <summary>
/// The <c>migrate</c> identity step. In one transaction on the lock connection it creates
/// the identity shape on a create run, or verifies it on any other run, compares the
/// result with <see cref="IdentityShape"/>, and stamps the marker the run's intent calls
/// for, so the marker and the identity tables commit together. A partial or mismatched shape, or a marker that
/// records another manifest version, refuses the run with a fixed object class before
/// anything is committed.
/// </summary>
internal sealed class IdentityShapeStep : ITargetMigrationStep
{
    public const string UsersTable = "public.users";
    public const string ExternalIdentitiesTable = "public.external_identities";

    private const string ExistingTablesSql = """
        SELECT count(*)::integer
        FROM pg_catalog.pg_class AS relation
        JOIN pg_catalog.pg_namespace AS namespace ON namespace.oid = relation.relnamespace
        WHERE namespace.nspname = 'public'
          AND relation.relname IN ('users', 'external_identities')
        """;

    public int Order => TargetMigrationStepOrder.IdentityShape;

    /// <summary>
    /// The read-only half of this step, run in step 1 before platform migrations or any
    /// key is created: the marker's manifest version, the table count the intent
    /// expects, and, when both tables exist, the shape comparison. A refused run
    /// therefore changes nothing. <see cref="RunAsync"/> repeats every check inside its
    /// own transaction, which stays the authority.
    /// </summary>
    public async Task PreflightAsync(TargetMigrationRun run, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);

        RequireSupportedMarkerVersion(run);
        var reader = new ReadOnlyStatementExecutor(run.LockConnection, null);
        if (await RequireExpectedTablesAsync(reader, run.Intent, cancellationToken))
        {
            await RequireMatchingShapeAsync(reader, cancellationToken);
        }
    }

    public async Task RunAsync(TargetMigrationRun run, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);

        RequireSupportedMarkerVersion(run);

        await using var transaction = await run.LockConnection.BeginTransactionAsync(cancellationToken);
        var reader = new ReadOnlyStatementExecutor(run.LockConnection, transaction);
        if (!await RequireExpectedTablesAsync(reader, run.Intent, cancellationToken))
        {
            // The guard saw an empty public schema; a relation created since then must not
            // end up under the marker this transaction stamps.
            if (await reader.QuerySingleAsync(
                TargetDatabaseGuard.PublicRelationsSql,
                static row => row.GetBoolean(0),
                cancellationToken))
            {
                throw new TargetDatabaseRefusedException(
                    TargetDatabaseRefusalReasons.UnmarkedPublicSchema,
                    "public_schema");
            }

            await using var create = new NpgsqlCommand(
                IdentityShapeDdl.CreateSql,
                run.LockConnection,
                transaction);
            await create.ExecuteNonQueryAsync(cancellationToken);
        }

        await RequireMatchingShapeAsync(reader, cancellationToken);
        await run.StampMarkerAsync(transaction, IdentityShape.ManifestVersion, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private static void RequireSupportedMarkerVersion(TargetMigrationRun run)
    {
        if (run.Marker is { } marker && marker.ManifestVersion != IdentityShape.ManifestVersion)
        {
            throw new TargetDatabaseRefusedException(
                TargetDatabaseRefusalReasons.MarkerVersionUnsupported,
                "marker");
        }
    }

    /// <summary>
    /// True when both tables exist and the intent expects them; false when neither does
    /// and the run creates them. Anything else refuses.
    /// </summary>
    private static async Task<bool> RequireExpectedTablesAsync(
        ReadOnlyStatementExecutor reader,
        TargetMigrationIntent intent,
        CancellationToken cancellationToken)
    {
        var existing = await reader.QuerySingleAsync(
            ExistingTablesSql,
            static row => row.GetInt32(0),
            cancellationToken);

        return existing switch
        {
            0 when intent == TargetMigrationIntent.Create => false,
            2 when intent != TargetMigrationIntent.Create => true,
            // One table without the other, tables a marker says exist but do not, or
            // tables a create run did not expect: never create over a partial shape.
            _ => throw new TargetDatabaseRefusedException(
                TargetDatabaseRefusalReasons.IdentityShapeMismatch,
                "table")
        };
    }

    private static async Task RequireMatchingShapeAsync(
        ReadOnlyStatementExecutor reader,
        CancellationToken cancellationToken)
    {
        var comparison = await IdentityShape.CompareAsync(reader, cancellationToken);
        if (!comparison.Matches)
        {
            throw new TargetDatabaseRefusedException(
                TargetDatabaseRefusalReasons.IdentityShapeMismatch,
                comparison.MismatchedObjectClass ?? "unknown");
        }
    }

    /// <summary>
    /// Schema <c>public</c> <c>USAGE</c> (the init script revokes it from PUBLIC, and the
    /// <c>citext</c> operators live there), <c>SELECT, INSERT, UPDATE</c> on
    /// <c>users</c>, and <c>SELECT, INSERT, UPDATE, DELETE</c> on
    /// <c>external_identities</c>, after revoking whatever the role held on them.
    /// </summary>
    public IReadOnlyList<string> GrantStatements(string quotedWebRole)
    {
        return
        [
            $"REVOKE ALL ON SCHEMA public FROM {quotedWebRole}",
            $"GRANT USAGE ON SCHEMA public TO {quotedWebRole}",
            $"REVOKE ALL ON TABLE {UsersTable}, {ExternalIdentitiesTable} FROM {quotedWebRole}",
            $"GRANT SELECT, INSERT, UPDATE ON TABLE {UsersTable} TO {quotedWebRole}",
            $"GRANT SELECT, INSERT, UPDATE, DELETE ON TABLE {ExternalIdentitiesTable} TO {quotedWebRole}"
        ];
    }

    public IReadOnlyList<TargetPrivilegeFact> PrivilegeFacts { get; } =
    [
        new("it can delete users",
            $"has_table_privilege(@role, '{UsersTable}', 'DELETE,TRUNCATE')"),
        new("it lacks USAGE on the public schema",
            "NOT has_schema_privilege(@role, 'public', 'USAGE')"),
        new("it lacks SELECT, INSERT, or UPDATE on users",
            $"NOT (has_table_privilege(@role, '{UsersTable}', 'SELECT') AND has_table_privilege(@role, '{UsersTable}', 'INSERT') AND has_table_privilege(@role, '{UsersTable}', 'UPDATE'))"),
        new("it lacks SELECT, INSERT, UPDATE, or DELETE on external identities",
            $"NOT (has_table_privilege(@role, '{ExternalIdentitiesTable}', 'SELECT') AND has_table_privilege(@role, '{ExternalIdentitiesTable}', 'INSERT') AND has_table_privilege(@role, '{ExternalIdentitiesTable}', 'UPDATE') AND has_table_privilege(@role, '{ExternalIdentitiesTable}', 'DELETE'))")
    ];
}
