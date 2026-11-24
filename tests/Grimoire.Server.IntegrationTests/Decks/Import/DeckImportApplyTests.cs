using Grimoire.Server.Features.Decks.Internal.Construction;
using Grimoire.Server.Features.Decks.Internal.Import.Preview;
using Grimoire.Server.IntegrationTests.Decks.Construction;
using Grimoire.Server.IntegrationTests.Persistence;
using Npgsql;
using static Grimoire.Server.IntegrationTests.Decks.Construction.DeckCards;
using static Grimoire.Server.IntegrationTests.Decks.Construction.DeckServicesTestHost;

namespace Grimoire.Server.IntegrationTests.Decks.Import;

/// <summary>
/// Apply of a client-held preview through the import service: each mode's writes and summary
/// from pasted and uploaded text, grouping, exact prints, a ManaBox export, every stale
/// cause before destructive work, an incomplete rebuild, a catalog foreign-key violation, and
/// the single deadlock retry, each with its events.
/// </summary>
[Collection(DeckImportPostgreSqlTestGroup.Name)]
public sealed class DeckImportApplyTests(PostgreSqlFixture fixture)
{
    private static readonly Guid LightningBoltClu = Guid.Parse("77c6fa74-5543-42ac-9ead-0e890b188e99");

    internal const string MixedImport =
        "Commander\n1 Thrasios, Triton Hero (C16) 46\n1 Tymna the Weaver\n1 Tymna the Weaver\n\n" +
        "2 Lightning Bolt\n1 Command Tower (CMD) 269\n1 Lightning Bolt\nSideboard\n1 Island\n";

    public static TheoryData<string, string, string, (int Inserted, int Updated, int Deleted)> ModeCases => new()
    {
        {
            "merge_add",
            "insert 2, update 1, delete 0, commanders +2 -0, touched commander,mainboard,sideboard",
            Expect(
                [("mainboard", LightningBolt, null, 4), ("mainboard", SolRing, null, 1), ("mainboard", CommandTower, CommandTowerCmd, 1),
                 ("sideboard", Counterspell, null, 2), ("sideboard", Island, null, 1), ("maybeboard", Forest, null, 1)],
                [(0, Atraxa, AtraxaC16), (1, Thrasios, ThrasiosC16), (2, Tymna, null)]),
            (4, 1, 0)
        },
        {
            "replace_touched_sections",
            "insert 3, update 0, delete 3, commanders +2 -1, touched commander,mainboard,sideboard",
            Expect(
                [("mainboard", LightningBolt, null, 3), ("mainboard", CommandTower, CommandTowerCmd, 1),
                 ("sideboard", Island, null, 1), ("maybeboard", Forest, null, 1)],
                [(0, Thrasios, ThrasiosC16), (1, Tymna, null)]),
            (5, 0, 4)
        },
        {
            "replace_all",
            "insert 3, update 0, delete 4, commanders +2 -1, touched commander,mainboard,sideboard",
            Expect(
                [("mainboard", LightningBolt, null, 3), ("mainboard", CommandTower, CommandTowerCmd, 1), ("sideboard", Island, null, 1)],
                [(0, Thrasios, ThrasiosC16), (1, Tymna, null)]),
            (5, 0, 5)
        }
    };

    [Theory]
    [MemberData(nameof(ModeCases))]
    public async Task EachModeAppliesTheVerifiedPreviewInOneTransaction(
        string mode,
        string summary,
        string shape,
        (int Inserted, int Updated, int Deleted) counts)
    {
        foreach (var kind in new[] { "text", "file" })
        {
            await using var host = await CreateAsync(fixture);
            var (owner, deckId) = await SeedAsync(host);
            Assert.True(DeckImportModeTokens.TryParse(mode, out var parsed));
            var preview = await host.PreviewAsync(
                owner,
                deckId,
                parsed,
                MixedImport,
                kind == "file" ? DeckImportSource.File : DeckImportSource.Text);
            Assert.True(preview.Complete);
            Assert.Equal(summary, DeckImportPreviewTests.Summary(preview.MutationSummary));
            var mark = host.Mark();
            var reportCalls = host.Reports.Calls;

            var applied = Assert.IsType<DeckImportApplyOutcome.Applied>(await host.ApplyAsync(owner, deckId, preview));

            Assert.Equal(summary, DeckImportPreviewTests.Summary(applied.MutationSummary));
            var after = await host.ConstructionAsync(owner, deckId);
            Assert.Equal(shape, Shape(after));
            Assert.Equal(after.ContentFingerprint, applied.Workspace.DeckFingerprint);
            Assert.NotEqual(preview.DeckFingerprint, after.ContentFingerprint);
            Assert.All(after.Commanders, static commander => Assert.Equal("commander", commander.Role));
            var appliedEvent = host.Event(1851, mark);
            Assert.Equal(
                ("deck_import", "applied", "apply", mode, counts.Inserted, counts.Updated, counts.Deleted),
                (appliedEvent["route"], appliedEvent["outcome"], appliedEvent["operation"], appliedEvent["mode"], appliedEvent["inserted"], appliedEvent["updated"], appliedEvent["deleted"]));
            Assert.Equal([1851], host.EventIds(mark));
            Assert.Equal(reportCalls + 1, host.Reports.Calls);
        }
    }

