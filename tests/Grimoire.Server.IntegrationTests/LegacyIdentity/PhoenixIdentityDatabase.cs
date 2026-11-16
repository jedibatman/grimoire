using Npgsql;

namespace Grimoire.Server.IntegrationTests.LegacyIdentity;

/// <summary>
/// The one source of Phoenix-shaped identity fixture DDL: a manifest-shaped
/// <c>users</c> and <c>external_identities</c> pair in Ecto 3's DDL, the Phoenix
/// <c>users_tokens</c> table and <c>schema_migrations</c> ledger, and Boruta-shaped
/// <c>oauth_*</c> tables, with seeded rows carrying sentinel values that no target
/// output may contain. The legacy identity inspection fixture and the target-database
/// guard tests both build their Phoenix databases from it.
/// </summary>
internal static class PhoenixIdentityDatabase
{
    /// <summary>Creates and seeds every object in the current role and database.</summary>
    public static async Task CreateAsync(NpgsqlConnection connection, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);

        foreach (var sql in new[] { EctoEquivalentDdl, BorutaDdl, SeedSql, BorutaSeedSql })
        {
            await using var command = new NpgsqlCommand(sql, connection);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
    }

    // The DDL Ecto 3 emits on PostgreSQL 16 for the Phoenix identity migrations, in
    // migration order (create_users_auth_tables, create_external_identities, then the
    // users column additions, admin index, and product-tier check).
    public const string EctoEquivalentDdl = """
        CREATE EXTENSION IF NOT EXISTS citext;
        CREATE TABLE public.schema_migrations (
            version bigint PRIMARY KEY,
            inserted_at timestamp(0) without time zone
        );
        CREATE TABLE "users" ("id" uuid, "email" citext NOT NULL, "hashed_password" varchar(255), "confirmed_at" timestamp(0), "inserted_at" timestamp(0) NOT NULL, "updated_at" timestamp(0) NOT NULL, PRIMARY KEY ("id"));
        CREATE UNIQUE INDEX "users_email_index" ON "users" ("email");
        CREATE TABLE "users_tokens" ("id" uuid, "user_id" uuid NOT NULL CONSTRAINT "users_tokens_user_id_fkey" REFERENCES "users"("id") ON DELETE CASCADE, "token" bytea NOT NULL, "context" varchar(255) NOT NULL, "sent_to" varchar(255), "authenticated_at" timestamp(0), "inserted_at" timestamp(0) NOT NULL, PRIMARY KEY ("id"));
        CREATE INDEX "users_tokens_user_id_index" ON "users_tokens" ("user_id");
        CREATE UNIQUE INDEX "users_tokens_context_token_index" ON "users_tokens" ("context", "token");
        CREATE TABLE "external_identities" ("id" uuid, "provider" varchar(255) NOT NULL, "issuer" varchar(255) NOT NULL, "subject" varchar(255) NOT NULL, "email" citext, "email_verified" boolean DEFAULT false NOT NULL, "claims" jsonb DEFAULT '{}' NOT NULL, "last_used_at" timestamp(0) NOT NULL, "user_id" uuid NOT NULL CONSTRAINT "external_identities_user_id_fkey" REFERENCES "users"("id") ON DELETE CASCADE, "inserted_at" timestamp(0) NOT NULL, "updated_at" timestamp(0) NOT NULL, PRIMARY KEY ("id"));
        CREATE INDEX "external_identities_user_id_index" ON "external_identities" ("user_id");
        CREATE UNIQUE INDEX "external_identities_issuer_subject_index" ON "external_identities" ("issuer", "subject");
        CREATE UNIQUE INDEX "external_identities_user_id_provider_index" ON "external_identities" ("user_id", "provider");
        ALTER TABLE "users" ADD COLUMN "last_login_at" timestamp(0);
        ALTER TABLE "users" ADD COLUMN "is_admin" boolean DEFAULT false NOT NULL;
        CREATE INDEX "users_is_admin_index" ON "users" ("is_admin");
        ALTER TABLE "users" ADD COLUMN "preferred_locale" varchar(255);
        ALTER TABLE "users" ADD COLUMN "analytics_access" boolean DEFAULT false NOT NULL;
        ALTER TABLE "users" ADD COLUMN "product_tier" varchar(255) DEFAULT 'free' NOT NULL;
        ALTER TABLE "users" ADD CONSTRAINT "users_product_tier_must_be_known" CHECK (product_tier IN ('free', 'premium'));
        """;

