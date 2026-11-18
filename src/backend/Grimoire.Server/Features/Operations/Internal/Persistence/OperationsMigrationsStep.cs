using Grimoire.Server.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Grimoire.Server.Features.Operations.Internal.Persistence;

/// <summary>
/// The <c>migrate</c> step at <see cref="TargetMigrationStepOrder.OperationsMigrations"/>:
/// the <c>grimoire_operations</c> EF Core migrations, on the Operations context's own
/// migration-role connection, with their own history table. They create the
/// <c>jobs</c> table and the Quartz.NET store from its pinned script, so no scheduler
/// ever provisions its own schema. It also owns the web-role grants and facts for the
/// schema.
/// </summary>
internal sealed class OperationsMigrationsStep(IDbContextFactory<OperationsDbContext> contexts) : ITargetMigrationStep
{
    private const string Schema = OperationsDbContext.SchemaName;
    private const string History = $"{Schema}.{OperationsDbContext.MigrationsHistoryTableName}";

    /// <summary>The job record and every Quartz table: web and the worker read and write them.</summary>
    internal static IReadOnlyList<string> WebWritableTables { get; } =
    [
        $"{Schema}.{OperationsDbContext.JobsTable}",
        .. OperationsDbContext.QuartzTables.Select(static table => $"{OperationsDbContext.QuartzTablePrefix}{table}")
    ];

    public int Order => TargetMigrationStepOrder.OperationsMigrations;

    public Task PreflightAsync(TargetMigrationRun run, CancellationToken cancellationToken) => Task.CompletedTask;

    public async Task RunAsync(TargetMigrationRun run, CancellationToken cancellationToken)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        await context.Database.MigrateAsync(cancellationToken);
    }

    /// <summary>
    /// Schema <c>USAGE</c>; <c>SELECT</c>, <c>INSERT</c>, <c>UPDATE</c>, and <c>DELETE</c> on
    /// <c>jobs</c> and every <c>qrtz_</c> table; <c>USAGE</c> and <c>SELECT</c> on the
    /// sequence behind the job id; <c>SELECT</c> only on the migration history. Nothing
    /// grants <c>TRUNCATE</c>, <c>REFERENCES</c>, <c>TRIGGER</c>, or <c>CREATE</c>, and a fact
    /// fails <c>migrate</c> if the web role holds one through any path.
    /// </summary>
    public IReadOnlyList<string> GrantStatements(string quotedWebRole)
    {
        var quotedSchema = $"\"{Schema}\"";
        return
        [
            $"REVOKE ALL ON SCHEMA {quotedSchema} FROM {quotedWebRole}",
            $"REVOKE ALL ON ALL TABLES IN SCHEMA {quotedSchema} FROM {quotedWebRole}",
            $"REVOKE ALL ON ALL SEQUENCES IN SCHEMA {quotedSchema} FROM {quotedWebRole}",
            $"GRANT USAGE ON SCHEMA {quotedSchema} TO {quotedWebRole}",
            $"GRANT SELECT, INSERT, UPDATE, DELETE ON TABLE {Quote(WebWritableTables)} TO {quotedWebRole}",
            $"GRANT USAGE, SELECT ON SEQUENCE {quotedSchema}.\"{OperationsDbContext.JobsTable}_id_seq\" TO {quotedWebRole}",
            $"GRANT SELECT ON TABLE {Quote([History])} TO {quotedWebRole}"
        ];
    }

    public IReadOnlyList<TargetPrivilegeFact> PrivilegeFacts { get; } = BuildFacts();

    private static List<TargetPrivilegeFact> BuildFacts()
    {
        var facts = new List<TargetPrivilegeFact>
        {
            new("it lacks USAGE on the operations schema",
                $"NOT has_schema_privilege(@role, '{Schema}', 'USAGE')"),
            new("it can create objects in the operations schema",
                $"has_schema_privilege(@role, '{Schema}', 'CREATE')"),
            new("it owns the operations schema or an object in it",
                $"""
                EXISTS (
                    SELECT 1
                    FROM pg_catalog.pg_namespace AS namespace
                    JOIN pg_catalog.pg_roles AS role_value ON role_value.rolname = @role
                    WHERE namespace.nspname = '{Schema}'
                      AND (
                          namespace.nspowner = role_value.oid
                          OR EXISTS (
                              SELECT 1 FROM pg_catalog.pg_class AS relation
                              WHERE relation.relnamespace = namespace.oid
                                AND relation.relowner = role_value.oid)
                          OR EXISTS (
                              SELECT 1 FROM pg_catalog.pg_type AS type_value
                              WHERE type_value.typnamespace = namespace.oid
                                AND type_value.typowner = role_value.oid)
                          OR EXISTS (
                              SELECT 1 FROM pg_catalog.pg_proc AS routine
                              WHERE routine.pronamespace = namespace.oid
                                AND routine.proowner = role_value.oid)))
                """),
            new("it lacks USAGE on a sequence an operations table it writes uses",
                $"""
                EXISTS (
                    SELECT 1
                    FROM pg_catalog.pg_depend AS dependency
                    JOIN pg_catalog.pg_class AS sequence_value
                      ON sequence_value.oid = dependency.objid AND sequence_value.relkind = 'S'
                    WHERE dependency.classid = 'pg_catalog.pg_class'::regclass
                      AND dependency.refclassid = 'pg_catalog.pg_class'::regclass
                      AND dependency.refobjid = ANY (ARRAY[{string.Join(", ", WebWritableTables.Select(static table => $"'{table}'::regclass"))}])
                      -- The planner may test the privilege before the relkind join filter,
                      -- and has_sequence_privilege raises on a non-sequence, so guard it.
                      AND CASE WHEN sequence_value.relkind = 'S'
                          THEN NOT has_sequence_privilege(@role, sequence_value.oid, 'USAGE')
                          ELSE false END)
                """),
            new("it lacks SELECT on the operations migration history",
                $"NOT has_table_privilege(@role, '{History}', 'SELECT')"),
            new("it can write the operations migration history",
                TargetPrivilegeFact.CanWrite(History, "INSERT,UPDATE,DELETE,TRUNCATE,REFERENCES,TRIGGER", "INSERT,UPDATE,REFERENCES"))
        };

        foreach (var table in WebWritableTables)
        {
            facts.Add(new(
                "it lacks SELECT, INSERT, UPDATE, or DELETE on the job record or a Quartz table",
                $"NOT (has_table_privilege(@role, '{table}', 'SELECT') AND has_table_privilege(@role, '{table}', 'INSERT') AND has_table_privilege(@role, '{table}', 'UPDATE') AND has_table_privilege(@role, '{table}', 'DELETE'))"));

            // Web and the worker share the store with migrate's DDL and with each other:
            // neither may truncate a table, block its writes with a referencing
            // constraint, or attach behavior to them with a trigger.
            facts.Add(new(
                "it can truncate, reference, or add a trigger to the job record or a Quartz table",
                TargetPrivilegeFact.CanWrite(table, "TRUNCATE,REFERENCES,TRIGGER", "REFERENCES")));
        }

        return facts;
    }

    private static string Quote(IEnumerable<string> tables)
    {
        return string.Join(", ", tables.Select(static table =>
        {
            var parts = table.Split('.');
            return $"\"{parts[0]}\".\"{parts[1]}\"";
        }));
    }
}
