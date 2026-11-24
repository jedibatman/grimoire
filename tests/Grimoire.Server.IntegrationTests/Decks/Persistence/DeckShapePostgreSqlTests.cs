using Grimoire.Server.Features.Catalog.Internal.Persistence;
using Grimoire.Server.Features.Collection.Internal.Persistence;
using Grimoire.Server.Features.Decks.Internal.Persistence;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.Infrastructure.Persistence.Database;
using Grimoire.Server.Infrastructure.Persistence.Schema;
using Grimoire.Server.IntegrationTests.Diagnostics;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using static Grimoire.Server.IntegrationTests.Decks.Persistence.DecksPersistenceTestSupport;

namespace Grimoire.Server.IntegrationTests.Decks.Persistence;

/// <summary>
/// The <c>migrate</c> deck shape step and its grants and facts, through the production
/// <c>migrate</c> against a real PostgreSQL 16 server: create, exact verify with rows, every
/// refusal by object class and by ownership, the step order, the shape events, and the web
/// role's privileges on the five tables while no Commander rules shape step is registered.
/// </summary>
[Collection(DecksPersistencePostgreSqlTestGroup.Name)]
public sealed class DeckShapePostgreSqlTests(PostgreSqlFixture fixture)
{
    private static readonly Guid Owner = Guid.Parse("d0000000-0000-4000-8000-000000000001");
    private static readonly Guid Deck = Guid.Parse("d1000000-0000-4000-8000-000000000001");
    private const string LightningBolt = "4457ed35-7c10-48c8-9776-456485fdf070";
    private const string SolRing = "6ad8011d-3471-4369-9d68-b264cc027487";

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    // Create and verify.

    [Fact]
    public async Task CleanDatabaseGetsTheV1ShapeAndIsStamped()
    {
        await fixture.ResetAsync(Cancellation);
        using var logs = new TestLogCollectorProvider();

        await fixture.MigrateAsync(Cancellation, logs: logs);

        Assert.Equal("v1", DeckShape.ManifestVersion);
        Assert.Equal("v1", (await ReadShapeRowAsync())!.Value.Version);
        Assert.Null(await MismatchAsync());
        Assert.Equal(
            DeckShape.Manifest.Lines.Order(StringComparer.Ordinal),
            (await ProjectDecksAsync()).Order(StringComparer.Ordinal));
        Assert.Equal(
            Enumerable.Repeat(PostgreSqlFixture.MigratorRole, 5),
            await OwnersAsync());

        var created = Assert.Single(logs.Entries, static entry => entry.EventId.Id == 1800);
        Assert.Equal(
            ("DeckShapeCreated", "lifecycle", "migrate", "created", "v1"),
            (created.EventId.Name, created.Properties["traceId"] as string, created.Properties["route"] as string,
                created.Properties["outcome"] as string, created.Properties["manifestVersion"] as string));
        Assert.IsType<double>(created.Properties["elapsedMs"]);
        Assert.DoesNotContain(logs.Entries, static entry => entry.EventId.Id is 1801 or 1802 or 1803);
        AssertNoCredentials(fixture, created);
    }

    /// <summary>
    /// The manifest declares every foreign key and delete action, both partial unique indexes
    /// on <c>deck_entries</c>, and the named constraints and indexes the import map and the
    /// catalog-replacement collision rely on.
    /// </summary>
    [Fact]
    public void TheManifestDeclaresTheForeignKeysAndPartialIndexes()
    {
        var foreignKeys = DeckShape.Manifest.Shape.Constraints
            .Where(static constraint => constraint.Type == "f")
            .Select(static constraint => $"{constraint.Table}.{string.Join(",", constraint.Columns)}->{constraint.ReferencedTable}:{constraint.OnDelete}")
            .Order(StringComparer.Ordinal);
        Assert.Equal(
            [
                "deck_commanders.catalog_print_id->catalog_prints:n",
                "deck_commanders.deck_id->decks:c",
                "deck_commanders.oracle_card_id->catalog_oracle_cards:c",
                "deck_entries.catalog_print_id->catalog_prints:n",
                "deck_entries.deck_id->decks:c",
                "deck_entries.oracle_card_id->catalog_oracle_cards:c",
                "decks.user_id->users:c",
                "mtg_banlist_entries.banlist_snapshot_id->mtg_banlist_snapshots:c",
                "mtg_banlist_entries.oracle_card_id->catalog_oracle_cards:n"
            ],
            foreignKeys);

        var partial = DeckShape.Manifest.Shape.Indexes
            .Where(static index => index.Predicate is not null)
            .ToDictionary(static index => index.Name, static index => (index.Unique, index.Predicate), StringComparer.Ordinal);
        Assert.Equal(
            (true, "catalog_print_id IS NULL"),
            partial["deck_entries_deck_id_section_oracle_card_id_index"]);
        Assert.Equal(
            (true, "catalog_print_id IS NOT NULL"),
            partial["deck_entries_exact_print_unique_index"]);
        Assert.Equal(2, partial.Count);
        Assert.Empty(DeckShape.Manifest.Shape.Extensions);
        Assert.Equal(
            ["public.deck_commanders", "public.deck_entries", "public.decks", "public.mtg_banlist_entries", "public.mtg_banlist_snapshots"],
            DeckShape.Manifest.Shape.QualifiedTableNames);
        Assert.DoesNotContain(DeckShape.Manifest.Shape.Tables, static table => table.Name.StartsWith("mtg_rule", StringComparison.Ordinal));
    }

