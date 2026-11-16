namespace Grimoire.Server.Infrastructure.Persistence.LegacyIdentity;

/// <summary>
/// The create path for the adopted identity shape: the DDL Ecto 3 emits on
/// PostgreSQL 16 for the Phoenix identity migrations, restricted to <c>citext</c>,
/// <c>users</c>, and <c>external_identities</c>, in migration order. Nothing else from
/// those migrations (<c>users_tokens</c>, the Ecto ledger) is ever created. The
/// identity-shape step verifies the result against <see cref="LegacyIdentityShape"/>
/// in the same transaction before it stamps the marker, so the created tables match
/// the manifest exactly or nothing is committed.
/// </summary>
internal static class LegacyIdentityShapeDdl
{
    public const string CreateSql = """
        CREATE EXTENSION IF NOT EXISTS citext WITH SCHEMA public;
        CREATE TABLE public."users" ("id" uuid, "email" public.citext NOT NULL, "hashed_password" varchar(255), "confirmed_at" timestamp(0), "inserted_at" timestamp(0) NOT NULL, "updated_at" timestamp(0) NOT NULL, PRIMARY KEY ("id"));
        CREATE UNIQUE INDEX "users_email_index" ON public."users" ("email");
        CREATE TABLE public."external_identities" ("id" uuid, "provider" varchar(255) NOT NULL, "issuer" varchar(255) NOT NULL, "subject" varchar(255) NOT NULL, "email" public.citext, "email_verified" boolean DEFAULT false NOT NULL, "claims" jsonb DEFAULT '{}' NOT NULL, "last_used_at" timestamp(0) NOT NULL, "user_id" uuid NOT NULL CONSTRAINT "external_identities_user_id_fkey" REFERENCES public."users"("id") ON DELETE CASCADE, "inserted_at" timestamp(0) NOT NULL, "updated_at" timestamp(0) NOT NULL, PRIMARY KEY ("id"));
        CREATE INDEX "external_identities_user_id_index" ON public."external_identities" ("user_id");
        CREATE UNIQUE INDEX "external_identities_issuer_subject_index" ON public."external_identities" ("issuer", "subject");
        CREATE UNIQUE INDEX "external_identities_user_id_provider_index" ON public."external_identities" ("user_id", "provider");
        ALTER TABLE public."users" ADD COLUMN "last_login_at" timestamp(0);
        ALTER TABLE public."users" ADD COLUMN "is_admin" boolean DEFAULT false NOT NULL;
        CREATE INDEX "users_is_admin_index" ON public."users" ("is_admin");
        ALTER TABLE public."users" ADD COLUMN "preferred_locale" varchar(255);
        ALTER TABLE public."users" ADD COLUMN "analytics_access" boolean DEFAULT false NOT NULL;
        ALTER TABLE public."users" ADD COLUMN "product_tier" varchar(255) DEFAULT 'free' NOT NULL;
        ALTER TABLE public."users" ADD CONSTRAINT "users_product_tier_must_be_known" CHECK (product_tier IN ('free', 'premium'));
        """;
}
