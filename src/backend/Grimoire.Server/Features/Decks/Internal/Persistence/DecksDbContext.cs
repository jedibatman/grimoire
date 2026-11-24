using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Grimoire.Server.Features.Decks.Internal.Persistence;

/// <summary>
/// The Decks context. It maps the five app-owned tables of the deck shape on the platform
/// connection of the runtime mode (the migration role in <c>migrate</c>, the web role
/// otherwise) and excludes them from EF Core migrations: only <see cref="DeckShapeStep"/>
/// creates or verifies them. It has no migrations of its own and maps no catalog or
/// collection table; Decks reaches those only through the published contracts. The web
/// role holds only <c>SELECT</c> on the two banlist tables, so nothing here writes them.
/// </summary>
internal sealed class DecksDbContext(DbContextOptions<DecksDbContext> options) : DbContext(options)
{
    public const string Schema = "public";

    private const string Timestamp = "timestamp(0) without time zone";
    private const string ShortText = "character varying(255)";

    public DbSet<DeckRow> Decks => Set<DeckRow>();

    public DbSet<DeckEntryRow> DeckEntries => Set<DeckEntryRow>();

    public DbSet<DeckCommanderRow> DeckCommanders => Set<DeckCommanderRow>();

    public DbSet<BanlistSnapshotRow> BanlistSnapshots => Set<BanlistSnapshotRow>();

    public DbSet<BanlistEntryRow> BanlistEntries => Set<BanlistEntryRow>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        modelBuilder.Entity<DeckRow>(entity =>
        {
            entity.ToTable("decks", Schema, static table => table.ExcludeFromMigrations());
            entity.HasKey(deck => deck.Id);
            entity.Property(deck => deck.Id).HasColumnName("id").ValueGeneratedNever();
            entity.Property(deck => deck.Name).HasColumnName("name").HasColumnType(ShortText);
            entity.Property(deck => deck.Format).HasColumnName("format").HasColumnType(ShortText);
            entity.Property(deck => deck.Notes).HasColumnName("notes").HasColumnType("text");
            entity.Property(deck => deck.UserId).HasColumnName("user_id");
            entity.Property(deck => deck.InsertedAt).HasColumnName("inserted_at").HasColumnType(Timestamp);
            entity.Property(deck => deck.UpdatedAt).HasColumnName("updated_at").HasColumnType(Timestamp);
        });

        modelBuilder.Entity<DeckEntryRow>(entity =>
        {
            entity.ToTable("deck_entries", Schema, static table => table.ExcludeFromMigrations());
            entity.HasKey(entry => entry.Id);
            entity.Property(entry => entry.Id).HasColumnName("id").ValueGeneratedNever();
            entity.Property(entry => entry.Section).HasColumnName("section").HasColumnType(ShortText);
            entity.Property(entry => entry.Quantity).HasColumnName("quantity");
            entity.Property(entry => entry.DeckId).HasColumnName("deck_id");
            entity.Property(entry => entry.OracleCardId).HasColumnName("oracle_card_id");
            entity.Property(entry => entry.CatalogPrintId).HasColumnName("catalog_print_id");
            entity.Property(entry => entry.InsertedAt).HasColumnName("inserted_at").HasColumnType(Timestamp);
            entity.Property(entry => entry.UpdatedAt).HasColumnName("updated_at").HasColumnType(Timestamp);
        });

        modelBuilder.Entity<DeckCommanderRow>(entity =>
        {
            entity.ToTable("deck_commanders", Schema, static table => table.ExcludeFromMigrations());
            entity.HasKey(commander => commander.Id);
            entity.Property(commander => commander.Id).HasColumnName("id").ValueGeneratedNever();
            entity.Property(commander => commander.CommanderDesignationId).HasColumnName("commander_designation_id");
            entity.Property(commander => commander.Role).HasColumnName("role").HasColumnType(ShortText);
            entity.Property(commander => commander.Position).HasColumnName("position");
            entity.Property(commander => commander.DeckId).HasColumnName("deck_id");
            entity.Property(commander => commander.OracleCardId).HasColumnName("oracle_card_id");
            entity.Property(commander => commander.CatalogPrintId).HasColumnName("catalog_print_id");
            entity.Property(commander => commander.InsertedAt).HasColumnName("inserted_at").HasColumnType(Timestamp);
            entity.Property(commander => commander.UpdatedAt).HasColumnName("updated_at").HasColumnType(Timestamp);
        });

