using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using OpenIddict.EntityFrameworkCore.Models;

namespace Grimoire.Server.Features.Accounts.Internal.Persistence;

/// <summary>
/// The Accounts context (design Decision 3). It maps the adopted <c>public.users</c> and
/// <c>public.external_identities</c> tables, which are excluded from migrations, and
/// owns the <c>grimoire_identity</c> schema with its own migration history: browser
/// sessions, one-time tokens, the OpenIddict stores, and credentials. It binds only to
/// the target-database connection of the runtime mode, never to a legacy connection.
/// </summary>
internal sealed class AccountsDbContext(DbContextOptions<AccountsDbContext> options) : DbContext(options)
{
    public const string SchemaName = "grimoire_identity";
    public const string MigrationsHistoryTableName = "__ef_migrations_history";
    public const string BrowserSessionsTable = "browser_sessions";
    public const string OneTimeTokensTable = "one_time_tokens";
    public const string CredentialsTable = "credentials";
    public const string ApplicationsTable = "openiddict_applications";
    public const string AuthorizationsTable = "openiddict_authorizations";
    public const string ScopesTable = "openiddict_scopes";
    public const string TokensTable = "openiddict_tokens";

    public DbSet<AccountUser> Users => Set<AccountUser>();

    public DbSet<ExternalIdentity> ExternalIdentities => Set<ExternalIdentity>();

    public DbSet<BrowserSession> BrowserSessions => Set<BrowserSession>();

    public DbSet<OneTimeToken> OneTimeTokens => Set<OneTimeToken>();

    public DbSet<TargetCredential> Credentials => Set<TargetCredential>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        modelBuilder.HasDefaultSchema(SchemaName);