    /// <summary>
    /// A second run on a database whose five tables hold rows verifies them without DDL, keeps
    /// every row, leaves the <c>decks</c> row and its stamp as they were, and logs <c>1801</c>.
    /// </summary>
    [Fact]
    public async Task ASecondRunVerifiesTheShapeAndKeepsEveryRow()
    {
        await fixture.ResetAsync(Cancellation);
        await fixture.MigrateAsync(Cancellation);
        await LoadBanlistsAsync(fixture, Cancellation);
        await InsertDeckRowsAsync();
        var rows = await DeckRowDigestAsync(fixture, Cancellation);
        var row = await ReadShapeRowAsync();
        var shape = await ProjectDecksAsync();
        using var logs = new TestLogCollectorProvider();

        await fixture.MigrateAsync(Cancellation, logs: logs);

        Assert.Equal(rows, await DeckRowDigestAsync(fixture, Cancellation));
        Assert.Equal(row, await ReadShapeRowAsync());
        Assert.Equal(shape.Order(StringComparer.Ordinal), (await ProjectDecksAsync()).Order(StringComparer.Ordinal));
        var counts = new List<long>();
        foreach (var table in new[] { "decks", "deck_entries", "deck_commanders", "mtg_banlist_snapshots", "mtg_banlist_entries" })
        {
            counts.Add(await CountAsync(table));
        }

        Assert.Equal([1L, 2L, 1L, 5L, 8L], counts);
        var verified = Assert.Single(logs.Entries, static entry => entry.EventId.Id == 1801);
        Assert.Equal(
            ("DeckShapeVerified", "verified", "v1"),
            (verified.EventId.Name, verified.Properties["outcome"] as string, verified.Properties["manifestVersion"] as string));
        Assert.IsType<double>(verified.Properties["elapsedMs"]);
        Assert.DoesNotContain(logs.Entries, static entry => entry.EventId.Id == 1800);
        AssertNoRowData(logs);
    }

    /// <summary>A missing <c>decks</c> row on a verified database is stamped again.</summary>
    [Fact]
    public async Task AMissingRowOnVerifiedTablesIsRestamped()
    {
        await fixture.ResetAsync(Cancellation);
        await fixture.MigrateAsync(Cancellation);
        await SetDecksRowAsync(fixture, null, Cancellation);

        await fixture.MigrateAsync(Cancellation);

        Assert.Equal("v1", (await ReadShapeRowAsync())!.Value.Version);
    }

    // Refusals.

    public static TheoryData<string> PartialSets() => new()
    {
        "DROP TABLE public.mtg_banlist_entries;",
        "DROP TABLE public.mtg_banlist_entries, public.mtg_banlist_snapshots;",
        "DROP TABLE public.deck_commanders;",
        "DROP TABLE public.deck_entries, public.deck_commanders, public.mtg_banlist_entries, public.mtg_banlist_snapshots;"
    };

