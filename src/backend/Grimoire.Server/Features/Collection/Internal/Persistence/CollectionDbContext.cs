using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Grimoire.Server.Features.Collection.Internal.Persistence;

/// <summary>
/// The Collection context (design Decision 3). It maps the target-owned
/// <c>public.cards</c> on the target platform connection of the runtime mode and excludes it
/// from EF Core migrations: only <see cref="CollectionShapeStep"/> creates or verifies it.
/// It has no migrations of its own and maps no catalog table; Collection reads the catalog
/// only through the published Catalog contracts.
/// </summary>
internal sealed class CollectionDbContext(DbContextOptions<CollectionDbContext> options) : DbContext(options)
{
    public const string Schema = "public";

    public DbSet<CollectionCardRow> Cards => Set<CollectionCardRow>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        modelBuilder.Entity<CollectionCardRow>(entity =>
        {
            entity.ToTable("cards", Schema, static table => table.ExcludeFromMigrations());
            entity.HasKey(card => card.Id);
            entity.Property(card => card.Id).HasColumnName("id").ValueGeneratedNever();
            entity.Property(card => card.Game).HasColumnName("game").HasColumnType("character varying(255)");
            entity.Property(card => card.Name).HasColumnName("name").HasColumnType("character varying(255)");
            entity.Property(card => card.SetCode).HasColumnName("set_code").HasColumnType("character varying(255)");
            entity.Property(card => card.CollectorNumber).HasColumnName("collector_number").HasColumnType("character varying(255)");
            entity.Property(card => card.Quantity).HasColumnName("quantity");
            entity.Property(card => card.Condition).HasColumnName("condition").HasColumnType("character varying(255)");
            entity.Property(card => card.Notes).HasColumnName("notes").HasColumnType("character varying(255)");
            entity.Property(card => card.UserId).HasColumnName("user_id");
            entity.Property(card => card.InsertedAt).HasColumnName("inserted_at").HasColumnType("timestamp(0) without time zone");
            entity.Property(card => card.UpdatedAt).HasColumnName("updated_at").HasColumnType("timestamp(0) without time zone");
            entity.Property(card => card.CatalogPrintId).HasColumnName("catalog_print_id");
            entity.Property(card => card.Finish).HasColumnName("finish").HasColumnType("character varying(255)");
        });
    }
}

/// <summary>
/// One copy row of <c>public.cards</c>. Phoenix stores one row per copy with
/// <c>quantity = 1</c>; a group is the rows sharing the owner and the eight grouping fields.
/// Timestamps hold UTC as <c>timestamp(0) without time zone</c>.
/// </summary>
internal sealed class CollectionCardRow
{
    public Guid Id { get; set; }

    public string Game { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string? SetCode { get; set; }

    public string? CollectorNumber { get; set; }

    public int Quantity { get; set; }

    public string Condition { get; set; } = string.Empty;

    public string? Notes { get; set; }

    public Guid UserId { get; set; }

    public DateTime InsertedAt { get; set; }

    public DateTime UpdatedAt { get; set; }

    public Guid? CatalogPrintId { get; set; }

    public string Finish { get; set; } = string.Empty;
}

internal static class CollectionDbContextOptions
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

internal sealed class CollectionDbContextDesignTimeFactory : IDesignTimeDbContextFactory<CollectionDbContext>
{
    private const string DesignTimeConnectionString =
        "Host=localhost;Port=55433;Database=grimoire_target;Username=grimoire";

    public CollectionDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<CollectionDbContext>();
        CollectionDbContextOptions.Configure(options, DesignTimeConnectionString);

        return new CollectionDbContext(options.Options);
    }
}