    [Fact]
    public async Task AnEmptyHeaderDoesNotClearItsSection()
    {
        await using var host = await CreateAsync(fixture);
        var (owner, deckId) = await SeedAsync(host);
        var before = Shape(await host.ConstructionAsync(owner, deckId));

        var preview = await host.PreviewAsync(owner, deckId, DeckImportMode.ReplaceTouchedSections, "Sideboard\n\nMaybeboard\n1 Plains");
        Assert.Equal("insert 1, update 0, delete 1, commanders +0 -0, touched maybeboard", DeckImportPreviewTests.Summary(preview.MutationSummary));
        Assert.IsType<DeckImportApplyOutcome.Applied>(await host.ApplyAsync(owner, deckId, preview));

        var after = await host.ConstructionAsync(owner, deckId);
        Assert.Equal(
            before.Replace($"maybeboard|{Forest}|-|1", $"maybeboard|{Plains}|-|1", StringComparison.Ordinal),
            Shape(after));
        Assert.Contains(after.Entries, static entry => entry.Section == "sideboard" && entry.OracleCardId == Counterspell);
    }

    [Fact]
    public async Task ATouchedSectionWithoutCommanderRowsKeepsTheCommanders()
    {
        await using var host = await CreateAsync(fixture);
        var (owner, deckId) = await SeedAsync(host);

        var preview = await host.PreviewAsync(owner, deckId, DeckImportMode.ReplaceTouchedSections, "Commander\n\n1 Island");
        Assert.IsType<DeckImportApplyOutcome.Applied>(await host.ApplyAsync(owner, deckId, preview));

        var after = await host.ConstructionAsync(owner, deckId);
        Assert.Equal([(Atraxa, AtraxaC16)], after.Commanders.Select(static commander => (commander.OracleCardId, commander.CatalogPrintId)));
        Assert.Equal(
            [("mainboard", Island), ("maybeboard", Forest), ("sideboard", Counterspell)],
            after.Entries.Select(static entry => (entry.Section, entry.OracleCardId)).Order());
    }

    [Fact]
    public async Task MergeAddKeepsDesignatedCommandersAndSeparatesPrintKeys()
    {
        await using var host = await CreateAsync(fixture);
        var (owner, deckId) = await SeedAsync(host);
        var before = await host.ConstructionAsync(owner, deckId);
        var atraxa = Assert.Single(before.Commanders);

        var preview = await host.PreviewAsync(
            owner,
            deckId,
            DeckImportMode.MergeAdd,
            "Commander\n1 Atraxa, Praetors' Voice (2XM) 190\n\n1 Lightning Bolt (CLU) 141\n3 Sol Ring");
        Assert.Empty(preview.Issues.Select(static issue => DeckImportPreviewTests.Code(issue)));
        Assert.IsType<DeckImportApplyOutcome.Applied>(await host.ApplyAsync(owner, deckId, preview));

        var after = await host.ConstructionAsync(owner, deckId);
        Assert.Equal(atraxa, Assert.Single(after.Commanders));
        Assert.Equal(4, after.Entries.Single(static entry => entry.OracleCardId == SolRing).Quantity);
        Assert.Equal(
            [1, 1],
            after.Entries.Where(static entry => entry.OracleCardId == LightningBolt).Select(static entry => entry.Quantity));
    }