    /// <summary>
    /// Some but not all of the five tables is refused as <c>table</c> before grants, changes
    /// nothing, and is diagnosed by one <c>1802</c> event.
    /// </summary>
    [Theory]
    [MemberData(nameof(PartialSets))]
    public async Task APartialTableSetIsRefusedWithoutChanges(string dropSql)
    {
        await fixture.ResetAsync(Cancellation);
        await fixture.MigrateAsync(Cancellation);
        await fixture.ExecuteMigratorAsync(dropSql, Cancellation);
        await AssertRefusedWithoutChangesAsync(DeckShapeStep.ShapeMismatchReason, "table");
    }

    public static TheoryData<string, string> Mismatches() => new()
    {
        {
            """
            ALTER TABLE public.deck_entries DROP CONSTRAINT deck_entries_oracle_card_id_fkey;
            ALTER TABLE public.deck_entries ADD CONSTRAINT deck_entries_oracle_card_id_fkey
                FOREIGN KEY (oracle_card_id) REFERENCES public.catalog_oracle_cards(id) ON DELETE RESTRICT;
            """,
            "constraint"
        },
        {
            """
            ALTER TABLE public.deck_commanders DROP CONSTRAINT deck_commanders_catalog_print_id_fkey;
            ALTER TABLE public.deck_commanders ADD CONSTRAINT deck_commanders_catalog_print_id_fkey
                FOREIGN KEY (catalog_print_id) REFERENCES public.catalog_prints(id) ON DELETE CASCADE;
            """,
            "constraint"
        },
        {
            """
            ALTER TABLE public.mtg_banlist_entries DROP CONSTRAINT mtg_banlist_entries_oracle_card_id_fkey;
            ALTER TABLE public.mtg_banlist_entries ADD CONSTRAINT mtg_banlist_entries_oracle_card_id_fkey
                FOREIGN KEY (oracle_card_id) REFERENCES public.catalog_oracle_cards(id) ON DELETE CASCADE;
            """,
            "constraint"
        },
        { "ALTER TABLE public.decks DROP CONSTRAINT decks_user_id_fkey;", "constraint" },
        { "ALTER TABLE public.deck_entries DROP CONSTRAINT deck_entries_quantity_must_be_positive;", "constraint" },
        { "DROP INDEX public.deck_entries_exact_print_unique_index;", "index" },
        { "DROP INDEX public.deck_entries_deck_id_section_oracle_card_id_index;", "index" },
        {
            """
            DROP INDEX public.deck_entries_deck_id_section_oracle_card_id_index;
            CREATE UNIQUE INDEX deck_entries_deck_id_section_oracle_card_id_index
                ON public.deck_entries (deck_id, section, oracle_card_id);
            """,
            "index"
        },
        { "CREATE INDEX decks_extra_index ON public.decks (name);", "index" },
        { "ALTER TABLE public.decks ADD COLUMN extra text;", "column" },
        { "ALTER TABLE public.decks ALTER COLUMN format DROP DEFAULT;", "column" },
        { "ALTER TABLE public.mtg_banlist_snapshots ALTER COLUMN source_version TYPE text;", "column" },
        { "ALTER TABLE public.deck_commanders ALTER COLUMN catalog_print_id SET NOT NULL;", "column" },
        { "ALTER TABLE public.mtg_banlist_entries ENABLE ROW LEVEL SECURITY;", "table" },
        {
            """
            CREATE FUNCTION public.decks_extra_trigger() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RETURN NEW; END $$;
            CREATE TRIGGER decks_extra BEFORE INSERT ON public.decks FOR EACH ROW EXECUTE FUNCTION public.decks_extra_trigger();
            """,
            "trigger"
        },
        { "CREATE RULE deck_entries_extra AS ON DELETE TO public.deck_entries DO INSTEAD NOTHING;", "rule" },
        { "CREATE POLICY decks_extra ON public.decks USING (true);", "policy" }
    };

    /// <summary>
    /// Each difference from v1 is refused with its object class, changes nothing, and is
    /// diagnosed by one <c>1802</c> event that carries no row data or connection detail.
    /// </summary>
    [Theory]
    [MemberData(nameof(Mismatches))]
    public async Task AMismatchedShapeIsRefusedByObjectClassWithoutChanges(string tamperSql, string objectClass)
    {
        await fixture.ResetAsync(Cancellation);
        await fixture.MigrateAsync(Cancellation);
        await fixture.ExecuteMigratorAsync(tamperSql, Cancellation);
        await AssertRefusedWithoutChangesAsync(DeckShapeStep.ShapeMismatchReason, objectClass);
    }

