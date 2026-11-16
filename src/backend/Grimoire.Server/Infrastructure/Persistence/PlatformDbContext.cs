using Grimoire.Server.Infrastructure.Persistence.TargetDatabase;
using Microsoft.EntityFrameworkCore;

namespace Grimoire.Server.Infrastructure.Persistence;

public sealed class PlatformDbContext(DbContextOptions<PlatformDbContext> options) : DbContext(options)
{
    public const string SchemaName = "grimoire_platform";
    public const string MigrationsHistoryTableName = "__ef_migrations_history";

    public DbSet<LegacyCatalogVerification> LegacyCatalogVerifications =>
        Set<LegacyCatalogVerification>();

    public DbSet<PlatformDataProtectionKey> DataProtectionKeys =>
        Set<PlatformDataProtectionKey>();

    public DbSet<TargetDatabaseMarker> TargetDatabaseMarkers => Set<TargetDatabaseMarker>();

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

        modelBuilder.Entity<PlatformDataProtectionKey>(entity =>
        {
            entity.ToTable(PlatformDataProtectionKey.TableName);
            entity.HasKey(key => key.Id);
            entity.Property(key => key.Id)
                .HasColumnName("id")
                .UseIdentityAlwaysColumn();
            entity.Property(key => key.FriendlyName)
                .HasColumnName("friendly_name")
                .HasMaxLength(256);
            entity.Property(key => key.Xml)
                .HasColumnName("xml")
                .IsRequired();
        });

        modelBuilder.Entity<TargetDatabaseMarker>(entity =>
        {
            entity.ToTable(TargetDatabaseMarker.TableName, table =>
            {
                table.HasCheckConstraint(
                    "ck_target_database_marker_singleton",
                    $"id = {TargetDatabaseMarker.SingletonId}");
                table.HasCheckConstraint(
                    "ck_target_database_marker_origin",
                    $"origin IN ('{TargetDatabaseMarker.CreatedOrigin}', '{TargetDatabaseMarker.AdoptedOrigin}')");
            });
            entity.HasKey(marker => marker.Id);
            entity.Property(marker => marker.Id)
                .HasColumnName("id")
                .ValueGeneratedNever();
            entity.Property(marker => marker.MarkerId)
                .HasColumnName("marker_id")
                .IsRequired();
            entity.Property(marker => marker.Origin)
                .HasColumnName("origin")
                .HasMaxLength(16)
                .IsRequired();
            entity.Property(marker => marker.DatabaseName)
                .HasColumnName("database_name")
                .IsRequired();
            entity.Property(marker => marker.ServerIdentity)
                .HasColumnName("server_identity")
                .IsRequired();
            entity.Property(marker => marker.ManifestVersion)
                .HasColumnName("manifest_version")
                .HasMaxLength(32)
                .IsRequired();
            entity.Property(marker => marker.StampedAtUtc)
                .HasColumnName("stamped_at_utc")
                .IsRequired();
            entity.Property(marker => marker.PreviousServerIdentity)
                .HasColumnName("previous_server_identity");
            entity.Property(marker => marker.PreviousDatabaseName)
                .HasColumnName("previous_database_name");
        });
    }
}

/// <summary>
/// One Data Protection key element of the <c>Grimoire.Target</c> key ring. The XML is
/// stored unencrypted: the key ring shares the database's trust boundary.
/// </summary>
public sealed class PlatformDataProtectionKey
{
    public const string TableName = "data_protection_keys";

    public int Id { get; private set; }

    public string? FriendlyName { get; private set; }

    public string Xml { get; private set; } = string.Empty;

    public static PlatformDataProtectionKey Create(string? friendlyName, string xml)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(xml);

        return new PlatformDataProtectionKey { FriendlyName = friendlyName, Xml = xml };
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