        modelBuilder.Entity<BanlistSnapshotRow>(entity =>
        {
            entity.ToTable("mtg_banlist_snapshots", Schema, static table => table.ExcludeFromMigrations());
            entity.HasKey(snapshot => snapshot.Id);
            entity.Property(snapshot => snapshot.Id).HasColumnName("id").ValueGeneratedNever();
            entity.Property(snapshot => snapshot.Format).HasColumnName("format").HasColumnType(ShortText);
            entity.Property(snapshot => snapshot.SourceKind).HasColumnName("source_kind").HasColumnType(ShortText);
            entity.Property(snapshot => snapshot.SourceUri).HasColumnName("source_uri").HasColumnType("text");
            entity.Property(snapshot => snapshot.SourceVersion).HasColumnName("source_version").HasColumnType(ShortText);
            entity.Property(snapshot => snapshot.SourceSha256).HasColumnName("source_sha256").HasColumnType(ShortText);
            entity.Property(snapshot => snapshot.EffectiveDate).HasColumnName("effective_date").HasColumnType("date");
            entity.Property(snapshot => snapshot.Status).HasColumnName("status").HasColumnType(ShortText);
            entity.Property(snapshot => snapshot.EntryCount).HasColumnName("entry_count");
            entity.Property(snapshot => snapshot.UnresolvedEntryCount).HasColumnName("unresolved_entry_count");
            entity.Property(snapshot => snapshot.ErrorSummary).HasColumnName("error_summary").HasColumnType("text");
            entity.Property(snapshot => snapshot.IngestedAt).HasColumnName("ingested_at").HasColumnType(Timestamp);
            entity.Property(snapshot => snapshot.InsertedAt).HasColumnName("inserted_at").HasColumnType(Timestamp);
            entity.Property(snapshot => snapshot.UpdatedAt).HasColumnName("updated_at").HasColumnType(Timestamp);
        });

        modelBuilder.Entity<BanlistEntryRow>(entity =>
        {
            entity.ToTable("mtg_banlist_entries", Schema, static table => table.ExcludeFromMigrations());
            entity.HasKey(entry => entry.Id);
            entity.Property(entry => entry.Id).HasColumnName("id").ValueGeneratedNever();
            entity.Property(entry => entry.BanlistSnapshotId).HasColumnName("banlist_snapshot_id");
            entity.Property(entry => entry.Format).HasColumnName("format").HasColumnType(ShortText);
            entity.Property(entry => entry.SourceName).HasColumnName("source_name").HasColumnType("text");
            entity.Property(entry => entry.NormalizedName).HasColumnName("normalized_name").HasColumnType("text");
            entity.Property(entry => entry.RestrictionKind).HasColumnName("restriction_kind").HasColumnType(ShortText);
            entity.Property(entry => entry.ConditionText).HasColumnName("condition_text").HasColumnType("text");
            entity.Property(entry => entry.Category).HasColumnName("category").HasColumnType(ShortText);
            entity.Property(entry => entry.OracleCardId).HasColumnName("oracle_card_id");
            entity.Property(entry => entry.ResolutionStatus).HasColumnName("resolution_status").HasColumnType(ShortText);
            entity.Property(entry => entry.ResolutionNotes).HasColumnName("resolution_notes").HasColumnType("text");
            entity.Property(entry => entry.InsertedAt).HasColumnName("inserted_at").HasColumnType(Timestamp);
            entity.Property(entry => entry.UpdatedAt).HasColumnName("updated_at").HasColumnType(Timestamp);
        });
    }
}

internal static class DecksDbContextOptions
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

internal sealed class DecksDbContextDesignTimeFactory : IDesignTimeDbContextFactory<DecksDbContext>
{
    private const string DesignTimeConnectionString =
        "Host=localhost;Port=55434;Database=grimoire;Username=grimoire";

    public DecksDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<DecksDbContext>();
        DecksDbContextOptions.Configure(options, DesignTimeConnectionString);

        return new DecksDbContext(options.Options);
    }
}
