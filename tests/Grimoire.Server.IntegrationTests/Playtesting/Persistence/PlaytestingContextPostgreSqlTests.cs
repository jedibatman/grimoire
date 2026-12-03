using Grimoire.Server.Features.Playtesting.Internal.Persistence;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.DependencyInjection;
using static Grimoire.Server.IntegrationTests.Playtesting.Persistence.PlaytestingPersistenceTestSupport;
using DeckBanlistEntryRow = Grimoire.Server.Features.Decks.Internal.Persistence.BanlistEntryRow;
using DeckBanlistSnapshotRow = Grimoire.Server.Features.Decks.Internal.Persistence.BanlistSnapshotRow;
using DecksDbContext = Grimoire.Server.Features.Decks.Internal.Persistence.DecksDbContext;

namespace Grimoire.Server.IntegrationTests.Playtesting.Persistence;

/// <summary>
/// The Playtesting context: it maps exactly the two ruleset tables, the rule text table, and the two banlist tables,
/// the banlist columns exactly as the Decks context maps them, every table excluded from EF
/// Core migrations; it binds to the runtime mode's connection; and, behind the verified marker,
/// the web role inserts and reads ruleset rows and inserts banlist rows through it.
/// </summary>
[Collection(PlaytestingPersistencePostgreSqlTestGroup.Name)]
public sealed class PlaytestingContextPostgreSqlTests(PostgreSqlFixture fixture)
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    /// <summary>
    /// The model maps exactly five tables in <c>public</c>, each excluded from migrations, with
    /// only the three in-shape cascades as relationships and no navigation.
    /// </summary>
    [Fact]
    public void TheContextMapsExactlyTheFiveTables()
    {
        var model = BuildModel<PlaytestingDbContext>();

        Assert.Equal(
            ["mtg_banlist_entries", "mtg_banlist_snapshots", "mtg_rule_entries", "mtg_rule_texts", "mtg_rulesets"],
            model.GetEntityTypes().Select(static entity => entity.GetTableName()).Order(StringComparer.Ordinal));
        Assert.All(model.GetEntityTypes(), static entity =>
        {
            Assert.Equal("public", entity.GetSchema());
            Assert.True(entity.IsTableExcludedFromMigrations());
            Assert.All(entity.GetKeys().SelectMany(static key => key.Properties), static key =>
                Assert.Equal(Microsoft.EntityFrameworkCore.Metadata.ValueGenerated.Never, key.ValueGenerated));
            Assert.Empty(entity.GetNavigations());
        });
        Assert.Equal(
            [
                "mtg_banlist_entries.banlist_snapshot_id->mtg_banlist_snapshots:Cascade:mtg_banlist_entries_banlist_snapshot_id_fkey",
                "mtg_rule_entries.ruleset_id->mtg_rulesets:Cascade:mtg_rule_entries_ruleset_id_fkey",
                "mtg_rule_texts.ruleset_id->mtg_rulesets:Cascade:mtg_rule_texts_ruleset_id_fkey"
            ],
            model.GetEntityTypes()
                .SelectMany(static entity => entity.GetForeignKeys())
                .Select(static key =>
                    $"{key.DeclaringEntityType.GetTableName()}.{string.Join(",", key.Properties.Select(static property => property.GetColumnName()))}" +
                    $"->{key.PrincipalEntityType.GetTableName()}:{key.DeleteBehavior}:{key.GetConstraintName()}")
                .Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// Every ruleset column of the manifest is mapped once, with its type, and nothing else.
    /// </summary>
    [Fact]
    public void TheRulesetEntitiesMapEveryManifestColumn()
    {
        var model = BuildModel<PlaytestingDbContext>();
        var expected = RulesShape.Manifest.Shape.Columns
            .Select(static column => $"{column.Table}.{column.Name}")
            .Order(StringComparer.Ordinal);

        Assert.Equal(
            expected,
            new[] { typeof(RulesetRow), typeof(RuleEntryRow) }
                .SelectMany(type => Columns(model, type).Select(column => $"{model.FindEntityType(type)!.GetTableName()}.{column.Name}"))
                .Order(StringComparer.Ordinal));
        Assert.Equal(
            "character varying(255)",
            Column(model, typeof(RulesetRow), "source_sha256").Type);
        Assert.Equal("timestamp(0) without time zone", Column(model, typeof(RuleEntryRow), "inserted_at").Type);
        Assert.Equal("date", Column(model, typeof(RulesetRow), "effective_date").Type);
        Assert.Equal("text", Column(model, typeof(RuleEntryRow), "title").Type);
    }

    /// <summary>Every rule text column of its manifest is mapped once, with its type and nullability, and nothing else.</summary>
    [Fact]
    public void TheRuleTextEntityMapsEveryManifestColumn()
    {
        var model = BuildModel<PlaytestingDbContext>();

        Assert.Equal(
            RulesTextShape.Manifest.Shape.Columns
                .Select(static column => $"{column.Name}:{column.NotNull}")
                .Order(StringComparer.Ordinal),
            Columns(model, typeof(RuleTextRow))
                .Select(static column => $"{column.Name}:{!column.Nullable}")
                .Order(StringComparer.Ordinal));
        Assert.Equal("jsonb", Column(model, typeof(RuleTextRow), "examples").Type);
        Assert.Equal("text", Column(model, typeof(RuleTextRow), "body").Type);
        Assert.Equal("character varying(255)", Column(model, typeof(RuleTextRow), "number").Type);
        Assert.Equal("timestamp(0) without time zone", Column(model, typeof(RuleTextRow), "inserted_at").Type);
    }

    /// <summary>The two banlist entity types map the same columns, types, and nullability as the Decks context's.</summary>
    [Theory]
    [InlineData(typeof(BanlistSnapshotRow), typeof(DeckBanlistSnapshotRow))]
    [InlineData(typeof(BanlistEntryRow), typeof(DeckBanlistEntryRow))]
    public void TheBanlistEntitiesMapLikeTheDecksContext(Type playtesting, Type decks)
    {
        var playtestingModel = BuildModel<PlaytestingDbContext>();
        var decksModel = BuildModel<DecksDbContext>();

        Assert.Equal(
            decksModel.FindEntityType(decks)!.GetTableName(),
            playtestingModel.FindEntityType(playtesting)!.GetTableName());
        Assert.Equal(
            Columns(decksModel, decks).Select(static column => column.ToString()),
            Columns(playtestingModel, playtesting).Select(static column => column.ToString()));
    }

    /// <summary>The context binds to the migration role in <c>migrate</c> and to the web role otherwise.</summary>
    [Theory]
    [InlineData(RuntimeMode.Migrate, PostgreSqlFixture.MigratorRole)]
    [InlineData(RuntimeMode.PromoteAdmin, PostgreSqlFixture.WebRole)]
    [InlineData(RuntimeMode.Web, PostgreSqlFixture.WebRole)]
    public async Task TheContextBindsToTheRuntimeModesConnection(RuntimeMode mode, string role)
    {
        await fixture.ResetAsync(Cancellation);
        await MigrateAsync(fixture, Cancellation);
        await using var services = CreateServices(fixture, mode);
        await using var context = await services.GetRequiredService<IDbContextFactory<PlaytestingDbContext>>()
            .CreateDbContextAsync(Cancellation);

        var user = await context.Database.SqlQueryRaw<string>("SELECT current_user::text AS \"Value\"").SingleAsync(Cancellation);

        Assert.Equal(role, user);
    }

    /// <summary>
    /// Behind the verified marker, the web role inserts a ruleset with its entries and text and a
    /// banlist snapshot with its entry through the context, and every stored ruleset value comes
    /// back unchanged.
    /// </summary>
    [Fact]
    public async Task TheWebRoleInsertsThroughTheContext()
    {
        await fixture.ResetAsync(Cancellation);
        await MigrateAsync(fixture, Cancellation);
        await using var guarded = await CreateGuardedAsync(fixture, Cancellation);
        var contexts = guarded.GetRequiredService<IDbContextFactory<PlaytestingDbContext>>();
        var at = new DateTime(2026, 11, 20, 10, 5, 0, DateTimeKind.Unspecified);
        var ruleset = new RulesetRow
        {
            Id = LatestRuleset,
            RulesVersion = "rules-latest",
            EffectiveDate = new DateOnly(2026, 11, 14),
            SourceKind = "file",
            SourceUri = "rules.txt",
            SourceSha256 = new string('b', 64),
            ParserVersion = "structural-v1",
            Status = "failed",
            RuleCount = 0,
            HeadingCount = 0,
            ErrorSummary = "no_rule_entries",
            IngestedAt = at,
            InsertedAt = at,
            UpdatedAt = at
        };
        var entry = new RuleEntryRow
        {
            Id = Guid.Parse("c2000000-0000-4000-8000-000000000001"),
            RulesetId = LatestRuleset,
            Number = "100.1a",
            ParentNumber = "100.1",
            Title = null,
            Depth = 2,
            OrderIndex = 7,
            EntryDigest = new string('d', 64),
            InsertedAt = at,
            UpdatedAt = at
        };
        var text = new RuleTextRow
        {
            Id = Guid.Parse("c4000000-0000-4000-8000-000000000001"),
            RulesetId = LatestRuleset,
            Number = "100.1a",
            Body = "Synthetic placeholder text.\nA synthetic continuation line.",
            Examples = """["Example: A synthetic example."]""",
            InsertedAt = at
        };
        var snapshotId = Guid.Parse("c3000000-0000-4000-8000-000000000001");

        await using (var context = await contexts.CreateDbContextAsync(Cancellation))
        {
            context.Rulesets.Add(ruleset);
            context.RuleEntries.Add(entry);
            context.RuleTexts.Add(text);
            context.BanlistSnapshots.Add(new BanlistSnapshotRow
            {
                Id = snapshotId,
                Format = "commander",
                SourceKind = "manual",
                SourceUri = "manual",
                SourceVersion = "version",
                SourceSha256 = new string('e', 64),
                EffectiveDate = null,
                Status = "completed",
                EntryCount = 1,
                UnresolvedEntryCount = 1,
                IngestedAt = at,
                InsertedAt = at,
                UpdatedAt = at
            });
            context.BanlistEntries.Add(new BanlistEntryRow
            {
                Id = Guid.Parse("c3000000-0000-4000-8000-000000000002"),
                BanlistSnapshotId = snapshotId,
                Format = "commander",
                SourceName = "Probe Card",
                NormalizedName = "probe card",
                RestrictionKind = "banned",
                ResolutionStatus = "unresolved",
                InsertedAt = at,
                UpdatedAt = at
            });
            await context.SaveChangesAsync(Cancellation);
        }

        await using (var context = await contexts.CreateDbContextAsync(Cancellation))
        {
            var storedRuleset = await context.Rulesets.SingleAsync(Cancellation);
            var storedEntry = await context.RuleEntries.SingleAsync(Cancellation);
            Assert.Equivalent(ruleset, storedRuleset, strict: true);
            Assert.Equivalent(entry, storedEntry, strict: true);
            Assert.Equivalent(text, await context.RuleTexts.SingleAsync(Cancellation), strict: true);
        }

        Assert.Equal(
            "commander|1|1|probe card|unresolved",
            await fixture.ScalarAdminAsync<string>(
                """
                SELECT s.format || '|' || s.entry_count || '|' || s.unresolved_entry_count || '|' || e.normalized_name || '|' || e.resolution_status
                FROM public.mtg_banlist_snapshots AS s
                JOIN public.mtg_banlist_entries AS e ON e.banlist_snapshot_id = s.id
                """,
                Cancellation));
    }

    private static IModel BuildModel<TContext>()
        where TContext : DbContext
    {
        var builder = new DbContextOptionsBuilder<TContext>();
        builder.UseNpgsql("Host=model.invalid;Database=model");
        using var context = (TContext)Activator.CreateInstance(typeof(TContext), builder.Options)!;

        // The design-time model keeps the migration exclusions the runtime model drops.
        return context.GetService<IDesignTimeModel>().Model;
    }

    private static IEnumerable<MappedColumn> Columns(IModel model, Type entityType)
    {
        var entity = model.FindEntityType(entityType)!;
        var table = StoreObjectIdentifier.Table(entity.GetTableName()!, entity.GetSchema());
        return entity.GetProperties()
            .Select(property => new MappedColumn(property.GetColumnName(table)!, property.GetColumnType(table), property.IsNullable))
            .OrderBy(static column => column.Name, StringComparer.Ordinal);
    }

    private static MappedColumn Column(IModel model, Type entityType, string name) =>
        Columns(model, entityType).Single(column => column.Name == name);

    private sealed record MappedColumn(string Name, string Type, bool Nullable);
}