    // A minimal Boruta-shaped provider store: the oauth_ table names, keys, and secret
    // columns the target must never read, map, or grant.
    public const string BorutaDdl = """
        CREATE TABLE public.oauth_clients (
            id uuid PRIMARY KEY,
            name varchar(255),
            secret varchar(255) NOT NULL,
            redirect_uris varchar(255)[] NOT NULL DEFAULT '{}',
            inserted_at timestamp(0) NOT NULL,
            updated_at timestamp(0) NOT NULL
        );
        CREATE TABLE public.oauth_scopes (
            id uuid PRIMARY KEY,
            name varchar(255) NOT NULL,
            public boolean NOT NULL DEFAULT false,
            inserted_at timestamp(0) NOT NULL,
            updated_at timestamp(0) NOT NULL
        );
        CREATE TABLE public.oauth_clients_scopes (
            id uuid PRIMARY KEY,
            client_id uuid NOT NULL REFERENCES public.oauth_clients(id) ON DELETE CASCADE,
            scope_id uuid NOT NULL REFERENCES public.oauth_scopes(id) ON DELETE CASCADE
        );
        CREATE TABLE public.oauth_tokens (
            id uuid PRIMARY KEY,
            type varchar(255),
            value varchar(255),
            refresh_token varchar(255),
            sub varchar(255),
            client_id uuid REFERENCES public.oauth_clients(id) ON DELETE CASCADE,
            expires_at integer,
            inserted_at timestamp(0) NOT NULL,
            updated_at timestamp(0) NOT NULL
        );
        """;