        MapAdoptedTables(modelBuilder);
        MapSessions(modelBuilder);
        MapOneTimeTokens(modelBuilder);
        MapCredentials(modelBuilder);
        MapOpenIddict(modelBuilder);
    }

    private static void MapAdoptedTables(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AccountUser>(entity =>
        {
            entity.ToTable("users", "public", static table => table.ExcludeFromMigrations());
            entity.HasKey(user => user.Id);
            entity.Property(user => user.Id).HasColumnName("id").ValueGeneratedNever();
            entity.Property(user => user.Email).HasColumnName("email").HasColumnType("citext").IsRequired();
            entity.Property(user => user.HashedPassword).HasColumnName("hashed_password").HasMaxLength(255);
            entity.Property(user => user.ConfirmedAt).HasColumnName("confirmed_at").UtcSeconds();
            entity.Property(user => user.LastLoginAt).HasColumnName("last_login_at").UtcSeconds();
            entity.Property(user => user.IsAdmin).HasColumnName("is_admin");
            entity.Property(user => user.ProductTier).HasColumnName("product_tier").HasMaxLength(255).IsRequired();
            entity.Property(user => user.PreferredLocale).HasColumnName("preferred_locale").HasMaxLength(255);
            entity.Property(user => user.InsertedAt).HasColumnName("inserted_at").UtcSeconds();
            entity.Property(user => user.UpdatedAt).HasColumnName("updated_at").UtcSeconds();
        });

        modelBuilder.Entity<ExternalIdentity>(entity =>
        {
            entity.ToTable("external_identities", "public", static table => table.ExcludeFromMigrations());
            entity.HasKey(identity => identity.Id);
            entity.Property(identity => identity.Id).HasColumnName("id").ValueGeneratedNever();
            entity.Property(identity => identity.Provider).HasColumnName("provider").HasMaxLength(255).IsRequired();
            entity.Property(identity => identity.Issuer).HasColumnName("issuer").HasMaxLength(255).IsRequired();
            entity.Property(identity => identity.Subject).HasColumnName("subject").HasMaxLength(255).IsRequired();
            entity.Property(identity => identity.Email).HasColumnName("email").HasColumnType("citext");
            entity.Property(identity => identity.EmailVerified).HasColumnName("email_verified");
            entity.Property(identity => identity.Claims).HasColumnName("claims").HasColumnType("jsonb").IsRequired();
            entity.Property(identity => identity.LastUsedAt).HasColumnName("last_used_at").UtcSeconds();
            entity.Property(identity => identity.UserId).HasColumnName("user_id");
            entity.Property(identity => identity.InsertedAt).HasColumnName("inserted_at").UtcSeconds();
            entity.Property(identity => identity.UpdatedAt).HasColumnName("updated_at").UtcSeconds();
            entity.HasOne<AccountUser>()
                .WithMany()
                .HasForeignKey(identity => identity.UserId)
                .HasConstraintName("external_identities_user_id_fkey")
                .OnDelete(DeleteBehavior.Cascade);
        });
    }

    private static void MapSessions(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<BrowserSession>(entity =>
        {
            entity.ToTable(BrowserSessionsTable, static table => table.HasCheckConstraint(
                "ck_browser_sessions_key_digest_length",
                "octet_length(key_digest) = 32"));
            entity.HasKey(session => session.Id);
            entity.Property(session => session.Id).HasColumnName("id").ValueGeneratedNever();
            entity.Property(session => session.KeyDigest).HasColumnName("key_digest").IsRequired();
            entity.Property(session => session.UserId).HasColumnName("user_id");
            entity.Property(session => session.CreatedAt).HasColumnName("created_at");
            entity.Property(session => session.AuthenticatedAt).HasColumnName("authenticated_at");
            entity.Property(session => session.AuthenticationMethod)
                .HasColumnName("authentication_method")
                .HasMaxLength(32)
                .IsRequired();
            entity.Property(session => session.ExpiresAt).HasColumnName("expires_at");
            entity.Property(session => session.Remember).HasColumnName("remember");
            entity.Property(session => session.ReissuedAt).HasColumnName("reissued_at");
            entity.Property(session => session.LineageId).HasColumnName("lineage_id");
            entity.HasIndex(session => session.KeyDigest)
                .IsUnique()
                .HasDatabaseName("ix_browser_sessions_key_digest");
            entity.HasIndex(session => session.UserId).HasDatabaseName("ix_browser_sessions_user_id");
            entity.HasIndex(session => session.ExpiresAt).HasDatabaseName("ix_browser_sessions_expires_at");
            entity.HasIndex(session => session.LineageId).HasDatabaseName("ix_browser_sessions_lineage_id");
            entity.HasOne<AccountUser>()
                .WithMany()
                .HasForeignKey(session => session.UserId)
                .HasConstraintName("fk_browser_sessions_users_user_id")
                .OnDelete(DeleteBehavior.Cascade);
        });
    }

    private static void MapOneTimeTokens(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<OneTimeToken>(entity =>
        {
            entity.ToTable(OneTimeTokensTable, static table =>
            {
                table.HasCheckConstraint(
                    "ck_one_time_tokens_token_digest_length",
                    "octet_length(token_digest) = 32");
                table.HasCheckConstraint(
                    "ck_one_time_tokens_payload_size",
                    $"payload IS NULL OR octet_length(payload::text) <= {OneTimeToken.MaxPayloadBytes}");
            });
            entity.HasKey(token => token.Id);
            entity.Property(token => token.Id).HasColumnName("id").ValueGeneratedNever();
            entity.Property(token => token.TokenDigest).HasColumnName("token_digest").IsRequired();
            entity.Property(token => token.Purpose).HasColumnName("purpose").HasMaxLength(32).IsRequired();
            entity.Property(token => token.UserId).HasColumnName("user_id");
            entity.Property(token => token.BoundEmail).HasColumnName("bound_email").HasColumnType("citext").IsRequired();
            entity.Property(token => token.CreatedAt).HasColumnName("created_at");
            entity.Property(token => token.ExpiresAt).HasColumnName("expires_at");
            entity.Property(token => token.ConsumedAt).HasColumnName("consumed_at");
            entity.Property(token => token.Payload).HasColumnName("payload").HasColumnType("jsonb");
            entity.HasIndex(token => token.TokenDigest)
                .IsUnique()
                .HasDatabaseName("ix_one_time_tokens_token_digest");
            entity.HasIndex(token => token.UserId).HasDatabaseName("ix_one_time_tokens_user_id");
            entity.HasIndex(token => token.ExpiresAt).HasDatabaseName("ix_one_time_tokens_expires_at");
            entity.HasOne<AccountUser>()
                .WithMany()
                .HasForeignKey(token => token.UserId)
                .HasConstraintName("fk_one_time_tokens_users_user_id")
                .OnDelete(DeleteBehavior.Cascade);
        });
    }

    private static void MapCredentials(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<TargetCredential>(entity =>
        {
            entity.ToTable(CredentialsTable, static table =>
            {
                table.HasCheckConstraint(
                    "ck_credentials_purpose",
                    $"purpose IN ('{TargetCredential.SigningPurpose}', '{TargetCredential.EncryptionPurpose}')");
                table.HasCheckConstraint(
                    "ck_credentials_status",
                    $"status IN ('{TargetCredential.ActiveStatus}', '{TargetCredential.RetiredStatus}')");
            });
            entity.HasKey(credential => credential.Id);
            entity.Property(credential => credential.Id).HasColumnName("id").ValueGeneratedNever();
            entity.Property(credential => credential.Purpose).HasColumnName("purpose").HasMaxLength(16).IsRequired();
            entity.Property(credential => credential.KeyId).HasColumnName("key_id").HasMaxLength(64).IsRequired();
            entity.Property(credential => credential.Algorithm).HasColumnName("algorithm").HasMaxLength(16).IsRequired();
            entity.Property(credential => credential.ProtectedMaterial).HasColumnName("protected_material").IsRequired();
            entity.Property(credential => credential.PublicMaterial).HasColumnName("public_material");
            entity.Property(credential => credential.Status).HasColumnName("status").HasMaxLength(16).IsRequired();
            entity.Property(credential => credential.CreatedAt).HasColumnName("created_at");
            entity.HasIndex(credential => credential.KeyId)
                .IsUnique()
                .HasDatabaseName("ix_credentials_key_id");
            entity.HasIndex(credential => credential.Purpose)
                .IsUnique()
                .HasFilter($"status = '{TargetCredential.ActiveStatus}'")
                .HasDatabaseName("ix_credentials_one_active_per_purpose");
        });
    }

    private static void MapOpenIddict(ModelBuilder modelBuilder)
    {
        modelBuilder.UseOpenIddict();
        modelBuilder.Entity<OpenIddictEntityFrameworkCoreApplication>().ToTable(ApplicationsTable);
        modelBuilder.Entity<OpenIddictEntityFrameworkCoreAuthorization>().ToTable(AuthorizationsTable);
        modelBuilder.Entity<OpenIddictEntityFrameworkCoreScope>().ToTable(ScopesTable);
        modelBuilder.Entity<OpenIddictEntityFrameworkCoreToken>().ToTable(TokensTable);
    }
}