    [Fact]
    public async Task AManaBoxExportKeepsItsCommanderAndPrints()
    {
        await using var host = await CreateAsync(fixture);
        var owner = await host.NewUserAsync();
        var deckId = await host.CreateDeckAsync(owner);
        const string Export =
            "// COMMANDER\n1 Atraxa, Praetors' Voice (C16) 28 *F*\n\n2 Command Tower (CMD) 269 *F*\n1 Arcane Signet (ELD) 331\n1 Command Tower (CMD) 269\n";

        var preview = await host.PreviewAsync(owner, deckId, DeckImportMode.ReplaceAll, Export, DeckImportSource.File);
        Assert.True(preview.Complete);
        Assert.IsType<DeckImportApplyOutcome.Applied>(await host.ApplyAsync(owner, deckId, preview));

        Assert.Equal(
            Expect(
                [("mainboard", CommandTower, CommandTowerCmd, 3), ("mainboard", ArcaneSignet, ArcaneSignetEld, 1)],
                [(0, Atraxa, AtraxaC16)]),
            Shape(await host.ConstructionAsync(owner, deckId)));
    }

    [Fact]
    public async Task AnotherUsersDeckIsNotFoundAndNothingIsEmitted()
    {
        await using var host = await CreateAsync(fixture);
        var (owner, deckId) = await SeedAsync(host);
        var other = await host.NewUserAsync();
        var preview = await host.PreviewAsync(owner, deckId, DeckImportMode.ReplaceAll, "1 Island");
        var before = Shape(await host.ConstructionAsync(owner, deckId));
        var mark = host.Mark();

        Assert.IsType<DeckImportApplyOutcome.NotFound>(await host.ApplyAsync(other, deckId, preview));
        Assert.IsType<DeckImportApplyOutcome.NotFound>(await host.ApplyAsync(owner, Guid.NewGuid(), preview));

        Assert.Equal(before, Shape(await host.ConstructionAsync(owner, deckId)));
        Assert.Empty(host.EventIds(mark));
    }

    public static TheoryData<string> ConstructionChanges => new()
    {
        "entry quantity",
        "entry presence",
        "entry print preference",
        "commander presence",
        "commander designation identity",
        "commander order"
    };

    [Theory]
    [MemberData(nameof(ConstructionChanges))]
    public async Task AConstructionChangeAfterPreviewIsStaleBeforeAnyWrite(string change)
    {
        await using var host = await CreateAsync(fixture);
        var (owner, deckId) = await SeedAsync(host);
        await host.DesignateAsync(owner, deckId, Krenko);
        var preview = await host.PreviewAsync(owner, deckId, DeckImportMode.ReplaceAll, "1 Island");
        var construction = await host.ConstructionAsync(owner, deckId);
        var bolt = construction.Entries.Single(static entry => entry.OracleCardId == LightningBolt);
        var atraxa = construction.Commanders.Single(static commander => commander.OracleCardId == Atraxa);
        switch (change)
        {
            case "entry quantity":
                Assert.IsType<DeckConstructionOutcome.Succeeded>(await host.Construction.SetEntryQuantityAsync(owner, deckId, bolt.Id, 2, Cancellation));
                break;
            case "entry presence":
                Assert.IsType<DeckConstructionOutcome.Succeeded>(await host.Construction.RemoveEntryAsync(owner, deckId, bolt.Id, Cancellation));
                break;
            case "entry print preference":
                Assert.IsType<DeckConstructionOutcome.Succeeded>(await host.Construction.RemoveEntryAsync(owner, deckId, bolt.Id, Cancellation));
                await host.PutEntryAsync(owner, deckId, "mainboard", LightningBolt, 1, LightningBoltClu);
                break;
            case "commander presence":
                await host.DesignateAsync(owner, deckId, Thrasios);
                break;
            case "commander designation identity":
                Assert.IsType<DeckConstructionOutcome.Succeeded>(await host.Construction.RemoveCommanderAsync(owner, deckId, atraxa.Id, Cancellation));
                Assert.IsType<DeckConstructionOutcome.Succeeded>(await host.Construction.RemoveCommanderAsync(
                    owner,
                    deckId,
                    (await host.ConstructionAsync(owner, deckId)).Commanders.Single().Id,
                    Cancellation));
                await host.DesignateAsync(owner, deckId, Atraxa, AtraxaC16);
                await host.DesignateAsync(owner, deckId, Krenko);
                break;
            case "commander order":
                Assert.IsType<DeckConstructionOutcome.Succeeded>(await host.Construction.RemoveCommanderAsync(owner, deckId, atraxa.Id, Cancellation));
                await host.DesignateAsync(owner, deckId, Atraxa, AtraxaC16);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(change), change, null);
        }