    /// <summary>A deck or banlist table the migration role does not own is refused as ownership, by event <c>1803</c>.</summary>
    [Theory]
    [InlineData("decks")]
    [InlineData("mtg_banlist_entries")]
    public async Task ATableTheMigrationRoleDoesNotOwnIsRefusedAsOwnership(string table)
    {
        await fixture.ResetAsync(Cancellation);
        await fixture.MigrateAsync(Cancellation);
        await fixture.ExecuteAdminAsync($"ALTER TABLE public.{table} OWNER TO CURRENT_USER;", Cancellation);
        await AssertOwnershipRefusedAsync();
    }

    /// <summary>
    /// With a partial set, a table the migration role does not own is still refused as
    /// ownership, before the partial set is.
    /// </summary>
    [Fact]
    public async Task OwnershipIsCheckedBeforeThePartialSet()
    {
        await fixture.ResetAsync(Cancellation);
        await fixture.MigrateAsync(Cancellation);
        await fixture.ExecuteMigratorAsync("DROP TABLE public.mtg_banlist_entries;", Cancellation);
        await fixture.ExecuteAdminAsync("ALTER TABLE public.decks OWNER TO CURRENT_USER;", Cancellation);
        await AssertOwnershipRefusedAsync();
    }

    /// <summary>
    /// Before a create, a <c>users</c> the migration role neither owns nor may reference is
    /// refused as ownership in preflight, before any change.
    /// </summary>
    [Fact]
    public async Task AnUnreferenceableUsersTableIsRefusedAsOwnership()
    {
        await MigrateWithoutDeckTablesAsync();
        await fixture.ExecuteAdminAsync(
            $"ALTER TABLE public.users OWNER TO CURRENT_USER; REVOKE REFERENCES ON TABLE public.users FROM {PostgreSqlFixture.MigratorRole};",
            Cancellation);
        await AssertOwnershipRefusedAsync();
    }

    /// <summary>
    /// A <c>catalog_oracle_cards</c> or <c>catalog_prints</c> the migration role neither owns
    /// nor may reference is refused before any change. The catalog step's own ownership
    /// preflight runs first and refuses it, so the deck preflight's check is a backstop.
    /// </summary>
    [Theory]
    [InlineData("catalog_oracle_cards")]
    [InlineData("catalog_prints")]
    public async Task AnUnreferenceableCatalogTableIsRefusedBeforeAnyChange(string table)
    {
        await MigrateWithoutDeckTablesAsync();
        await fixture.ExecuteAdminAsync($"ALTER TABLE public.{table} OWNER TO CURRENT_USER;", Cancellation);
        var before = await fixture.DumpDatabaseAsync(Cancellation);

        var refusal = await Assert.ThrowsAsync<DatabaseRefusedException>(() => fixture.MigrateAsync(Cancellation));

        Assert.Equal(CatalogShapeStep.OwnershipReason, refusal.Reason);
        Assert.Equal(before, await fixture.DumpDatabaseAsync(Cancellation));
    }

    /// <summary>
    /// <c>REFERENCES</c> on a <c>users</c> another role owns is enough for the create: the
    /// foreign key needs nothing more.
    /// </summary>
    [Fact]
    public async Task AReferenceableUsersTableAnotherRoleOwnsAllowsTheCreate()
    {
        await MigrateWithoutDeckTablesAsync();
        await fixture.ExecuteAdminAsync(
            $"""
            ALTER TABLE public.users OWNER TO CURRENT_USER;
            GRANT SELECT, INSERT, UPDATE, DELETE, REFERENCES ON TABLE public.users TO {PostgreSqlFixture.MigratorRole} WITH GRANT OPTION;
            """,
            Cancellation);

        // Only the deck preflight is under test: a later stage may still refuse a users
        // table it does not own, but never as a deck refusal.
        var failure = await Record.ExceptionAsync(() => fixture.MigrateAsync(Cancellation));

        Assert.False(failure is DatabaseRefusedException { Reason: DeckShapeStep.OwnershipReason }, failure?.ToString());
        if (failure is null)
        {
            Assert.Equal("v1", (await ReadShapeRowAsync())!.Value.Version);
        }
    }

