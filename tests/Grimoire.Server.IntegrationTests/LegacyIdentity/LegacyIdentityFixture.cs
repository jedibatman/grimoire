using Npgsql;
using Testcontainers.PostgreSql;

namespace Grimoire.Server.IntegrationTests.LegacyIdentity;

/// <summary>
/// A disposable PostgreSQL 16 server holding a manifest-shaped legacy identity database
/// built by <see cref="PhoenixIdentityDatabase"/>: Ecto-equivalent <c>users</c>,
/// <c>external_identities</c>, and <c>users_tokens</c> DDL, a Phoenix
/// <c>schema_migrations</c> ledger, Boruta-shaped <c>oauth_*</c> tables, and seeded rows
/// carrying sentinel values that no inspection output may contain.
/// </summary>
public sealed class LegacyIdentityFixture : IAsyncLifetime
{
    public const string Database = "grimoire_identity_fixture";
    public const string Owner = "legacy_identity_owner";
    public const string Reader = "legacy_identity_reader";
    public const string ReaderPassword = "identity-sentinel-reader-password";

    /// <summary>Substrings that appear only inside fixture rows or credentials.</summary>
    public static readonly IReadOnlyList<string> Secrets =
    [
        "identity-sentinel",
        "RedactionSentinel",
        "sentinel-provider",
        "issuer-sentinel",
        ReaderPassword,
        "$2b$",
        "$2a$",
        "$2y$",
        "pbkdf2"
    ];

    private const string AdminDatabase = "postgres";
    private const string AdminUsername = "postgres";
    private const string AdminPassword = "postgres-identity-test-password";

    private readonly SemaphoreSlim _resetGate = new(1, 1);
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:16.14-alpine")
        .WithDatabase(AdminDatabase)
        .WithUsername(AdminUsername)
        .WithPassword(AdminPassword)
        .WithCleanUp(true)
        .Build();

    public string AdminConnectionString => BuildConnectionString(Database, AdminUsername, AdminPassword);

    /// <summary>A plain reader connection string; the target adds the hardening.</summary>
    public string ReaderConnectionString => BuildConnectionString(Database, Reader, ReaderPassword);

    private string ClusterAdminConnectionString =>
        BuildConnectionString(AdminDatabase, AdminUsername, AdminPassword);

    public async ValueTask InitializeAsync()
    {
        await _container.StartAsync();
        await ExecuteAsync(
            ClusterAdminConnectionString,
            $"""
            CREATE ROLE {Owner} NOLOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS;
            CREATE ROLE {Reader} LOGIN PASSWORD '{ReaderPassword}' NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS;
            """,
            CancellationToken.None);
        await ResetAsync(LegacyIdentityVariant.Matching, CancellationToken.None);
    }

    public async ValueTask DisposeAsync()
    {
        _resetGate.Dispose();
        await _container.DisposeAsync();
    }

    public async Task ResetAsync(LegacyIdentityVariant variant, CancellationToken cancellationToken)
    {
        await _resetGate.WaitAsync(cancellationToken);
        try
        {
            await ExecuteAsync(
                ClusterAdminConnectionString,
                $"DROP DATABASE IF EXISTS {Database} WITH (FORCE)",
                cancellationToken);
            await ExecuteAsync(
                ClusterAdminConnectionString,
                $"CREATE DATABASE {Database} OWNER {Owner}",
                cancellationToken);

            await using var connection = new NpgsqlConnection(AdminConnectionString);
            await connection.OpenAsync(cancellationToken);
            await ExecuteAsync(connection, $"ALTER SCHEMA public OWNER TO {Owner}", cancellationToken);
            await ExecuteAsync(connection, $"SET ROLE {Owner}", cancellationToken);
            await PhoenixIdentityDatabase.CreateAsync(connection, cancellationToken);

            if (DriftSql(variant) is { } drift)
            {
                await ExecuteAsync(connection, drift, cancellationToken);
            }

            await ExecuteAsync(connection, "RESET ROLE", cancellationToken);
            await ExecuteAsync(connection, GrantSql, cancellationToken);

            if (variant is not LegacyIdentityVariant.MissingTable)
            {
                await ExecuteAsync(
                    connection,
                    $"GRANT SELECT ON public.external_identities TO {Reader}",
                    cancellationToken);
            }
        }
        finally
        {
            _resetGate.Release();
        }
    }

