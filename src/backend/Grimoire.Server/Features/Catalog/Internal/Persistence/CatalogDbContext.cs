using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Grimoire.Server.Features.Catalog.Internal.Persistence;

/// <summary>
/// The Catalog context (design Decision 4). It maps the six target-owned catalog
/// tables in <c>public</c> on the target platform connection of the runtime mode, and
/// excludes every one of them from EF Core migrations: only <see cref="CatalogShapeStep"/>
/// creates, upgrades, or verifies them. It has no migrations of its own.
/// </summary>
internal sealed class CatalogDbContext(DbContextOptions<CatalogDbContext> options) : DbContext(options)
{
    public const string Schema = "public";

    public DbSet<CatalogImportRow> Imports => Set<CatalogImportRow>();

    public DbSet<CatalogSetRow> Sets => Set<CatalogSetRow>();

    public DbSet<CatalogOracleCardRow> OracleCards => Set<CatalogOracleCardRow>();

    public DbSet<CatalogPrintRow> Prints => Set<CatalogPrintRow>();

    public DbSet<CatalogPricingRefreshRow> PricingRefreshes => Set<CatalogPricingRefreshRow>();

    public DbSet<CatalogRefreshSignalEvaluationRow> RefreshSignalEvaluations =>
        Set<CatalogRefreshSignalEvaluationRow>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        modelBuilder.Entity<CatalogImportRow>(entity =>
        {
            Table(entity, "catalog_imports");
            entity.HasKey(import => import.Id);
        });

        modelBuilder.Entity<CatalogSetRow>(entity =>
        {
            Table(entity, "catalog_sets");
            entity.HasKey(set => set.Code);
        });

        modelBuilder.Entity<CatalogOracleCardRow>(entity =>
        {
            Table(entity, "catalog_oracle_cards");
            entity.HasKey(card => card.Id);
        });

        modelBuilder.Entity<CatalogPrintRow>(entity =>
        {
            Table(entity, "catalog_prints");
            entity.HasKey(print => print.Id);
            entity.HasOne<CatalogOracleCardRow>()
                .WithMany()
                .HasForeignKey(print => print.OracleCardId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<CatalogPricingRefreshRow>(entity =>
        {
            Table(entity, "catalog_pricing_refreshes");
            entity.HasKey(refresh => refresh.Id);
        });

        modelBuilder.Entity<CatalogRefreshSignalEvaluationRow>(entity =>
        {
            Table(entity, "catalog_refresh_signal_evaluations");
            entity.HasKey(evaluation => evaluation.Id);
        });

        // Every column is the snake-case form of its property, with the Phoenix
        // column types the value conversions depend on.
        foreach (var entityType in modelBuilder.Model.GetEntityTypes())
        {
            foreach (var property in entityType.GetProperties())
            {
                property.SetColumnName(SnakeCase(property.Name));

                var type = Nullable.GetUnderlyingType(property.ClrType) ?? property.ClrType;
                if (type == typeof(DateTime))
                {
                    property.SetColumnType("timestamp(0) without time zone");
                }
                else if (type == typeof(decimal))
                {
                    property.SetColumnType("numeric");
                }
                else if (property.Name == nameof(CatalogPrintRow.Payload))
                {
                    property.SetColumnType("jsonb");
                }
            }
        }
    }

    private static void Table<T>(Microsoft.EntityFrameworkCore.Metadata.Builders.EntityTypeBuilder<T> entity, string name)
        where T : class
    {
        entity.ToTable(name, Schema, static table => table.ExcludeFromMigrations());
    }

    internal static string SnakeCase(string name)
    {
        var builder = new StringBuilder(name.Length + 8);
        for (var index = 0; index < name.Length; index++)
        {
            var character = name[index];
            if (char.IsUpper(character))
            {
                if (index > 0)
                {
                    builder.Append('_');
                }

                builder.Append(char.ToLowerInvariant(character));
            }
            else
            {
                builder.Append(character);
            }
        }

        return builder.ToString();
    }
}

internal static class CatalogDbContextOptions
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

internal sealed class CatalogDbContextDesignTimeFactory : IDesignTimeDbContextFactory<CatalogDbContext>
{
    private const string DesignTimeConnectionString =
        "Host=localhost;Port=55433;Database=grimoire_target;Username=grimoire";

    public CatalogDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<CatalogDbContext>();
        CatalogDbContextOptions.Configure(options, DesignTimeConnectionString);

        return new CatalogDbContext(options.Options);
    }
}
