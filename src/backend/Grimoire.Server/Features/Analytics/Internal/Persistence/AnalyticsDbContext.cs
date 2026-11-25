using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Grimoire.Server.Features.Analytics.Internal.Persistence;

/// <summary>
/// The Analytics context. It maps the three app-owned tables of the analytics shape on the
/// platform connection of the runtime mode (the migration role in <c>migrate</c>, the web
/// role otherwise) and excludes them from EF Core migrations: only
/// <see cref="AnalyticsShapeStep"/> creates or verifies them. It has no migrations of its own
/// and maps no collection, catalog, or account table; Analytics reaches those only through
/// the published contracts.
/// </summary>
internal sealed class AnalyticsDbContext(DbContextOptions<AnalyticsDbContext> options) : DbContext(options)
{
    public const string Schema = "public";

    private const string Timestamp = "timestamp(0) without time zone";
    private const string ShortText = "character varying(255)";

    public DbSet<SnapshotRow> Snapshots => Set<SnapshotRow>();

    public DbSet<SnapshotPositionRow> SnapshotPositions => Set<SnapshotPositionRow>();

    public DbSet<ProductEventRow> ProductEvents => Set<ProductEventRow>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        modelBuilder.Entity<SnapshotRow>(entity =>
        {
            entity.ToTable("collection_value_snapshots", Schema, static table => table.ExcludeFromMigrations());
            entity.HasKey(snapshot => snapshot.Id);
            entity.Property(snapshot => snapshot.Id).HasColumnName("id").ValueGeneratedNever();
            entity.Property(snapshot => snapshot.SnapshotDate).HasColumnName("snapshot_date").HasColumnType("date");
            entity.Property(snapshot => snapshot.CaptureSource).HasColumnName("capture_source").HasColumnType(ShortText);
            entity.Property(snapshot => snapshot.TotalValueUsd).HasColumnName("total_value_usd").HasColumnType("numeric");
            entity.Property(snapshot => snapshot.TotalCopies).HasColumnName("total_copies");
            entity.Property(snapshot => snapshot.UniqueCards).HasColumnName("unique_cards");
            entity.Property(snapshot => snapshot.PricedGroups).HasColumnName("priced_groups");
            entity.Property(snapshot => snapshot.MissingFinishGroups).HasColumnName("missing_finish_groups");
            entity.Property(snapshot => snapshot.MissingPriceGroups).HasColumnName("missing_price_groups");
            entity.Property(snapshot => snapshot.UserId).HasColumnName("user_id");
            entity.Property(snapshot => snapshot.InsertedAt).HasColumnName("inserted_at").HasColumnType(Timestamp);
            entity.Property(snapshot => snapshot.UpdatedAt).HasColumnName("updated_at").HasColumnType(Timestamp);
        });

        modelBuilder.Entity<SnapshotPositionRow>(entity =>
        {
            entity.ToTable("collection_value_snapshot_positions", Schema, static table => table.ExcludeFromMigrations());
            entity.HasKey(position => position.Id);
            entity.Property(position => position.Id).HasColumnName("id").ValueGeneratedNever();
            entity.Property(position => position.PositionKey).HasColumnName("position_key").HasColumnType(ShortText);
            entity.Property(position => position.Game).HasColumnName("game").HasColumnType(ShortText);
            entity.Property(position => position.Name).HasColumnName("name").HasColumnType(ShortText);
            entity.Property(position => position.SetCode).HasColumnName("set_code").HasColumnType(ShortText);
            entity.Property(position => position.CollectorNumber).HasColumnName("collector_number").HasColumnType(ShortText);
            entity.Property(position => position.CatalogPrintId).HasColumnName("catalog_print_id");
            entity.Property(position => position.Finish).HasColumnName("finish").HasColumnType(ShortText);
            entity.Property(position => position.Condition).HasColumnName("condition").HasColumnType(ShortText);
            entity.Property(position => position.Notes).HasColumnName("notes").HasColumnType(ShortText);
            entity.Property(position => position.CopyCount).HasColumnName("copy_count");
            entity.Property(position => position.ValuationStatus).HasColumnName("valuation_status").HasColumnType(ShortText);
            entity.Property(position => position.UnitPriceUsd).HasColumnName("unit_price_usd").HasColumnType("numeric");
            entity.Property(position => position.EstimatedValueUsd).HasColumnName("estimated_value_usd").HasColumnType("numeric");
            entity.Property(position => position.SnapshotId).HasColumnName("snapshot_id");
            entity.Property(position => position.InsertedAt).HasColumnName("inserted_at").HasColumnType(Timestamp);

            // Known to EF Core so a save inserts a snapshot before its positions.
            entity.HasOne<SnapshotRow>()
                .WithMany()
                .HasForeignKey(position => position.SnapshotId)
                .HasConstraintName("collection_value_snapshot_positions_snapshot_id_fkey")
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ProductEventRow>(entity =>
        {
            entity.ToTable("product_events", Schema, static table => table.ExcludeFromMigrations());
            entity.HasKey(productEvent => productEvent.Id);
            entity.Property(productEvent => productEvent.Id).HasColumnName("id").ValueGeneratedNever();
            entity.Property(productEvent => productEvent.EventName).HasColumnName("event_name").HasColumnType(ShortText);
            entity.Property(productEvent => productEvent.Surface).HasColumnName("surface").HasColumnType(ShortText);
            entity.Property(productEvent => productEvent.DeviceClass).HasColumnName("device_class").HasColumnType(ShortText);
            entity.Property(productEvent => productEvent.AcquisitionContext).HasColumnName("acquisition_context").HasColumnType(ShortText);
            entity.Property(productEvent => productEvent.ValueIntent).HasColumnName("value_intent").HasColumnType(ShortText);
            entity.Property(productEvent => productEvent.Metadata).HasColumnName("metadata").HasColumnType("jsonb");
            entity.Property(productEvent => productEvent.UserId).HasColumnName("user_id");
            entity.Property(productEvent => productEvent.InsertedAt).HasColumnName("inserted_at").HasColumnType(Timestamp);
        });
    }
}

/// <summary>
/// One owner's snapshot header for one UTC calendar date: the capture source and the
/// aggregates computed from the same grouped read as its positions. Timestamps hold UTC as
/// <c>timestamp(0) without time zone</c>; <see cref="UpdatedAt"/> is the last capture time.
/// </summary>
internal sealed class SnapshotRow
{
    public Guid Id { get; set; }