    /// <summary>
    /// Every row, schema object, extension, role attribute, role setting, and grant
    /// that an inspection could change, as sorted canonical lines.
    /// </summary>
    public async Task<IReadOnlyList<string>> CaptureSnapshotAsync(CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(AdminConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var existence = new NpgsqlCommand(
            "SELECT to_regclass('public.external_identities') IS NOT NULL",
            connection);
        var identitiesExist = (bool)(await existence.ExecuteScalarAsync(cancellationToken))!;
        await using var command = new NpgsqlCommand(
            identitiesExist ? $"{ExternalIdentityRowsSql}\n{SnapshotSql}" : SnapshotSql,
            connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var lines = new List<string>();

        while (await reader.ReadAsync(cancellationToken))
        {
            lines.Add(reader.GetString(0));
        }

        lines.Sort(StringComparer.Ordinal);
        return lines;
    }

    private string BuildConnectionString(string database, string username, string password)
    {
        return new NpgsqlConnectionStringBuilder(_container.GetConnectionString())
        {
            Database = database,
            Username = username,
            Password = password,
            Pooling = false,
            Timeout = 15
        }.ConnectionString;
    }

    private static async Task ExecuteAsync(
        string connectionString,
        string sql,
        CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await ExecuteAsync(connection, sql, cancellationToken);
    }

    private static async Task ExecuteAsync(
        NpgsqlConnection connection,
        string sql,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static string? DriftSql(LegacyIdentityVariant variant)
    {
        return variant switch
        {
            LegacyIdentityVariant.Matching => null,
            LegacyIdentityVariant.ExtraColumn =>
                "ALTER TABLE public.users ADD COLUMN nickname varchar(255)",
            LegacyIdentityVariant.ColumnTypeDrift =>
                "ALTER TABLE public.users ALTER COLUMN preferred_locale TYPE text",
            LegacyIdentityVariant.PartialIndex =>
                "CREATE INDEX users_confirmed_index ON public.users (confirmed_at) WHERE confirmed_at IS NOT NULL",
            LegacyIdentityVariant.ExpressionIndex =>
                "CREATE INDEX users_lower_email_index ON public.users (lower(email::text))",
            LegacyIdentityVariant.DroppedCheckConstraint =>
                "ALTER TABLE public.users DROP CONSTRAINT users_product_tier_must_be_known",
            LegacyIdentityVariant.ForeignKeyDeleteAction => """
                ALTER TABLE public.external_identities DROP CONSTRAINT external_identities_user_id_fkey;
                ALTER TABLE public.external_identities
                    ADD CONSTRAINT external_identities_user_id_fkey
                    FOREIGN KEY (user_id) REFERENCES public.users(id) ON DELETE RESTRICT;
                """,
            LegacyIdentityVariant.Trigger => """
                CREATE FUNCTION public.identity_fixture_touch() RETURNS trigger
                    LANGUAGE plpgsql AS $$ BEGIN RETURN NEW; END $$;
                CREATE TRIGGER users_touch BEFORE UPDATE ON public.users
                    FOR EACH ROW EXECUTE FUNCTION public.identity_fixture_touch();
                """,
            LegacyIdentityVariant.Rule =>
                "CREATE RULE external_identities_quiet AS ON DELETE TO public.external_identities DO ALSO NOTHING",
            LegacyIdentityVariant.RowSecurityPolicy =>
                "CREATE POLICY users_self ON public.users USING (is_admin)",
            LegacyIdentityVariant.RowSecurityEnabled =>
                "ALTER TABLE public.users ENABLE ROW LEVEL SECURITY",
            LegacyIdentityVariant.MissingTable =>
                "DROP TABLE public.external_identities",
            _ => throw new ArgumentOutOfRangeException(nameof(variant), variant, null)
        };
    }

    // The reader may read only the two adopted tables; it holds no write privilege, so
    // the database's own permissions are a further backstop behind the target's policy.
    private const string GrantSql = $"""
        REVOKE ALL ON DATABASE {Database} FROM PUBLIC;
        GRANT CONNECT ON DATABASE {Database} TO {Reader};
        REVOKE CREATE ON SCHEMA public FROM PUBLIC;
        GRANT USAGE ON SCHEMA public TO {Reader};
        GRANT SELECT ON public.users TO {Reader};
        """;

    private const string ExternalIdentityRowsSql = """
        SELECT 'row|external_identities|' || to_jsonb(row_value)::text
        FROM public.external_identities AS row_value
        UNION ALL
        """;

    private const string SnapshotSql = """
        SELECT 'row|users|' || to_jsonb(row_value)::text FROM public.users AS row_value
        UNION ALL
        SELECT 'row|users_tokens|' || to_jsonb(row_value)::text FROM public.users_tokens AS row_value
        UNION ALL
        SELECT 'row|schema_migrations|' || to_jsonb(row_value)::text FROM public.schema_migrations AS row_value
        UNION ALL
        SELECT format('relation|%s|%s|%s|%s|%s|%s|%s', relation.relname, relation.relkind,
                      relation.relpersistence, relation.relrowsecurity, relation.relforcerowsecurity,
                      pg_catalog.pg_get_userbyid(relation.relowner), COALESCE(relation.relacl::text, '<null>'))
        FROM pg_catalog.pg_class AS relation
        JOIN pg_catalog.pg_namespace AS namespace ON namespace.oid = relation.relnamespace
        WHERE namespace.nspname = 'public'
        UNION ALL
        SELECT format('column|%s|%s|%s|%s|%s', relation.relname, attribute.attname,
                      pg_catalog.format_type(attribute.atttypid, attribute.atttypmod),
                      attribute.attnotnull,
                      pg_catalog.pg_get_expr(default_value.adbin, default_value.adrelid))
        FROM pg_catalog.pg_attribute AS attribute
        JOIN pg_catalog.pg_class AS relation ON relation.oid = attribute.attrelid
        JOIN pg_catalog.pg_namespace AS namespace ON namespace.oid = relation.relnamespace
        LEFT JOIN pg_catalog.pg_attrdef AS default_value
          ON default_value.adrelid = attribute.attrelid AND default_value.adnum = attribute.attnum
        WHERE namespace.nspname = 'public' AND attribute.attnum > 0 AND NOT attribute.attisdropped
        UNION ALL
        SELECT 'index|' || pg_catalog.pg_get_indexdef(index_value.indexrelid)
        FROM pg_catalog.pg_index AS index_value
        JOIN pg_catalog.pg_class AS relation ON relation.oid = index_value.indrelid
        JOIN pg_catalog.pg_namespace AS namespace ON namespace.oid = relation.relnamespace
        WHERE namespace.nspname = 'public'
        UNION ALL
        SELECT format('constraint|%s|%s|%s', relation.relname, constraint_value.conname,
                      pg_catalog.pg_get_constraintdef(constraint_value.oid))
        FROM pg_catalog.pg_constraint AS constraint_value
        JOIN pg_catalog.pg_class AS relation ON relation.oid = constraint_value.conrelid
        JOIN pg_catalog.pg_namespace AS namespace ON namespace.oid = relation.relnamespace
        WHERE namespace.nspname = 'public'
        UNION ALL
        SELECT 'trigger|' || pg_catalog.pg_get_triggerdef(trigger_value.oid)
        FROM pg_catalog.pg_trigger AS trigger_value
        JOIN pg_catalog.pg_class AS relation ON relation.oid = trigger_value.tgrelid
        JOIN pg_catalog.pg_namespace AS namespace ON namespace.oid = relation.relnamespace
        WHERE namespace.nspname = 'public'
        UNION ALL
        SELECT 'rule|' || pg_catalog.pg_get_ruledef(rule_value.oid)
        FROM pg_catalog.pg_rewrite AS rule_value
        JOIN pg_catalog.pg_class AS relation ON relation.oid = rule_value.ev_class
        JOIN pg_catalog.pg_namespace AS namespace ON namespace.oid = relation.relnamespace
        WHERE namespace.nspname = 'public'
        UNION ALL
        SELECT format('policy|%s|%s|%s', relation.relname, policy_value.polname,
                      pg_catalog.pg_get_expr(policy_value.polqual, policy_value.polrelid))
        FROM pg_catalog.pg_policy AS policy_value
        JOIN pg_catalog.pg_class AS relation ON relation.oid = policy_value.polrelid
        UNION ALL
        SELECT format('extension|%s|%s', extension_value.extname, extension_value.extversion)
        FROM pg_catalog.pg_extension AS extension_value
        UNION ALL
        SELECT format('role|%s|%s|%s|%s|%s|%s', role_value.rolname, role_value.rolsuper,
                      role_value.rolcreaterole, role_value.rolcreatedb, role_value.rolcanlogin,
                      role_value.rolbypassrls)
        FROM pg_catalog.pg_roles AS role_value
        WHERE role_value.rolname IN ('legacy_identity_owner', 'legacy_identity_reader')
        UNION ALL
        SELECT format('setting|%s|%s', setting_value.setrole::regrole, setting_value.setconfig)
        FROM pg_catalog.pg_db_role_setting AS setting_value
        UNION ALL
        SELECT format('database|%s|%s', database_value.datname, COALESCE(database_value.datacl::text, '<null>'))
        FROM pg_catalog.pg_database AS database_value
        WHERE database_value.datname = current_database()
        UNION ALL
        SELECT format('schema|%s|%s', namespace.nspname, COALESCE(namespace.nspacl::text, '<null>'))
        FROM pg_catalog.pg_namespace AS namespace
        WHERE namespace.nspname = 'public'
        """;
}

public enum LegacyIdentityVariant
{
    Matching,
    ExtraColumn,
    ColumnTypeDrift,
    PartialIndex,
    ExpressionIndex,
    DroppedCheckConstraint,
    ForeignKeyDeleteAction,
    Trigger,
    Rule,
    RowSecurityPolicy,
    RowSecurityEnabled,
    MissingTable
}

[CollectionDefinition(Name)]
public sealed class LegacyIdentityTestGroup : ICollectionFixture<LegacyIdentityFixture>
{
    public const string Name = "Legacy identity PostgreSQL";
}