    /// <summary>Another relation or type already holding a name the create would add is refused before any change.</summary>
    [Theory]
    [InlineData("CREATE SEQUENCE public.deck_entries_exact_print_unique_index;", DeckShapeStep.NameCollisionObjectClass)]
    [InlineData("CREATE SEQUENCE public.mtg_banlist_snapshots_pkey;", DeckShapeStep.NameCollisionObjectClass)]
    [InlineData("CREATE TYPE public.decks AS ENUM ('deck');", DeckShapeStep.TypeCollisionObjectClass)]
    [InlineData("CREATE DOMAIN public.mtg_banlist_entries AS text;", DeckShapeStep.TypeCollisionObjectClass)]
    public async Task ANameTheCreateWouldAddIsRefusedBeforeAnyChange(string sql, string objectClass)
    {
        await MigrateWithoutDeckTablesAsync();
        await fixture.ExecuteMigratorAsync(sql, Cancellation);
        await AssertRefusedWithoutChangesAsync(DeckShapeStep.NameCollisionReason, objectClass);
    }

    // Order.

    /// <summary>
    /// The deck step runs at 800, right after the collection step at 750, and owns the five
    /// tables in the fact check.
    /// </summary>
    [Fact]
    public async Task TheDeckStepRunsAfterTheCollectionStep()
    {
        await using var services = ServerServices.Create(RuntimeMode.Migrate, fixture.ServerSettings());
        var steps = services.GetServices<IMigrationStep>().OrderBy(static step => step.Order).ToList();

        var decks = Assert.Single(steps, static step => step is DeckShapeStep);
        var index = steps.IndexOf(decks);
        Assert.Equal(800, MigrationStepOrder.DeckShape);
        Assert.Equal(MigrationStepOrder.DeckShape, decks.Order);
        Assert.IsType<CollectionShapeStep>(steps[index - 1]);
        Assert.True(steps[index - 1].Order < decks.Order);
        Assert.All(steps.Take(index), static step => Assert.True(step.Order < MigrationStepOrder.DeckShape));
        Assert.Equal(
            ["deck_commanders", "deck_entries", "decks", "mtg_banlist_entries", "mtg_banlist_snapshots"],
            services.GetServices<OwnedTable>()
                .Where(static table => table.Schema == "public" && DeckShape.QualifiedTableNames.Contains(table.QualifiedName))
                .Select(static table => table.Name)
                .Order(StringComparer.Ordinal));
    }

    // Grants and facts.