        var changed = await host.ConstructionAsync(owner, deckId);
        Assert.NotEqual(preview.DeckFingerprint, changed.ContentFingerprint);
        var mark = host.Mark();

        Assert.IsType<DeckImportApplyOutcome.Stale>(await host.ApplyAsync(owner, deckId, preview));

        Assert.Equal(Shape(changed), Shape(await host.ConstructionAsync(owner, deckId)));
        AssertStale(host, mark, "replace_all", "deck_fingerprint");
        Assert.DoesNotContain(host.Faults.VisitsOf(DeckMutationKind.ImportApply), static visit => visit.Point != DeckConstructionFaultPoint.AfterDeckLock);
    }

    [Fact]
    public async Task AForgedOrMismatchedApplyIsStaleAndChangesNothing()
    {
        await using var host = await CreateAsync(fixture);
        var (owner, deckId) = await SeedAsync(host);
        var preview = await host.PreviewAsync(owner, deckId, DeckImportMode.MergeAdd, "1 Island");
        var before = Shape(await host.ConstructionAsync(owner, deckId));
        var forgedPreview = new string('0', 64);

        var cases = new (DeckImportApplyRequest Request, string Mode, string Reason)[]
        {
            (new(DeckImportMode.MergeAdd, preview.SourceText!, preview.DeckFingerprint, forgedPreview), "merge_add", "preview_fingerprint"),
            (new(DeckImportMode.MergeAdd, "4 Island", preview.DeckFingerprint, preview.PreviewFingerprint), "merge_add", "preview_fingerprint"),
            (new(DeckImportMode.ReplaceAll, preview.SourceText!, preview.DeckFingerprint, preview.PreviewFingerprint), "replace_all", "preview_fingerprint"),
            (new(DeckImportMode.ReplaceTouchedSections, preview.SourceText!, preview.DeckFingerprint, preview.PreviewFingerprint), "replace_touched_sections", "preview_fingerprint"),
            (new(DeckImportMode.MergeAdd, preview.SourceText!, forgedPreview, preview.PreviewFingerprint), "merge_add", "deck_fingerprint")
        };
        foreach (var (request, mode, reason) in cases)
        {
            var mark = host.Mark();
            Assert.IsType<DeckImportApplyOutcome.Stale>(await host.Import.ApplyAsync(owner, deckId, request, Cancellation));
            AssertStale(host, mark, mode, reason);
        }

        Assert.Equal(before, Shape(await host.ConstructionAsync(owner, deckId)));
    }

    [Fact]
    public async Task ACatalogChangeBetweenPreviewAndApplyIsStale()
    {
        await using var host = await CreateAsync(fixture);
        var owner = await host.NewUserAsync();
        var deckId = await host.CreateDeckAsync(owner);
        await host.PutEntryAsync(owner, deckId, "mainboard", SolRing, 1);
        var before = Shape(await host.ConstructionAsync(owner, deckId));
        var gone = Guid.NewGuid();
        var twin = Guid.NewGuid();
        var goneName = $"Vanishing Probe {gone:N}";
        var twinName = $"Doubled Probe {twin:N}";
        await host.InsertSyntheticCardsAsync((gone, goneName), (twin, twinName));

        var noLongerResolves = await host.PreviewAsync(owner, deckId, DeckImportMode.ReplaceAll, $"1 {goneName}");
        var nowAmbiguous = await host.PreviewAsync(owner, deckId, DeckImportMode.MergeAdd, $"1 {twinName}");
        Assert.True(noLongerResolves.Complete);
        Assert.True(nowAmbiguous.Complete);
        await fixture.ExecuteMigratorAsync($"DELETE FROM public.catalog_oracle_cards WHERE id = '{gone}'", Cancellation);
        await host.InsertSyntheticCardsAsync((Guid.NewGuid(), twinName));

        var mark = host.Mark();
        Assert.IsType<DeckImportApplyOutcome.Stale>(await host.ApplyAsync(owner, deckId, noLongerResolves));
        AssertStale(host, mark, "replace_all", "preview_fingerprint");
        mark = host.Mark();
        Assert.IsType<DeckImportApplyOutcome.Stale>(await host.ApplyAsync(owner, deckId, nowAmbiguous));
        AssertStale(host, mark, "merge_add", "preview_fingerprint");
        Assert.Equal(before, Shape(await host.ConstructionAsync(owner, deckId)));
    }

    [Fact]
    public async Task AnIncompleteRebuildIsRejectedWithItsPreview()
    {
        await using var host = await CreateAsync(fixture);
        var (owner, deckId) = await SeedAsync(host);
        var preview = await host.PreviewAsync(owner, deckId, DeckImportMode.ReplaceAll, "1 Island\n1 Nonexistent Relic of Nowhere\n1 Glimmer");
        Assert.False(preview.Complete);
        var before = Shape(await host.ConstructionAsync(owner, deckId));
        var mark = host.Mark();

        var incomplete = Assert.IsType<DeckImportApplyOutcome.Incomplete>(await host.ApplyAsync(owner, deckId, preview));

        Assert.Equal(preview.PreviewFingerprint, incomplete.Preview.PreviewFingerprint);
        Assert.Equal(preview.Issues, incomplete.Preview.Issues);
        Assert.Equal(before, Shape(await host.ConstructionAsync(owner, deckId)));
        var rejected = host.Event(1853, mark);
        Assert.Equal(
            ("deck_import", "incomplete", "apply", "replace_all", 2),
            (rejected["route"], rejected["outcome"], rejected["operation"], rejected["mode"], rejected["errorCount"]));
        Assert.Equal([1853], host.EventIds(mark));
    }

    [Fact]
    public async Task ACatalogForeignKeyViolationRollsBackAsStaleWithoutARetry()
    {
        await using var host = await CreateAsync(fixture);
        var (owner, deckId) = await SeedAsync(host);
        var preview = await host.PreviewAsync(owner, deckId, DeckImportMode.ReplaceAll, "1 Island");
        var before = Shape(await host.ConstructionAsync(owner, deckId));
        host.Faults.Run(
            DeckConstructionFaultPoint.BeforeCommit,
            DeckMutationKind.ImportApply,
            1,
            _ => throw ForeignKeyViolation());
        var mark = host.Mark();

        Assert.IsType<DeckImportApplyOutcome.Stale>(await host.ApplyAsync(owner, deckId, preview));

        Assert.Equal(before, Shape(await host.ConstructionAsync(owner, deckId)));
        AssertStale(host, mark, "replace_all", "catalog_reference");
        Assert.DoesNotContain(host.Faults.VisitsOf(DeckMutationKind.ImportApply), static visit => visit.Attempt == 2);
    }

    [Fact]
    public async Task OneDeadlockRetriesFromTheDeckLockAndCommits()
    {
        await using var host = await CreateAsync(fixture);
        var (owner, deckId) = await SeedAsync(host);
        var preview = await host.PreviewAsync(owner, deckId, DeckImportMode.ReplaceAll, "1 Island");
        host.Faults.Deadlock(DeckConstructionFaultPoint.AfterCatalogLocks, DeckMutationKind.ImportApply, 1);
        var mark = host.Mark();

        Assert.IsType<DeckImportApplyOutcome.Applied>(await host.ApplyAsync(owner, deckId, preview));

        Assert.Equal(Expect([("mainboard", Island, null, 1)], []), Shape(await host.ConstructionAsync(owner, deckId)));
        Assert.Equal(
            [(DeckConstructionFaultPoint.AfterDeckLock, 1), (DeckConstructionFaultPoint.AfterCatalogLocks, 1),
             (DeckConstructionFaultPoint.AfterDeckLock, 2), (DeckConstructionFaultPoint.AfterCatalogLocks, 2), (DeckConstructionFaultPoint.BeforeCommit, 2)],
            host.Faults.VisitsOf(DeckMutationKind.ImportApply));
        Assert.Equal([1851, 1825], host.EventIds(mark));
        var retried = host.Event(1825, mark);
        Assert.Equal(("committed", "import_apply"), (retried["outcome"], retried["kind"]));
    }

    [Fact]
    public async Task ASecondDeadlockIsStaleAndChangesNothing()
    {
        await using var host = await CreateAsync(fixture);
        var (owner, deckId) = await SeedAsync(host);
        var preview = await host.PreviewAsync(owner, deckId, DeckImportMode.ReplaceAll, "1 Island");
        var before = Shape(await host.ConstructionAsync(owner, deckId));
        host.Faults.Deadlock(DeckConstructionFaultPoint.BeforeCommit, DeckMutationKind.ImportApply, 1);
        host.Faults.Deadlock(DeckConstructionFaultPoint.BeforeCommit, DeckMutationKind.ImportApply, 2);
        var mark = host.Mark();

        Assert.IsType<DeckImportApplyOutcome.Stale>(await host.ApplyAsync(owner, deckId, preview));

        Assert.Equal(before, Shape(await host.ConstructionAsync(owner, deckId)));
        Assert.Equal([1852, 1825], host.EventIds(mark));
        Assert.Equal("deadlock", host.Event(1852, mark)["reason"]);
        var retried = host.Event(1825, mark);
        Assert.Equal(("stale", "import_apply"), (retried["outcome"], retried["kind"]));
    }

    /// <summary>
    /// A Commander deck with a no-print mainboard Lightning Bolt and Sol Ring, two sideboard
    /// Counterspells, a maybeboard Forest, and Atraxa (C16) designated.
    /// </summary>
    internal static async Task<(Guid Owner, Guid Deck)> SeedAsync(DeckServicesTestHost host)
    {
        var owner = await host.NewUserAsync();
        return (owner, await SeedDeckAsync(host, owner));
    }

    /// <summary>The <see cref="SeedAsync"/> deck, for an existing owner.</summary>
    internal static async Task<Guid> SeedDeckAsync(DeckServicesTestHost host, Guid owner)
    {
        var deckId = await host.CreateDeckAsync(owner);
        await host.PutEntryAsync(owner, deckId, "mainboard", LightningBolt, 1);
        await host.PutEntryAsync(owner, deckId, "mainboard", SolRing, 1);
        await host.PutEntryAsync(owner, deckId, "sideboard", Counterspell, 2);
        await host.PutEntryAsync(owner, deckId, "maybeboard", Forest, 1);
        await host.DesignateAsync(owner, deckId, Atraxa, AtraxaC16);
        return deckId;
    }

    /// <summary>The <see cref="DeckServicesTestHost.Shape"/> text of the given entries and positioned commanders.</summary>
    internal static string Expect(
        (string Section, Guid Oracle, Guid? Print, int Quantity)[] entries,
        (int Position, Guid Oracle, Guid? Print)[] commanders)
    {
        var entryText = entries
            .Select(static entry => $"{entry.Section}|{entry.Oracle}|{entry.Print?.ToString() ?? "-"}|{entry.Quantity}")
            .Order(StringComparer.Ordinal);
        var commanderText = commanders
            .OrderBy(static commander => commander.Position)
            .Select(static commander => $"{commander.Position}|commander|{commander.Oracle}|{commander.Print?.ToString() ?? "-"}");
        return string.Join(";", entryText) + " || " + string.Join(";", commanderText);
    }

    /// <summary>A <c>23503</c> on a deck entry's catalog reference, as PostgreSQL raises it.</summary>
    internal static PostgresException ForeignKeyViolation() => new(
        messageText: "insert or update on table \"deck_entries\" violates foreign key constraint \"deck_entries_oracle_card_id_fkey\"",
        severity: "ERROR",
        invariantSeverity: "ERROR",
        sqlState: "23503",
        detail: null,
        hint: null,
        position: 0,
        internalPosition: 0,
        internalQuery: null,
        where: null,
        schemaName: "public",
        tableName: "deck_entries",
        columnName: null,
        dataTypeName: null,
        constraintName: "deck_entries_oracle_card_id_fkey",
        file: null,
        line: null,
        routine: null);

    internal static void AssertStale(DeckServicesTestHost host, int mark, string mode, string reason)
    {
        var stale = host.Event(1852, mark);
        Assert.Equal(
            ("deck_import", "stale", "apply", mode, reason),
            (stale["route"], stale["outcome"], stale["operation"], stale["mode"], stale["reason"]));
        Assert.Equal([1852], host.EventIds(mark));
    }
}