    public DateOnly SnapshotDate { get; set; }

    public string CaptureSource { get; set; } = string.Empty;

    public decimal TotalValueUsd { get; set; }

    public int TotalCopies { get; set; }

    public int UniqueCards { get; set; }

    public int PricedGroups { get; set; }

    public int MissingFinishGroups { get; set; }

    public int MissingPriceGroups { get; set; }

    public Guid UserId { get; set; }

    public DateTime InsertedAt { get; set; }

    public DateTime UpdatedAt { get; set; }
}

/// <summary>
/// One position of a snapshot: a collection group's fields as captured, keyed by its stable
/// position key. <see cref="CatalogPrintId"/> has no foreign key, so it may name a print a
/// later catalog replacement removed.
/// </summary>
internal sealed class SnapshotPositionRow
{
    public Guid Id { get; set; }

    public string PositionKey { get; set; } = string.Empty;

    public string Game { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string? SetCode { get; set; }

    public string? CollectorNumber { get; set; }

    public Guid? CatalogPrintId { get; set; }

    public string Finish { get; set; } = string.Empty;

    public string Condition { get; set; } = string.Empty;

    public string? Notes { get; set; }

    public int CopyCount { get; set; }

    public string ValuationStatus { get; set; } = string.Empty;

    public decimal? UnitPriceUsd { get; set; }

    public decimal? EstimatedValueUsd { get; set; }

    public Guid SnapshotId { get; set; }

    public DateTime InsertedAt { get; set; }
}

/// <summary>
/// One recorded product event. <see cref="Metadata"/> is the normalized metadata object as
/// JSON text; the column is <c>jsonb</c>.
/// </summary>
internal sealed class ProductEventRow
{
    public Guid Id { get; set; }

    public string EventName { get; set; } = string.Empty;

    public string Surface { get; set; } = string.Empty;

    public string DeviceClass { get; set; } = string.Empty;

    public string? AcquisitionContext { get; set; }

    public string? ValueIntent { get; set; }

    public string Metadata { get; set; } = "{}";

    public Guid UserId { get; set; }

    public DateTime InsertedAt { get; set; }
}

internal static class AnalyticsDbContextOptions
{
    public static void Configure(DbContextOptionsBuilder options, string connectionString)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        options.UseNpgsql(connectionString);
        options.UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking);
        options.EnableDetailedErrors(false);
        options.EnableSensitiveDataLogging(false);
    }
}

internal sealed class AnalyticsDbContextDesignTimeFactory : IDesignTimeDbContextFactory<AnalyticsDbContext>
{
    private const string DesignTimeConnectionString =
        "Host=localhost;Port=55434;Database=grimoire;Username=grimoire";

    public AnalyticsDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<AnalyticsDbContext>();
        AnalyticsDbContextOptions.Configure(options, DesignTimeConnectionString);

        return new AnalyticsDbContext(options.Options);
    }
}