/// <summary>The Accounts context's provider options, shared by the runtime and design time.</summary>
internal static class AccountsDbContextOptions
{
    public static void Configure(DbContextOptionsBuilder options, string connectionString)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        options.UseNpgsql(
            connectionString,
            npgsql => npgsql.MigrationsHistoryTable(
                AccountsDbContext.MigrationsHistoryTableName,
                AccountsDbContext.SchemaName));
        options.EnableDetailedErrors(false);
        options.EnableSensitiveDataLogging(false);
    }
}

internal sealed class AccountsDbContextDesignTimeFactory : IDesignTimeDbContextFactory<AccountsDbContext>
{
    private const string DesignTimeConnectionString =
        "Host=localhost;Port=55433;Database=grimoire_target;Username=grimoire";

    public AccountsDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<AccountsDbContext>();
        AccountsDbContextOptions.Configure(options, DesignTimeConnectionString);

        return new AccountsDbContext(options.Options);
    }
}

/// <summary>
/// The adopted tables' Ecto <c>:utc_datetime</c> columns: <c>timestamp(0) without time
/// zone</c> holding UTC. Values are truncated to whole seconds before they are written,
/// as Ecto truncates, because PostgreSQL would round them, and read back as UTC.
/// </summary>
internal static class UtcSecondTimestamps
{
    private static readonly ValueConverter<DateTime, DateTime> Converter = new(
        static value => ToProvider(value),
        static value => DateTime.SpecifyKind(value, DateTimeKind.Utc));

    public const string ColumnType = "timestamp(0) without time zone";

    public static PropertyBuilder<T> UtcSeconds<T>(this PropertyBuilder<T> property)
    {
        return property.HasColumnType(ColumnType).HasConversion(Converter);
    }

    internal static DateTime ToProvider(DateTime value)
    {
        if (value.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException("Adopted-table timestamps must be UTC.", nameof(value));
        }

        return new DateTime(value.Ticks - (value.Ticks % TimeSpan.TicksPerSecond), DateTimeKind.Unspecified);
    }
}