    /// <summary>
    /// The web role has full DML on the deck tables and only <c>SELECT</c> on the banlist
    /// tables, and can truncate, alter, reference, or own none of them.
    /// </summary>
    [Fact]
    public async Task TheWebRoleHasDeckDmlAndBanlistSelectOnly()
    {
        await fixture.ResetAsync(Cancellation);
        await fixture.MigrateAsync(Cancellation);

        const string Dml = "SELECT=True,INSERT=True,UPDATE=True,DELETE=True,TRUNCATE=False,REFERENCES=False,TRIGGER=False";
        const string ReadOnly = "SELECT=True,INSERT=False,UPDATE=False,DELETE=False,TRUNCATE=False,REFERENCES=False,TRIGGER=False";
        foreach (var table in DeckShape.DeckTables)
        {
            Assert.Equal(Dml, await PrivilegesAsync(fixture, table, Cancellation));
        }

        foreach (var table in DeckShape.BanlistTables)
        {
            Assert.Equal(ReadOnly, await PrivilegesAsync(fixture, table, Cancellation));
        }

        Assert.Empty(await ViolationsAsync(fixture, Facts(), Cancellation));

        await using var connection = new NpgsqlConnection(fixture.WebConnectionString);
        await connection.OpenAsync(Cancellation);
        await ExecuteAsync(
            connection,
            """
            SELECT count(*) FROM public.decks;
            DELETE FROM public.deck_entries WHERE false;
            UPDATE public.deck_commanders SET position = position WHERE false;
            SELECT count(*) FROM public.mtg_banlist_snapshots;
            SELECT count(*) FROM public.mtg_banlist_entries;
            """);
        foreach (var sql in new[]
                 {
                     "TRUNCATE public.decks",
                     "ALTER TABLE public.deck_entries ADD COLUMN extra text",
                     "CREATE INDEX web_decks_index ON public.decks (name)",
                     "UPDATE grimoire_platform.shape_versions SET manifest_version = 'v0' WHERE shape = 'decks'"
                 })
        {
            var denied = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(connection, sql));
            Assert.True(denied.SqlState is PostgresErrorCodes.InsufficientPrivilege, $"{sql}: {denied.SqlState}");
        }
    }

    public static TheoryData<string, string> ForbiddenPrivileges() => new()
    {
        { "GRANT INSERT ON TABLE public.mtg_banlist_entries TO PUBLIC;", DeckShapeStep.BanlistInsertViolation },
        { "GRANT INSERT ON TABLE public.mtg_banlist_snapshots TO PUBLIC;", DeckShapeStep.BanlistInsertViolation },
        { "GRANT INSERT (source_name) ON TABLE public.mtg_banlist_entries TO PUBLIC;", DeckShapeStep.BanlistInsertViolation },
        { "GRANT DELETE ON TABLE public.mtg_banlist_entries TO PUBLIC;", DeckShapeStep.BanlistUpdateOrDeleteViolation },
        { "GRANT DELETE ON TABLE public.mtg_banlist_snapshots TO PUBLIC;", DeckShapeStep.BanlistUpdateOrDeleteViolation },
        { "GRANT UPDATE ON TABLE public.mtg_banlist_snapshots TO PUBLIC;", DeckShapeStep.BanlistUpdateOrDeleteViolation },
        { "GRANT UPDATE (status) ON TABLE public.mtg_banlist_snapshots TO PUBLIC;", DeckShapeStep.BanlistUpdateOrDeleteViolation },
        { "GRANT TRUNCATE ON TABLE public.deck_entries TO PUBLIC;", DeckShapeStep.DeckTableExtraViolation },
        { "GRANT REFERENCES ON TABLE public.decks TO PUBLIC;", DeckShapeStep.DeckTableExtraViolation },
        { "GRANT REFERENCES (id) ON TABLE public.deck_commanders TO PUBLIC;", DeckShapeStep.DeckTableExtraViolation },
        { "GRANT TRIGGER ON TABLE public.deck_commanders TO PUBLIC;", DeckShapeStep.DeckTableExtraViolation },
        { "GRANT TRUNCATE ON TABLE public.mtg_banlist_snapshots TO PUBLIC;", DeckShapeStep.BanlistTableExtraViolation },
        { "GRANT REFERENCES ON TABLE public.mtg_banlist_entries TO PUBLIC;", DeckShapeStep.BanlistTableExtraViolation },
        { "GRANT TRIGGER ON TABLE public.mtg_banlist_entries TO PUBLIC;", DeckShapeStep.BanlistTableExtraViolation }
    };

    /// <summary>
    /// With no Commander rules shape step registered, each forbidden privilege that
    /// <c>migrate</c>'s own revokes cannot remove fails the fact check by object class, and
    /// the failed run rolls its grants back.
    /// </summary>
    [Theory]
    [MemberData(nameof(ForbiddenPrivileges))]
    public async Task AForbiddenPrivilegeFailsTheFactCheck(string tamperSql, string violation)
    {
        await fixture.ResetAsync(Cancellation);
        await fixture.MigrateAsync(Cancellation);
        await fixture.ExecuteAdminAsync(tamperSql, Cancellation);
        var before = await fixture.CaptureSecuritySnapshotAsync(Cancellation);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.MigrateAsync(Cancellation));

        Assert.Contains(violation, exception.Message, StringComparison.Ordinal);
        Assert.Equal(before, await fixture.CaptureSecuritySnapshotAsync(Cancellation));
    }

    /// <summary>
    /// A missing deck or banlist grant and web-role ownership are fact violations, and the next
    /// <c>migrate</c> restores the grant.
    /// </summary>
    [Fact]
    public async Task AMissingOrOwnedPrivilegeIsAFactViolation()
    {
        await fixture.ResetAsync(Cancellation);
        await fixture.MigrateAsync(Cancellation);
        await fixture.ExecuteAdminAsync(
            $"""
            REVOKE DELETE ON TABLE public.deck_entries FROM {PostgreSqlFixture.WebRole};
            REVOKE SELECT ON TABLE public.mtg_banlist_entries FROM {PostgreSqlFixture.WebRole};
            """,
            Cancellation);

        Assert.Equal(
            [DeckShapeStep.LacksDeckDmlViolation, DeckShapeStep.LacksBanlistSelectViolation],
            await ViolationsAsync(fixture, Facts(), Cancellation));

        await fixture.MigrateAsync(Cancellation);
        Assert.Empty(await ViolationsAsync(fixture, Facts(), Cancellation));

        await fixture.ExecuteAdminAsync(
            $"""
            ALTER TABLE public.decks OWNER TO {PostgreSqlFixture.WebRole};
            ALTER TABLE public.mtg_banlist_snapshots OWNER TO {PostgreSqlFixture.WebRole};
            """,
            Cancellation);
        var owned = await ViolationsAsync(fixture, Facts(), Cancellation);
        Assert.Contains(DeckShapeStep.OwnsDeckTableViolation, owned);
        Assert.Contains(DeckShapeStep.OwnsBanlistTableViolation, owned);
    }

    private static IReadOnlyList<PrivilegeFact> Facts() =>
        new DeckShapeStep(NullLogger<DeckShapeStep>.Instance).PrivilegeFactsFor(
            new HashSet<int> { MigrationStepOrder.CollectionShape, MigrationStepOrder.DeckShape });

    private async Task AssertRefusedWithoutChangesAsync(string reason, string objectClass)
    {
        var before = await fixture.DumpDatabaseAsync(Cancellation);
        using var logs = new TestLogCollectorProvider();

        var refusal = await Assert.ThrowsAsync<DatabaseRefusedException>(() => fixture.MigrateAsync(Cancellation, logs: logs));

        Assert.Equal((reason, objectClass), (refusal.Reason, refusal.ObjectClass));
        Assert.Equal(before, await fixture.DumpDatabaseAsync(Cancellation));
        var diagnosed = Assert.Single(logs.Entries, static entry => entry.EventId.Id == 1802);
        Assert.Equal(
            ("DeckShapeRefused", "refused", reason, objectClass, "v1"),
            (diagnosed.EventId.Name, diagnosed.Properties["outcome"] as string, diagnosed.Properties["reason"] as string,
                diagnosed.Properties["objectClass"] as string, diagnosed.Properties["manifestVersion"] as string));
        Assert.IsType<double>(diagnosed.Properties["elapsedMs"]);
        Assert.DoesNotContain(logs.Entries, static entry => entry.EventId.Id is 1800 or 1801 or 1803);
        Assert.All(logs.Entries, entry => AssertNoCredentials(fixture, entry));
        AssertNoRowData(logs);
    }

    private async Task AssertOwnershipRefusedAsync()
    {
        var before = await fixture.DumpDatabaseAsync(Cancellation);
        using var logs = new TestLogCollectorProvider();

        var refusal = await Assert.ThrowsAsync<DatabaseRefusedException>(() => fixture.MigrateAsync(Cancellation, logs: logs));

        Assert.Equal(
            (DeckShapeStep.OwnershipReason, DeckShapeStep.OwnershipObjectClass),
            (refusal.Reason, refusal.ObjectClass));
        Assert.Equal(before, await fixture.DumpDatabaseAsync(Cancellation));
        var diagnosed = Assert.Single(logs.Entries, static entry => entry.EventId.Id == 1803);
        Assert.Equal(
            ("DeckShapeOwnershipRefused", "refused", DeckShapeStep.OwnershipReason, "v1"),
            (diagnosed.EventId.Name, diagnosed.Properties["outcome"] as string, diagnosed.Properties["reason"] as string,
                diagnosed.Properties["manifestVersion"] as string));
        Assert.IsType<double>(diagnosed.Properties["elapsedMs"]);
        Assert.DoesNotContain(logs.Entries, static entry => entry.EventId.Id is 1800 or 1801 or 1802);
        Assert.All(logs.Entries, entry => AssertNoCredentials(fixture, entry));
    }

    /// <summary>No deck event carries a deck, card, or banlist value from the rows.</summary>
    private static void AssertNoRowData(TestLogCollectorProvider logs)
    {
        string[] values = ["Sentinel Deck", "sentinel notes", Owner.ToString(), Deck.ToString(), LightningBolt, "Emrakul", "Black Lotus"];
        Assert.All(
            logs.Entries.Where(static entry => entry.EventId.Id is >= 1800 and <= 1899),
            entry => Assert.All(values, value => Assert.DoesNotContain(value, entry.SearchableText, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>A migrated database without the five deck tables or their shape row, so the next run creates them.</summary>
    private async Task MigrateWithoutDeckTablesAsync()
    {
        await fixture.ResetAsync(Cancellation);
        await fixture.MigrateAsync(Cancellation);
        await fixture.ExecuteMigratorAsync(
            "DROP TABLE public.deck_entries, public.deck_commanders, public.decks, public.mtg_banlist_entries, public.mtg_banlist_snapshots;",
            Cancellation);
        await SetDecksRowAsync(fixture, null, Cancellation);
    }

    /// <summary>One owner with one deck holding two entries (one with an exact print) and a commander.</summary>
    private Task InsertDeckRowsAsync() =>
        fixture.ExecuteMigratorAsync(
            $"""
            INSERT INTO public.users (id, email, confirmed_at, inserted_at, updated_at)
            VALUES ('{Owner}', 'deck-owner@example.test', now(), now(), now());
            INSERT INTO public.decks (id, name, format, notes, user_id, inserted_at, updated_at)
            VALUES ('{Deck}', 'Sentinel Deck', 'commander', 'sentinel notes', '{Owner}', '2026-01-01 00:00:00', '2026-01-01 00:00:00');
            INSERT INTO public.deck_entries (id, section, quantity, deck_id, oracle_card_id, catalog_print_id, inserted_at, updated_at)
            SELECT 'd2000000-0000-4000-8000-000000000001'::uuid, 'mainboard', 4, '{Deck}'::uuid, '{LightningBolt}'::uuid, NULL::uuid,
                   '2026-01-01 00:00:01'::timestamp, '2026-01-01 00:00:01'::timestamp
            UNION ALL
            SELECT 'd2000000-0000-4000-8000-000000000002'::uuid, 'mainboard', 1, '{Deck}'::uuid, '{LightningBolt}'::uuid,
                   (SELECT id FROM public.catalog_prints WHERE oracle_card_id = '{LightningBolt}' ORDER BY id LIMIT 1),
                   '2026-01-01 00:00:02', '2026-01-01 00:00:02';
            INSERT INTO public.deck_commanders (id, commander_designation_id, role, position, deck_id, oracle_card_id, inserted_at, updated_at)
            VALUES ('d3000000-0000-4000-8000-000000000001', 'd4000000-0000-4000-8000-000000000001', 'commander', 0, '{Deck}',
                    '{SolRing}', '2026-01-01 00:00:03', '2026-01-01 00:00:03');
            """,
            Cancellation);

    private Task<long> CountAsync(string table) =>
        fixture.ScalarAdminAsync<long>($"SELECT count(*) FROM public.{table}", Cancellation);

    private Task<string[]> OwnersAsync() =>
        fixture.ScalarAdminAsync<string[]>(
            """
            SELECT array_agg(pg_catalog.pg_get_userbyid(relowner)::text ORDER BY relname)
            FROM pg_catalog.pg_class
            WHERE relnamespace = 'public'::regnamespace
              AND relname IN ('decks', 'deck_entries', 'deck_commanders', 'mtg_banlist_snapshots', 'mtg_banlist_entries')
            """,
            Cancellation);

    private async Task<(string Version, DateTime StampedAt)?> ReadShapeRowAsync()
    {
        await using var connection = new NpgsqlConnection(fixture.AdminConnectionString);
        await connection.OpenAsync(Cancellation);
        await using var command = new NpgsqlCommand(
            "SELECT manifest_version, stamped_at FROM grimoire_platform.shape_versions WHERE shape = 'decks'",
            connection);
        await using var reader = await command.ExecuteReaderAsync(Cancellation);
        if (!await reader.ReadAsync(Cancellation))
        {
            return null;
        }

        return (reader.GetString(0), reader.GetDateTime(1));
    }

    private async Task<string?> MismatchAsync()
    {
        await using var connection = new NpgsqlConnection(fixture.AdminConnectionString);
        await connection.OpenAsync(Cancellation);
        return await DeckShape.MismatchAsync(new ReadOnlyStatementExecutor(connection, null), Cancellation);
    }

    private async Task<IReadOnlyCollection<string>> ProjectDecksAsync()
    {
        await using var connection = new NpgsqlConnection(fixture.AdminConnectionString);
        await connection.OpenAsync(Cancellation);
        var snapshot = await SchemaProjection.ReadAsync(
            new ReadOnlyStatementExecutor(connection, null),
            DeckShape.QualifiedTableNames,
            [],
            Cancellation);
        return [.. snapshot.CanonicalLines()];
    }

    private static async Task ExecuteAsync(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(Cancellation);
    }
}