    // Seven users: one administrator; six confirmed; five free and two premium; one
    // null hash, one bcrypt hash in each cost bucket, and two other hashes (a PBKDF2
    // string and a truncated bcrypt string). Three identities over two providers.
    public const string SeedSql = """
        INSERT INTO public.schema_migrations (version, inserted_at) VALUES
            (20260325211806, '2026-03-25 21:18:06'),
            (20260325212237, '2026-03-25 21:22:37'),
            (20260402083500, '2026-04-02 08:35:00');

        INSERT INTO public.users
            (id, email, hashed_password, confirmed_at, is_admin, product_tier, inserted_at, updated_at)
        VALUES
            ('00000000-0000-0000-0000-000000000001', 'identity-sentinel-admin@example.invalid',
             '$2b$12$' || rpad('RedactionSentinelHashA', 53, 'x'), '2026-01-01 00:00:00', true, 'premium',
             '2026-01-01 00:00:00', '2026-01-01 00:00:00'),
            ('00000000-0000-0000-0000-000000000002', 'identity-sentinel-low@example.invalid',
             '$2a$04$' || rpad('RedactionSentinelHashB', 53, 'x'), '2026-01-01 00:00:00', false, 'free',
             '2026-01-01 00:00:00', '2026-01-01 00:00:00'),
            ('00000000-0000-0000-0000-000000000003', 'identity-sentinel-unconfirmed@example.invalid',
             NULL, NULL, false, 'free',
             '2026-01-01 00:00:00', '2026-01-01 00:00:00'),
            ('00000000-0000-0000-0000-000000000004', 'identity-sentinel-ten@example.invalid',
             '$2y$10$' || rpad('RedactionSentinelHashC', 53, 'x'), '2026-01-01 00:00:00', false, 'free',
             '2026-01-01 00:00:00', '2026-01-01 00:00:00'),
            ('00000000-0000-0000-0000-000000000005', 'identity-sentinel-high@example.invalid',
             '$2b$14$' || rpad('RedactionSentinelHashD', 53, 'x'), '2026-01-01 00:00:00', false, 'premium',
             '2026-01-01 00:00:00', '2026-01-01 00:00:00'),
            ('00000000-0000-0000-0000-000000000006', 'identity-sentinel-other@example.invalid',
             '$pbkdf2-sha512$160000$RedactionSentinelSalt$RedactionSentinelHashE', '2026-01-01 00:00:00', false, 'free',
             '2026-01-01 00:00:00', '2026-01-01 00:00:00'),
            ('00000000-0000-0000-0000-000000000007', 'identity-sentinel-short@example.invalid',
             '$2b$12$RedactionSentinelTruncated', '2026-01-01 00:00:00', false, 'free',
             '2026-01-01 00:00:00', '2026-01-01 00:00:00');

        INSERT INTO public.external_identities
            (id, provider, issuer, subject, email, email_verified, claims, last_used_at, user_id, inserted_at, updated_at)
        VALUES
            ('10000000-0000-0000-0000-000000000001', 'sentinel-provider-a', 'https://issuer-sentinel-a.example.invalid',
             'identity-sentinel-subject-1', 'identity-sentinel-admin@example.invalid', true,
             '{"sentinel": "identity-sentinel-claim"}', '2026-01-02 00:00:00',
             '00000000-0000-0000-0000-000000000001', '2026-01-02 00:00:00', '2026-01-02 00:00:00'),
            ('10000000-0000-0000-0000-000000000002', 'sentinel-provider-a', 'https://issuer-sentinel-a.example.invalid',
             'identity-sentinel-subject-2', NULL, false, '{}', '2026-01-02 00:00:00',
             '00000000-0000-0000-0000-000000000002', '2026-01-02 00:00:00', '2026-01-02 00:00:00'),
            ('10000000-0000-0000-0000-000000000003', 'sentinel-provider-b', 'https://issuer-sentinel-b.example.invalid',
             'identity-sentinel-subject-3', NULL, false, '{}', '2026-01-02 00:00:00',
             '00000000-0000-0000-0000-000000000001', '2026-01-02 00:00:00', '2026-01-02 00:00:00');

        INSERT INTO public.users_tokens (id, user_id, token, context, sent_to, inserted_at)
        VALUES ('20000000-0000-0000-0000-000000000001', '00000000-0000-0000-0000-000000000001',
                convert_to('identity-sentinel-token', 'UTF8'), 'session', NULL, '2026-01-03 00:00:00');
        """;

    public const string BorutaSeedSql = """
        INSERT INTO public.oauth_clients (id, name, secret, redirect_uris, inserted_at, updated_at)
        VALUES ('30000000-0000-0000-0000-000000000001', 'identity-sentinel-client',
                'identity-sentinel-client-secret', ARRAY['http://localhost:4000/callback'],
                '2026-01-04 00:00:00', '2026-01-04 00:00:00');
        INSERT INTO public.oauth_scopes (id, name, public, inserted_at, updated_at)
        VALUES ('31000000-0000-0000-0000-000000000001', 'collection:read', true,
                '2026-01-04 00:00:00', '2026-01-04 00:00:00');
        INSERT INTO public.oauth_clients_scopes (id, client_id, scope_id)
        VALUES ('32000000-0000-0000-0000-000000000001', '30000000-0000-0000-0000-000000000001',
                '31000000-0000-0000-0000-000000000001');
        INSERT INTO public.oauth_tokens
            (id, type, value, refresh_token, sub, client_id, expires_at, inserted_at, updated_at)
        VALUES ('33000000-0000-0000-0000-000000000001', 'access_token', 'identity-sentinel-access-token',
                'identity-sentinel-refresh-token', '00000000-0000-0000-0000-000000000001',
                '30000000-0000-0000-0000-000000000001', 1893456000,
                '2026-01-04 00:00:00', '2026-01-04 00:00:00');
        """;
}
