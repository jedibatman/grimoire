using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Grimoire.Server.Features.Playtesting.Internal.Persistence;

/// <summary>
/// The Playtesting context. It maps exactly five tables on the platform connection of the
/// runtime mode (the migration role in <c>migrate</c>, the web role otherwise) and excludes
/// them all from EF Core migrations: the two ruleset tables, which only
/// <see cref="RulesShapeStep"/> creates or verifies, the rule text table, which only
/// <see cref="RulesTextShapeStep"/> creates or verifies, and the two banlist tables, which the
/// deck shape owns and Playtesting only inserts into. It has no migrations of its own and maps
/// no deck or catalog table; every banlist read goes through the published Decks reader. The
/// three in-shape foreign keys are mapped, without navigations, so one <c>SaveChanges</c>
/// inserts a ruleset before its entries and text rows and a snapshot before its entries.
/// </summary>
internal sealed class PlaytestingDbContext(DbContextOptions<PlaytestingDbContext> options) : DbContext(options)
{
    public const string Schema = "public";

    private const string Timestamp = "timestamp(0) without time zone";
    private const string ShortText = "character varying(255)";

    public DbSet<RulesetRow> Rulesets => Set<RulesetRow>();

    public DbSet<RuleEntryRow> RuleEntries => Set<RuleEntryRow>();

    /// <summary>Read and insert only: rows are never changed or removed.</summary>
    public DbSet<RuleTextRow> RuleTexts => Set<RuleTextRow>();

    /// <summary>Insert only: rows are added and saved, never queried, changed, or removed.</summary>
    public DbSet<BanlistSnapshotRow> BanlistSnapshots => Set<BanlistSnapshotRow>();

    /// <summary>Insert only: rows are added and saved, never queried, changed, or removed.</summary>
    public DbSet<BanlistEntryRow> BanlistEntries => Set<BanlistEntryRow>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        modelBuilder.Entity<RulesetRow>(entity =>
        {
            entity.ToTable("mtg_rulesets", Schema, static table => table.ExcludeFromMigrations());
            entity.HasKey(ruleset => ruleset.Id);
            entity.Property(ruleset => ruleset.Id).HasColumnName("id").ValueGeneratedNever();
            entity.Property(ruleset => ruleset.RulesVersion).HasColumnName("rules_version").HasColumnType(ShortText);
            entity.Property(ruleset => ruleset.EffectiveDate).HasColumnName("effective_date").HasColumnType("date");
            entity.Property(ruleset => ruleset.SourceKind).HasColumnName("source_kind").HasColumnType(ShortText);
            entity.Property(ruleset => ruleset.SourceUri).HasColumnName("source_uri").HasColumnType("text");
            entity.Property(ruleset => ruleset.SourceSha256).HasColumnName("source_sha256").HasColumnType(ShortText);
            entity.Property(ruleset => ruleset.ParserVersion).HasColumnName("parser_version").HasColumnType(ShortText);
            entity.Property(ruleset => ruleset.Status).HasColumnName("status").HasColumnType(ShortText);
            entity.Property(ruleset => ruleset.RuleCount).HasColumnName("rule_count");
            entity.Property(ruleset => ruleset.HeadingCount).HasColumnName("heading_count");
            entity.Property(ruleset => ruleset.ErrorSummary).HasColumnName("error_summary").HasColumnType("text");
            entity.Property(ruleset => ruleset.IngestedAt).HasColumnName("ingested_at").HasColumnType(Timestamp);
            entity.Property(ruleset => ruleset.InsertedAt).HasColumnName("inserted_at").HasColumnType(Timestamp);
            entity.Property(ruleset => ruleset.UpdatedAt).HasColumnName("updated_at").HasColumnType(Timestamp);
        });

        modelBuilder.Entity<RuleEntryRow>(entity =>
        {
            entity.ToTable("mtg_rule_entries", Schema, static table => table.ExcludeFromMigrations());
            entity.HasKey(entry => entry.Id);
            entity.Property(entry => entry.Id).HasColumnName("id").ValueGeneratedNever();
            entity.Property(entry => entry.RulesetId).HasColumnName("ruleset_id");
            entity.Property(entry => entry.Number).HasColumnName("number").HasColumnType(ShortText);
            entity.Property(entry => entry.ParentNumber).HasColumnName("parent_number").HasColumnType(ShortText);
            entity.Property(entry => entry.Title).HasColumnName("title").HasColumnType("text");
            entity.Property(entry => entry.Depth).HasColumnName("depth");
            entity.Property(entry => entry.OrderIndex).HasColumnName("order_index");
            entity.Property(entry => entry.EntryDigest).HasColumnName("entry_digest").HasColumnType(ShortText);
            entity.Property(entry => entry.InsertedAt).HasColumnName("inserted_at").HasColumnType(Timestamp);
            entity.Property(entry => entry.UpdatedAt).HasColumnName("updated_at").HasColumnType(Timestamp);
            entity.HasOne<RulesetRow>()
                .WithMany()
                .HasForeignKey(entry => entry.RulesetId)
                .HasConstraintName("mtg_rule_entries_ruleset_id_fkey")
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<RuleTextRow>(entity =>
        {
            entity.ToTable("mtg_rule_texts", Schema, static table => table.ExcludeFromMigrations());
            entity.HasKey(text => text.Id);
            entity.Property(text => text.Id).HasColumnName("id").ValueGeneratedNever();
            entity.Property(text => text.RulesetId).HasColumnName("ruleset_id");
            entity.Property(text => text.Number).HasColumnName("number").HasColumnType(ShortText);
            entity.Property(text => text.Body).HasColumnName("body").HasColumnType("text");
            entity.Property(text => text.Examples).HasColumnName("examples").HasColumnType("jsonb");
            entity.Property(text => text.InsertedAt).HasColumnName("inserted_at").HasColumnType(Timestamp);
            entity.HasOne<RulesetRow>()
                .WithMany()
                .HasForeignKey(text => text.RulesetId)
                .HasConstraintName("mtg_rule_texts_ruleset_id_fkey")
                .OnDelete(DeleteBehavior.Cascade);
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
            entity.HasOne<BanlistSnapshotRow>()
                .WithMany()
                .HasForeignKey(entry => entry.BanlistSnapshotId)
                .HasConstraintName("mtg_banlist_entries_banlist_snapshot_id_fkey")
                .OnDelete(DeleteBehavior.Cascade);
        });
    }
}

internal static class PlaytestingDbContextOptions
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

internal sealed class PlaytestingDbContextDesignTimeFactory : IDesignTimeDbContextFactory<PlaytestingDbContext>
{
    private const string DesignTimeConnectionString =
        "Host=localhost;Port=55434;Database=grimoire;Username=grimoire";

    public PlaytestingDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<PlaytestingDbContext>();
        PlaytestingDbContextOptions.Configure(options, DesignTimeConnectionString);

        return new PlaytestingDbContext(options.Options);
    }
}
