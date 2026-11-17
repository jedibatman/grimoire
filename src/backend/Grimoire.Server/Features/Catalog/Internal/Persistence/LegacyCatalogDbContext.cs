using Microsoft.EntityFrameworkCore;

namespace Grimoire.Server.Features.Catalog.Internal.Persistence;

internal sealed class LegacyCatalogDbContext(
    DbContextOptions<LegacyCatalogDbContext> options) : DbContext(options)
{
    private const string SaveError =
        "The legacy catalog context is read-only and cannot save changes.";

    public DbSet<LegacyCatalogImport> Imports => Set<LegacyCatalogImport>();

    public DbSet<LegacyCatalogOracleCard> OracleCards => Set<LegacyCatalogOracleCard>();

    public DbSet<LegacyCatalogPrint> Prints => Set<LegacyCatalogPrint>();

    public DbSet<LegacyCatalogSet> Sets => Set<LegacyCatalogSet>();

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
            entity.Property(import => import.SourceKind).HasColumnName("source_kind");
            entity.Property(import => import.Selection).HasColumnName("selection");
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
            entity.Property(card => card.PrintCount).HasColumnName("print_count");
            entity.Property(card => card.StandardFamilyPrintCount)
                .HasColumnName("standard_family_print_count");
            entity.Property(card => card.Payload).HasColumnName("payload").HasColumnType("jsonb");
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
            entity.Property(print => print.Game).HasColumnName("game");
            entity.Property(print => print.Provider).HasColumnName("provider");
            entity.Property(print => print.Name).HasColumnName("name");
            entity.Property(print => print.FaceNames).HasColumnName("face_names");
            entity.Property(print => print.SetCode).HasColumnName("set_code");
            entity.Property(print => print.SetName).HasColumnName("set_name");
            entity.Property(print => print.CollectorNumber).HasColumnName("collector_number");
            entity.Property(print => print.ReleasedAt).HasColumnName("released_at");
            entity.Property(print => print.SetType).HasColumnName("set_type");
            entity.Property(print => print.Layout).HasColumnName("layout");
            entity.Property(print => print.Rarity).HasColumnName("rarity");
            entity.Property(print => print.ScryfallUri).HasColumnName("scryfall_uri");
            entity.Property(print => print.ImageUri).HasColumnName("image_uri");
            entity.Property(print => print.ParentSetCode).HasColumnName("parent_set_code");
            entity.Property(print => print.IconSvgUri).HasColumnName("icon_svg_uri");
            entity.Property(print => print.StandardReleaseRootCode)
                .HasColumnName("standard_release_root_code");
            entity.Property(print => print.IsStandardFamilyPrint)
                .HasColumnName("is_standard_family_print");
            entity.Property(print => print.IsVariation).HasColumnName("is_variation");
            entity.Property(print => print.VariationOfPrintId).HasColumnName("variation_of_print_id");
            entity.Property(print => print.VariationRootPrintId)
                .HasColumnName("variation_root_print_id");
            entity.Property(print => print.PriceUsd).HasColumnName("price_usd").HasColumnType("numeric");
            entity.Property(print => print.PriceUsdFoil)
                .HasColumnName("price_usd_foil")
                .HasColumnType("numeric");
            entity.Property(print => print.PriceUsdEtched)
                .HasColumnName("price_usd_etched")
                .HasColumnType("numeric");
            entity.Property(print => print.PriceEur).HasColumnName("price_eur").HasColumnType("numeric");
            entity.Property(print => print.PriceEurFoil)
                .HasColumnName("price_eur_foil")
                .HasColumnType("numeric");
            entity.Property(print => print.PriceTix).HasColumnName("price_tix").HasColumnType("numeric");
            entity.Property(print => print.IsNonfoilAvailable).HasColumnName("is_nonfoil_available");
            entity.Property(print => print.IsFoilAvailable).HasColumnName("is_foil_available");
            entity.Property(print => print.IsEtchedAvailable).HasColumnName("is_etched_available");
            entity.Property(print => print.Payload).HasColumnName("payload").HasColumnType("jsonb");
            entity.HasOne<LegacyCatalogOracleCard>()
                .WithMany()
                .HasForeignKey(print => print.OracleCardId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<LegacyCatalogSet>(entity =>
        {
            entity.ToTable(
                "catalog_sets",
                "public",
                table => table.ExcludeFromMigrations());
            entity.HasKey(set => set.Code);
            entity.Property(set => set.Code).HasColumnName("code");
            entity.Property(set => set.Name).HasColumnName("name");
            entity.Property(set => set.ReleasedAt).HasColumnName("released_at");
            entity.Property(set => set.IconSvgUri).HasColumnName("icon_svg_uri");
        });
    }
}
