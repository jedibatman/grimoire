using Microsoft.EntityFrameworkCore;

namespace Grimoire.Server.Infrastructure.Persistence;

public sealed class PlatformDbContext(DbContextOptions<PlatformDbContext> options) : DbContext(options)
{
    public const string SchemaName = "grimoire_platform";
    public const string MigrationsHistoryTableName = "__ef_migrations_history";

    public DbSet<LegacyCatalogVerification> LegacyCatalogVerifications =>
        Set<LegacyCatalogVerification>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        modelBuilder.HasDefaultSchema(SchemaName);

        modelBuilder.Entity<LegacyCatalogVerification>(entity =>
        {
            entity.ToTable("legacy_catalog_verifications", table =>
                table.HasCheckConstraint(
                    "ck_legacy_catalog_verifications_singleton",
                    "id = 1"));
            entity.HasKey(verification => verification.Id);
            entity.Property(verification => verification.Id)
                .HasColumnName("id")
                .ValueGeneratedNever();
            entity.Property(verification => verification.ManifestVersion)
                .HasColumnName("manifest_version")
                .HasMaxLength(32)
                .IsRequired();
            entity.Property(verification => verification.Fingerprint)
                .HasColumnName("fingerprint")
                .HasMaxLength(64)
                .IsFixedLength()
                .IsRequired();
            entity.Property(verification => verification.ConnectionIdentityHash)
                .HasColumnName("connection_identity_hash")
                .HasMaxLength(64)
                .IsFixedLength()
                .IsRequired();
            entity.Property(verification => verification.VerifiedAtUtc)
                .HasColumnName("verified_at_utc")
                .IsRequired();
        });
    }
}

public sealed class LegacyCatalogVerification
{
    public const int SingletonId = 1;

    public int Id { get; private set; } = SingletonId;

    public string ManifestVersion { get; private set; } = string.Empty;

    public string Fingerprint { get; private set; } = string.Empty;

    public string ConnectionIdentityHash { get; private set; } = string.Empty;

    public DateTimeOffset VerifiedAtUtc { get; private set; }

    public static LegacyCatalogVerification Create(
        string manifestVersion,
        string fingerprint,
        string connectionIdentityHash,
        DateTimeOffset verifiedAtUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(manifestVersion);
        ArgumentException.ThrowIfNullOrWhiteSpace(fingerprint);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionIdentityHash);

        return new LegacyCatalogVerification
        {
            ManifestVersion = manifestVersion,
            Fingerprint = fingerprint,
            ConnectionIdentityHash = connectionIdentityHash,
            VerifiedAtUtc = verifiedAtUtc
        };
    }

    public void Record(
        string manifestVersion,
        string fingerprint,
        string connectionIdentityHash,
        DateTimeOffset verifiedAtUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(manifestVersion);
        ArgumentException.ThrowIfNullOrWhiteSpace(fingerprint);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionIdentityHash);

        ManifestVersion = manifestVersion;
        Fingerprint = fingerprint;
        ConnectionIdentityHash = connectionIdentityHash;
        VerifiedAtUtc = verifiedAtUtc;
    }
}
