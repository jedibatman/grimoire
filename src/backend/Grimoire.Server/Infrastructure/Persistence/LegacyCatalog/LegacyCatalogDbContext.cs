using Microsoft.EntityFrameworkCore;

namespace Grimoire.Server.Infrastructure.Persistence.LegacyCatalog;

public sealed class LegacyCatalogDbContext(
    DbContextOptions<LegacyCatalogDbContext> options) : DbContext(options)
{
    private const string SaveError =
        "The legacy catalog context is read-only and cannot save changes.";

    public DbSet<LegacyCatalogImport> Imports => Set<LegacyCatalogImport>();

    public DbSet<LegacyCatalogOracleCard> OracleCards => Set<LegacyCatalogOracleCard>();

    public DbSet<LegacyCatalogPrint> Prints => Set<LegacyCatalogPrint>();

    public override int SaveChanges()
    {
        throw new InvalidOperationException(SaveError);
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        throw new InvalidOperationException(SaveError);
    }

    public override Task<int> SaveChangesAsync(
        CancellationToken cancellationToken = default)
    {
        throw new InvalidOperationException(SaveError);
    }

    public override Task<int> SaveChangesAsync(
        bool acceptAllChangesOnSuccess,
        CancellationToken cancellationToken = default)
    {
        throw new InvalidOperationException(SaveError);
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        modelBuilder.Entity<LegacyCatalogImport>(entity =>
        {
            entity.ToTable(
                "catalog_imports",
                "public",
                table => table.ExcludeFromMigrations());
            entity.HasKey(import => import.Id);
            entity.Property(import => import.Id).HasColumnName("id");
            entity.Property(import => import.Game).HasColumnName("game");
            entity.Property(import => import.Provider).HasColumnName("provider");
            entity.Property(import => import.DatasetType).HasColumnName("dataset_type");
            entity.Property(import => import.Status).HasColumnName("status");
            entity.Property(import => import.SetCount).HasColumnName("set_count");
            entity.Property(import => import.FinishedAt).HasColumnName("finished_at");
            entity.Property(import => import.InsertedAt).HasColumnName("inserted_at");
            entity.HasIndex(import => new
            {
                import.Game,
                import.Provider,
                import.DatasetType,
                import.Status
            });
        });

        modelBuilder.Entity<LegacyCatalogOracleCard>(entity =>
        {
            entity.ToTable(
                "catalog_oracle_cards",
                "public",
                table => table.ExcludeFromMigrations());
            entity.HasKey(card => card.Id);
            entity.Property(card => card.Id).HasColumnName("id");
            entity.Property(card => card.Game).HasColumnName("game");
            entity.Property(card => card.Provider).HasColumnName("provider");
            entity.Property(card => card.Name).HasColumnName("name");
            entity.Property(card => card.FaceNames).HasColumnName("face_names");
            entity.Property(card => card.SearchText).HasColumnName("search_text");
            entity.Property(card => card.FeaturedPrintId).HasColumnName("featured_print_id");
            entity.HasIndex(card => new { card.Game, card.Provider, card.Name });
            entity.HasIndex(card => card.SearchText)
                .HasMethod("gin")
                .HasOperators("gin_trgm_ops");
        });

        modelBuilder.Entity<LegacyCatalogPrint>(entity =>
        {
            entity.ToTable(
                "catalog_prints",
                "public",
                table => table.ExcludeFromMigrations());
            entity.HasKey(print => print.Id);
            entity.Property(print => print.Id).HasColumnName("id");
            entity.Property(print => print.OracleCardId).HasColumnName("oracle_card_id");
            entity.Property(print => print.SetCode).HasColumnName("set_code");
            entity.Property(print => print.SetName).HasColumnName("set_name");
            entity.Property(print => print.CollectorNumber).HasColumnName("collector_number");
            entity.Property(print => print.ReleasedAt).HasColumnName("released_at");
            entity.Property(print => print.ImageUri).HasColumnName("image_uri");
            entity.Property(print => print.ScryfallUri).HasColumnName("scryfall_uri");
            entity.HasOne<LegacyCatalogOracleCard>()
                .WithMany()
                .HasForeignKey(print => print.OracleCardId)
                .OnDelete(DeleteBehavior.Cascade);
        });
    }
}
