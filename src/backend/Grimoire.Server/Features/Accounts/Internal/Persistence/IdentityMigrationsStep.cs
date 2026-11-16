using Grimoire.Server.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Grimoire.Server.Features.Accounts.Internal.Persistence;

/// <summary>
/// <c>migrate</c> step 4: the <c>grimoire_identity</c> EF Core migrations, on the
/// Accounts context's own migration-role connection, with their own history table.
/// It also owns the web-role grants and facts for the <c>grimoire_identity</c> schema.
/// </summary>
internal sealed class IdentityMigrationsStep(IDbContextFactory<AccountsDbContext> contexts) : ITargetMigrationStep
{
    private const string Schema = AccountsDbContext.SchemaName;
    private const string History = $"{Schema}.{AccountsDbContext.MigrationsHistoryTableName}";

    /// <summary>The tables web reads and writes at runtime.</summary>
    private static readonly string[] WebWritableTables =
    [
        $"{Schema}.{AccountsDbContext.BrowserSessionsTable}",
        $"{Schema}.{AccountsDbContext.OneTimeTokensTable}",
        $"{Schema}.{AccountsDbContext.AuthorizationsTable}",
        $"{Schema}.{AccountsDbContext.TokensTable}"
    ];

    /// <summary>The tables only <c>migrate</c> writes; web may only read them.</summary>
    private static readonly string[] WebReadOnlyTables =
    [
        $"{Schema}.{AccountsDbContext.CredentialsTable}",
        $"{Schema}.{AccountsDbContext.ApplicationsTable}",
        $"{Schema}.{AccountsDbContext.ScopesTable}",
        History
    ];

    public int Order => TargetMigrationStepOrder.IdentityMigrations;

    public Task PreflightAsync(TargetMigrationRun run, CancellationToken cancellationToken) => Task.CompletedTask;

    public async Task RunAsync(TargetMigrationRun run, CancellationToken cancellationToken)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        await context.Database.MigrateAsync(cancellationToken);
    }

    /// <summary>
    /// Schema <c>USAGE</c>; DML on the session, one-time-token, authorization, and token
    /// tables; <c>SELECT</c> only on credentials, the OpenIddict application and scope
    /// tables, and the migration history. These tables use client-generated keys, so no
    /// sequence needs <c>USAGE</c>; a fact fails <c>migrate</c> if one ever does. No
    /// identity table grants <c>TRUNCATE</c>, <c>REFERENCES</c>, or <c>TRIGGER</c>, and a
    /// fact fails <c>migrate</c> if the web role holds one through any path.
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
            $"GRANT SELECT ON TABLE {Quote(WebReadOnlyTables)} TO {quotedWebRole}"
        ];
    }

    public IReadOnlyList<TargetPrivilegeFact> PrivilegeFacts { get; } = BuildFacts();

    private static List<TargetPrivilegeFact> BuildFacts()
    {
        var facts = new List<TargetPrivilegeFact>
        {
            new("it lacks USAGE on the identity schema",
                $"NOT has_schema_privilege(@role, '{Schema}', 'USAGE')"),
            new("it can create objects in the identity schema",
                $"has_schema_privilege(@role, '{Schema}', 'CREATE')"),
            new("it owns the identity schema or an object in it",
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
                                AND relation.relowner = role_value.oid)))
                """),
            new("it lacks USAGE on a sequence an identity table it writes uses",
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
                """)
        };

        foreach (var table in WebWritableTables)
        {
            facts.Add(new(
                "it lacks SELECT, INSERT, UPDATE, or DELETE on an identity session, token, or authorization table",
                $"NOT (has_table_privilege(@role, '{table}', 'SELECT') AND has_table_privilege(@role, '{table}', 'INSERT') AND has_table_privilege(@role, '{table}', 'UPDATE') AND has_table_privilege(@role, '{table}', 'DELETE'))"));

            // migrate writes the token and authorization tables (a confidential secret's
            // rotation revokes the client's rows), so web must never attach a trigger to
            // them, reference them from its own constraint, or truncate them; the session
            // and one-time-token tables get the same rule.
            facts.Add(new(
                "it can truncate, reference, or add a trigger to an identity session, token, or authorization table",
                TargetPrivilegeFact.CanWrite(table, "TRUNCATE,REFERENCES,TRIGGER", "REFERENCES")));
        }

        foreach (var table in WebReadOnlyTables)
        {
            facts.Add(new(
                "it lacks SELECT on credentials, the client or scope store, or the identity migration history",
                $"NOT has_table_privilege(@role, '{table}', 'SELECT')"));
            facts.Add(new(
                "it can write credentials, the client or scope store, or the identity migration history",
                TargetPrivilegeFact.CanWrite(table, "INSERT,UPDATE,DELETE,TRUNCATE,REFERENCES,TRIGGER", "INSERT,UPDATE,REFERENCES")));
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
