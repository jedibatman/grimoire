using Grimoire.Server.Features.Decks.Internal.Construction;
using Grimoire.Server.IntegrationTests.Persistence;
using Npgsql;
using NpgsqlTypes;
using static Grimoire.Server.IntegrationTests.Decks.Construction.DeckCards;
using static Grimoire.Server.IntegrationTests.Decks.Construction.DeckServicesTestHost;

namespace Grimoire.Server.IntegrationTests.Decks.Construction;

/// <summary>
/// Deck creation, metadata, deletion, entries, and commanders through the construction
/// service as the web role: owner scoping, value validation, the lock order and fault points,
/// the single deadlock retry, the frozen construction events, and whole-second timestamps.
/// </summary>
[Collection(DeckConstructionPostgreSqlTestGroup.Name)]
public sealed class DeckConstructionServiceTests(PostgreSqlFixture fixture)
{
    private static readonly string LongName = new('n', 121);

    // 120 grapheme clusters of two UTF-16 units each (e + combining acute).
    private static readonly string CombiningName = string.Concat(Enumerable.Repeat("é", 120));

    [Fact]
    public async Task OwnerCreatesAndUpdatesADeckWithTrimmedValues()
    {
        await using var host = await CreateAsync(fixture);
        var owner = await host.NewUserAsync();
        var mark = host.Mark();

        var created = Assert.IsType<DeckConstructionOutcome.Created>(await host.Construction.CreateAsync(
            owner,
            new DeckCreateRequest("  Mono Red  ", "modern", "  burn it  ", null),
            Cancellation));

        var deck = created.Workspace.Deck;
        Assert.Equal(("Mono Red", "modern", "burn it"), (deck.Name, deck.Format, deck.Notes));
        Assert.Equal((FixedNow, FixedNow), (deck.InsertedAt, deck.UpdatedAt));
        Assert.Empty(created.Workspace.Entries);
        var createdEvent = host.Event(1820, mark);
        Assert.Equal((false, "created", "decks"), ((bool)createdEvent["withImport"]!, createdEvent["outcome"], createdEvent["route"]));
        Assert.IsType<double>(createdEvent["elapsedMs"]);

        host.Clock.Advance(TimeSpan.FromMinutes(5));
        mark = host.Mark();
        var updated = Assert.IsType<DeckConstructionOutcome.Succeeded>(await host.Construction.UpdateMetadataAsync(
            owner,
            deck.Id,
            new DeckMetadataChange(" Burn ", null, "   "),
            Cancellation));

        Assert.Equal(("Burn", "modern", null), (updated.Workspace.Deck.Name, updated.Workspace.Deck.Format, updated.Workspace.Deck.Notes));
        Assert.Equal(FixedNow.AddMinutes(5), updated.Workspace.Deck.UpdatedAt);
        Assert.Equal(FixedNow, updated.Workspace.Deck.InsertedAt);
        Assert.Equal("updated", host.Event(1821, mark)["outcome"]);
    }

    [Fact]
    public async Task AMissingFormatDefaultsToCommanderAndAnUnchangedUpdateWritesNothing()
    {
        await using var host = await CreateAsync(fixture);
        var owner = await host.NewUserAsync();
        var deckId = await host.CreateDeckAsync(owner, "Atraxa", format: null);
        host.Clock.Advance(TimeSpan.FromHours(1));
        var mark = host.Mark();

        var unchanged = Assert.IsType<DeckConstructionOutcome.Succeeded>(await host.Construction.UpdateMetadataAsync(
            owner,
            deckId,
            new DeckMetadataChange(" Atraxa ", "commander", null),
            Cancellation));

        Assert.Equal("commander", unchanged.Workspace.Deck.Format);
        Assert.Equal(FixedNow, unchanged.Workspace.Deck.UpdatedAt);
        Assert.Empty(host.EventIds(mark));
    }

    [Fact]
    public async Task AFormatChangeNeverTouchesEntriesOrCommanders()
    {
        await using var host = await CreateAsync(fixture);
        var owner = await host.NewUserAsync();
        var deckId = await host.CreateDeckAsync(owner);
        await host.PutEntryAsync(owner, deckId, "sideboard", LightningBolt, 2);
        await host.DesignateAsync(owner, deckId, Atraxa);
        var before = await host.ConstructionAsync(owner, deckId);

        Assert.IsType<DeckConstructionOutcome.Succeeded>(await host.Construction.UpdateMetadataAsync(
            owner,
            deckId,
            new DeckMetadataChange(null, "vintage", null),
            Cancellation));

        var after = await host.ConstructionAsync(owner, deckId);
        Assert.Equal("vintage", after.Format);
        Assert.Equal(before.ContentFingerprint, after.ContentFingerprint);
        Assert.Equal(Shape(before), Shape(after));
    }

    public static TheoryData<string?, string?, string?, string, string> InvalidMetadata => new()
    {
        { null, "commander", null, "name", "can't be blank" },
        { "   ", "commander", null, "name", "can't be blank" },
        { LongName, "commander", null, "name", "should be at most 120 character(s)" },
        { "Deck", "Commander", null, "format", "is invalid" },
        { "Deck", "edh", null, "format", "is invalid" },
        { "Deck", "", null, "format", "is invalid" },
        { "Deck", "commander", new string('x', 1_001), "notes", "should be at most 1000 character(s)" }
    };

    [Theory]
    [MemberData(nameof(InvalidMetadata))]
    public async Task InvalidDeckMetadataIsRejectedWithoutPersisting(string? name, string? format, string? notes, string field, string message)
    {
        await using var host = await CreateAsync(fixture);
        var owner = await host.NewUserAsync();
        var mark = host.Mark();

        var invalid = Assert.IsType<DeckConstructionOutcome.Invalid>(await host.Construction.CreateAsync(
            owner,
            new DeckCreateRequest(name, format, notes, "4 Lightning Bolt"),
            Cancellation));

        Assert.Equal([message], invalid.Errors[field]);
        Assert.Empty(await host.Workspaces.ListAsync(owner, Cancellation));
        Assert.Empty(host.EventIds(mark));

        var deckId = await host.CreateDeckAsync(owner, "Kept");
        mark = host.Mark();
        var rejected = Assert.IsType<DeckConstructionOutcome.Invalid>(await host.Construction.UpdateMetadataAsync(
            owner,
            deckId,
            new DeckMetadataChange(name ?? "", format, notes),
            Cancellation));
        Assert.Equal([message], rejected.Errors[field]);
        var kept = await host.ConstructionAsync(owner, deckId);
        Assert.Equal(("Kept", "commander"), (kept.Name, kept.Format));
        Assert.Empty(host.EventIds(mark));
    }

    [Fact]
    public async Task LengthsCountGraphemeClustersAndErrorsAccumulate()
    {
        await using var host = await CreateAsync(fixture);
        var owner = await host.NewUserAsync();

        Assert.IsType<DeckConstructionOutcome.Created>(await host.Construction.CreateAsync(
            owner,
            new DeckCreateRequest(CombiningName, "commander", string.Concat(Enumerable.Repeat("\U0001F600", 1_000)), null),
            Cancellation));

        var invalid = Assert.IsType<DeckConstructionOutcome.Invalid>(await host.Construction.CreateAsync(
            owner,
            new DeckCreateRequest(" ", "nope", new string('x', 1_001), null),
            Cancellation));
        Assert.Equal(["format", "name", "notes"], invalid.Errors.Keys.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task DeckAccessIsIsolatedByOwner()
    {
        await using var host = await CreateAsync(fixture);
        var owner = await host.NewUserAsync();
        var other = await host.NewUserAsync();
        var deckId = await host.CreateDeckAsync(owner, "Mine");
        var workspace = await host.PutEntryAsync(owner, deckId, "mainboard", LightningBolt, 4);
        workspace = await host.DesignateAsync(owner, deckId, Atraxa);
        var entryId = Assert.Single(workspace.Entries).Id;
        var commanderId = Assert.Single(workspace.Commanders).Id;
        await host.CreateDeckAsync(other, "Theirs");
        var before = await host.ConstructionAsync(owner, deckId);
        var mark = host.Mark();

        Assert.Equal(["Theirs"], (await host.Workspaces.ListAsync(other, Cancellation)).Select(static deck => deck.Name));
        Assert.Null(await host.Workspaces.ReadAsync(other, deckId, Cancellation));
        Assert.IsType<DeckConstructionOutcome.NotFound>(await host.Construction.UpdateMetadataAsync(other, deckId, new DeckMetadataChange("", "nope", null), Cancellation));
        Assert.IsType<DeckConstructionOutcome.NotFound>(await host.Construction.DeleteAsync(other, deckId, Cancellation));
        Assert.IsType<DeckConstructionOutcome.NotFound>(await host.Construction.PutEntryAsync(other, deckId, new DeckEntryPut("nope", LightningBolt, null, 0), Cancellation));
        Assert.IsType<DeckConstructionOutcome.NotFound>(await host.Construction.SetEntryQuantityAsync(other, deckId, entryId, -1, Cancellation));
        Assert.IsType<DeckConstructionOutcome.NotFound>(await host.Construction.RemoveEntryAsync(other, deckId, entryId, Cancellation));
        Assert.IsType<DeckConstructionOutcome.NotFound>(await host.Construction.DesignateCommanderAsync(other, deckId, new DeckCommanderDesignation(Krenko, null, "nope"), Cancellation));
        Assert.IsType<DeckConstructionOutcome.NotFound>(await host.Construction.RemoveCommanderAsync(other, deckId, commanderId, Cancellation));
        Assert.IsType<DeckConstructionOutcome.NotFound>(await host.Construction.DeleteAsync(owner, Guid.NewGuid(), Cancellation));

        Assert.Equal(Shape(before), Shape(await host.ConstructionAsync(owner, deckId)));
        Assert.Equal("Mine", (await host.ConstructionAsync(owner, deckId)).Name);
        Assert.Empty(host.EventIds(mark));
    }

    [Fact]
    public async Task OwnerDeletesADeckWithItsEntriesAndCommanders()
    {
        await using var host = await CreateAsync(fixture);
        var owner = await host.NewUserAsync();
        var deckId = await host.CreateDeckAsync(owner);
        await host.PutEntryAsync(owner, deckId, "mainboard", LightningBolt, 4);
        await host.DesignateAsync(owner, deckId, Atraxa);
        var mark = host.Mark();

        Assert.IsType<DeckConstructionOutcome.Deleted>(await host.Construction.DeleteAsync(owner, deckId, Cancellation));

        Assert.Equal("deleted", host.Event(1822, mark)["outcome"]);
        Assert.Equal(0L, await CountAsync(host, "SELECT count(*) FROM public.decks WHERE id = @deck", deckId));
        Assert.Equal(0L, await CountAsync(host, "SELECT count(*) FROM public.deck_entries WHERE deck_id = @deck", deckId));
        Assert.Equal(0L, await CountAsync(host, "SELECT count(*) FROM public.deck_commanders WHERE deck_id = @deck", deckId));
        Assert.IsType<DeckConstructionOutcome.NotFound>(await host.Construction.DeleteAsync(owner, deckId, Cancellation));
    }

    [Fact]
    public async Task EntriesAreKeyedBySectionCardAndPrintAndARepeatedSaveReplacesTheQuantity()
    {
        await using var host = await CreateAsync(fixture);
        var owner = await host.NewUserAsync();
        var deckId = await host.CreateDeckAsync(owner);
        var mark = host.Mark();

        await host.PutEntryAsync(owner, deckId, "mainboard", CommandTower, 1);
        host.Clock.Advance(TimeSpan.FromSeconds(1));
        await host.PutEntryAsync(owner, deckId, "mainboard", CommandTower, 3);
        host.Clock.Advance(TimeSpan.FromSeconds(1));
        await host.PutEntryAsync(owner, deckId, "sideboard", CommandTower, 2);
        host.Clock.Advance(TimeSpan.FromSeconds(1));
        await host.PutEntryAsync(owner, deckId, "mainboard", CommandTower, 1, CommandTowerCmd);
        var workspace = await host.PutEntryAsync(owner, deckId, "maybeboard", CommandTower, int.MaxValue, CommandTowerCmd);

        Assert.Equal(
            [
                ("mainboard", (Guid?)null, 3),
                ("mainboard", CommandTowerCmd, 1),
                ("sideboard", null, 2),
                ("maybeboard", CommandTowerCmd, int.MaxValue)
            ],
            workspace.Entries.Select(static entry => (DeckConstructionTokens.ToToken(entry.Section), entry.CatalogPrintId, entry.Quantity)));
        Assert.Equal(
            [("added", "mainboard"), ("updated", "mainboard"), ("added", "sideboard"), ("added", "mainboard"), ("added", "maybeboard")],
            host.Events(1823, mark).Select(static properties => ((string)properties["change"]!, (string)properties["section"]!)));
        Assert.All(host.Events(1823, mark), static properties => Assert.Equal("committed", properties["outcome"]));
        Assert.Equal("Command Tower", workspace.Entries[0].Card!.Name);
        Assert.Equal(CommandTowerCmd, workspace.Entries[1].Card!.DisplayPrint!.Id);
    }

    public static TheoryData<string?, string, long, string, string> InvalidEntries => new()
    {
        { "mainboard", "bolt", 0, "quantity", "must be greater than 0" },
        { "mainboard", "bolt", -3, "quantity", "must be greater than 0" },
        { "mainboard", "bolt", 2_147_483_648, "quantity", "must be less than or equal to 2147483647" },
        { "commander", "bolt", 1, "section", "is invalid" },
        { "Mainboard", "bolt", 1, "section", "is invalid" },
        { null, "bolt", 1, "section", "is invalid" },
        { "mainboard", "missing", 1, "oracleCardId", "does not exist" },
        { "mainboard", "atraxa", 1, "oracleCardId", "is already selected as a commander" },
        { "mainboard", "missing-print", 1, "catalogPrintId", "does not exist" },
        { "mainboard", "other-print", 1, "catalogPrintId", "does not belong to the selected card" }
    };

    [Theory]
    [MemberData(nameof(InvalidEntries))]
    public async Task InvalidEntriesAreRejectedWithoutChangingTheDeck(string? section, string card, long quantity, string field, string message)
    {
        await using var host = await CreateAsync(fixture);
        var owner = await host.NewUserAsync();
        var deckId = await host.CreateDeckAsync(owner);
        await host.PutEntryAsync(owner, deckId, "mainboard", LightningBolt, 4);
        await host.DesignateAsync(owner, deckId, Atraxa);
        var before = await host.ConstructionAsync(owner, deckId);
        var (oracle, print) = card switch
        {
            "bolt" => (LightningBolt, (Guid?)null),
            "missing" => (Guid.NewGuid(), null),
            "atraxa" => (Atraxa, null),
            "missing-print" => (LightningBolt, Guid.NewGuid()),
            "other-print" => (LightningBolt, CommandTowerCmd),
            _ => throw new ArgumentOutOfRangeException(nameof(card))
        };
        var mark = host.Mark();

        var invalid = Assert.IsType<DeckConstructionOutcome.Invalid>(await host.Construction.PutEntryAsync(
            owner,
            deckId,
            new DeckEntryPut(section, oracle, print, quantity),
            Cancellation));

        Assert.Equal([message], invalid.Errors[field]);
        Assert.Equal(before.ContentFingerprint, (await host.ConstructionAsync(owner, deckId)).ContentFingerprint);
        Assert.Empty(host.EventIds(mark));
    }

    [Fact]
    public async Task AQuantityChangeUpdatesAndZeroRemovesTheEntry()
    {
        await using var host = await CreateAsync(fixture);
        var owner = await host.NewUserAsync();
        var deckId = await host.CreateDeckAsync(owner);
        var otherDeck = await host.CreateDeckAsync(owner, "Other");
        var otherEntry = Assert.Single((await host.PutEntryAsync(owner, otherDeck, "mainboard", Island, 1)).Entries).Id;
        var entryId = Assert.Single((await host.PutEntryAsync(owner, deckId, "sideboard", LightningBolt, 4)).Entries).Id;
        var mark = host.Mark();

        var updated = Assert.IsType<DeckConstructionOutcome.Succeeded>(await host.Construction.SetEntryQuantityAsync(owner, deckId, entryId, 2, Cancellation));
        Assert.Equal(2, Assert.Single(updated.Workspace.Entries).Quantity);

        Assert.Equal(["quantity"], Assert.IsType<DeckConstructionOutcome.Invalid>(await host.Construction.SetEntryQuantityAsync(owner, deckId, entryId, -1, Cancellation)).Errors.Keys);
        Assert.Equal(
            ["must be less than or equal to 2147483647"],
            Assert.IsType<DeckConstructionOutcome.Invalid>(await host.Construction.SetEntryQuantityAsync(owner, deckId, entryId, 2_147_483_648, Cancellation)).Errors["quantity"]);
        Assert.IsType<DeckConstructionOutcome.ItemNotFound>(await host.Construction.SetEntryQuantityAsync(owner, deckId, null, 1, Cancellation));
        Assert.IsType<DeckConstructionOutcome.ItemNotFound>(await host.Construction.SetEntryQuantityAsync(owner, deckId, Guid.NewGuid(), -1, Cancellation));
        Assert.IsType<DeckConstructionOutcome.ItemNotFound>(await host.Construction.SetEntryQuantityAsync(owner, deckId, otherEntry, 1, Cancellation));

        var removed = Assert.IsType<DeckConstructionOutcome.Succeeded>(await host.Construction.SetEntryQuantityAsync(owner, deckId, entryId, 0, Cancellation));
        Assert.Empty(removed.Workspace.Entries);
        Assert.Equal(
            [("updated", "sideboard"), ("removed", "sideboard")],
            host.Events(1823, mark).Select(static properties => ((string)properties["change"]!, (string)properties["section"]!)));
    }

    [Fact]
    public async Task RemovingAnEntryNeedsAnEntryOfThatDeck()
    {
        await using var host = await CreateAsync(fixture);
        var owner = await host.NewUserAsync();
        var deckId = await host.CreateDeckAsync(owner);
        var entryId = Assert.Single((await host.PutEntryAsync(owner, deckId, "maybeboard", LightningBolt, 4)).Entries).Id;
        var mark = host.Mark();

        Assert.IsType<DeckConstructionOutcome.ItemNotFound>(await host.Construction.RemoveEntryAsync(owner, deckId, Guid.NewGuid(), Cancellation));
        Assert.Empty(Assert.IsType<DeckConstructionOutcome.Succeeded>(await host.Construction.RemoveEntryAsync(owner, deckId, entryId, Cancellation)).Workspace.Entries);
        Assert.IsType<DeckConstructionOutcome.ItemNotFound>(await host.Construction.RemoveEntryAsync(owner, deckId, entryId, Cancellation));

        var removed = host.Event(1823, mark);
        Assert.Equal(("removed", "maybeboard"), (removed["change"], removed["section"]));
    }

    [Fact]
    public async Task DesignatingACommanderMovesItIntoTheCommandZone()
    {
        await using var host = await CreateAsync(fixture);
        var owner = await host.NewUserAsync();
        var deckId = await host.CreateDeckAsync(owner);
        await host.PutEntryAsync(owner, deckId, "mainboard", Thrasios, 1);
        await host.PutEntryAsync(owner, deckId, "sideboard", Thrasios, 1, ThrasiosC16);
        await host.PutEntryAsync(owner, deckId, "mainboard", Island, 10);
        var mark = host.Mark();

        var first = await host.DesignateAsync(owner, deckId, Thrasios, ThrasiosC16, "partner");
        var second = await host.DesignateAsync(owner, deckId, Tymna);

        var thrasios = first.Commanders.Single();
        Assert.Equal((0, "partner", Thrasios, ThrasiosC16), (thrasios.Position, thrasios.Role, thrasios.OracleCardId, thrasios.CatalogPrintId));
        Assert.Equal([Island], first.Entries.Select(static entry => entry.OracleCardId));
        Assert.Equal(
            [(0, "partner", Thrasios), (1, "commander", Tymna)],
            second.Commanders.Select(static commander => (commander.Position, commander.Role, commander.OracleCardId)));
        Assert.NotEqual(second.Commanders[0].DesignationId, second.Commanders[1].DesignationId);
        Assert.NotEqual(second.Commanders[0].Id, second.Commanders[0].DesignationId);
        Assert.Equal(
            [("designated", 1), ("designated", 2)],
            host.Events(1824, mark).Select(static properties => ((string)properties["change"]!, (int)properties["commanderCount"]!)));
    }

    [Fact]
    public async Task InvalidDesignationsAreRejected()
    {
        await using var host = await CreateAsync(fixture);
        var owner = await host.NewUserAsync();
        var deckId = await host.CreateDeckAsync(owner, format: "modern");
        await host.DesignateAsync(owner, deckId, Atraxa);
        var before = await host.ConstructionAsync(owner, deckId);

        async Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> Invalid(Guid oracle, Guid? print, string? role) =>
            Assert.IsType<DeckConstructionOutcome.Invalid>(await host.Construction.DesignateCommanderAsync(
                owner,
                deckId,
                new DeckCommanderDesignation(oracle, print, role),
                Cancellation)).Errors;

        Assert.Equal(["has already been taken"], (await Invalid(Atraxa, null, null))["oracleCardId"]);
        Assert.Equal(["is invalid"], (await Invalid(Krenko, null, "Partner"))["role"]);
        Assert.Equal(["is invalid"], (await Invalid(Krenko, null, "companion"))["role"]);
        Assert.Equal(["does not exist"], (await Invalid(Guid.NewGuid(), null, null))["oracleCardId"]);
        Assert.Equal(["does not exist"], (await Invalid(Krenko, Guid.NewGuid(), null))["catalogPrintId"]);
        Assert.Equal(["does not belong to the selected card"], (await Invalid(Krenko, AtraxaC16, null))["catalogPrintId"]);
        Assert.Equal(before.ContentFingerprint, (await host.ConstructionAsync(owner, deckId)).ContentFingerprint);
    }

    [Fact]
    public async Task RemovingACommanderCreatesNoEntryAndKeepsPositions()
    {
        await using var host = await CreateAsync(fixture);
        var owner = await host.NewUserAsync();
        var deckId = await host.CreateDeckAsync(owner);
        await host.DesignateAsync(owner, deckId, Thrasios, role: "partner");
        var workspace = await host.DesignateAsync(owner, deckId, Tymna, role: "partner");
        var mark = host.Mark();

        Assert.IsType<DeckConstructionOutcome.ItemNotFound>(await host.Construction.RemoveCommanderAsync(owner, deckId, null, Cancellation));
        var removed = Assert.IsType<DeckConstructionOutcome.Succeeded>(await host.Construction.RemoveCommanderAsync(
            owner,
            deckId,
            workspace.Commanders[0].Id,
            Cancellation));
        Assert.Empty(removed.Workspace.Entries);
        Assert.Equal([(1, Tymna)], removed.Workspace.Commanders.Select(static commander => (commander.Position, commander.OracleCardId)));

        var appended = await host.DesignateAsync(owner, deckId, Krenko);
        Assert.Equal([1, 2], appended.Commanders.Select(static commander => commander.Position));
        Assert.Equal(
            [("removed", 1), ("designated", 2)],
            host.Events(1824, mark).Select(static properties => ((string)properties["change"]!, (int)properties["commanderCount"]!)));
    }

    [Fact]
    public async Task WritesTruncateTheClockToWholeSeconds()
    {
        await using var host = await CreateAsync(fixture, new DateTimeOffset(2026, 11, 24, 11, 59, 59, 999, TimeSpan.Zero));
        var owner = await host.NewUserAsync();
        var deckId = await host.CreateDeckAsync(owner);
        host.Clock.Advance(TimeSpan.FromMilliseconds(701));
        await host.PutEntryAsync(owner, deckId, "mainboard", LightningBolt, 1);
        await host.DesignateAsync(owner, deckId, Atraxa);
        await host.Construction.UpdateMetadataAsync(owner, deckId, new DeckMetadataChange("Renamed", null, null), Cancellation);

        Assert.Equal(
            "2026-11-24 11:59:59|2026-11-24 12:00:00",
            await TextAsync(host, "SELECT inserted_at::text || '|' || updated_at::text FROM public.decks WHERE id = @deck", deckId));
        Assert.Equal(
            "2026-11-24 12:00:00|2026-11-24 12:00:00",
            await TextAsync(host, "SELECT inserted_at::text || '|' || updated_at::text FROM public.deck_entries WHERE deck_id = @deck", deckId));
        Assert.Equal(
            "2026-11-24 12:00:00|2026-11-24 12:00:00",
            await TextAsync(host, "SELECT inserted_at::text || '|' || updated_at::text FROM public.deck_commanders WHERE deck_id = @deck", deckId));
    }

    [Fact]
    public async Task AnEntryPutLocksTheDeckThenTheCatalogRowsWithoutTableLocks()
    {
        await using var host = await CreateAsync(fixture);
        var owner = await host.NewUserAsync();
        var deckId = await host.CreateDeckAsync(owner);
        await host.PutEntryAsync(owner, deckId, "mainboard", Island, 1, null);
        var held = host.Faults.Hold(DeckConstructionFaultPoint.AfterCatalogLocks, DeckMutationKind.Entry);

        var put = host.Construction.PutEntryAsync(owner, deckId, new DeckEntryPut("mainboard", CommandTower, CommandTowerCmd, 1), Cancellation);
        await held.Reached;
        try
        {
            Assert.False(await host.CanLockForUpdateNowAsync("public.decks", deckId));
            Assert.False(await host.CanLockForUpdateNowAsync("public.catalog_oracle_cards", CommandTower));
            Assert.False(await host.CanLockForUpdateNowAsync("public.catalog_oracle_cards", Island));
            Assert.False(await host.CanLockForUpdateNowAsync("public.catalog_prints", CommandTowerCmd));
            Assert.True(await host.CanLockForUpdateNowAsync("public.catalog_oracle_cards", LightningBolt));
            Assert.Equal(["AccessShareLock"], await host.RelationLockModesAsync("public.deck_entries"));
            Assert.Equal(["AccessShareLock"], await host.RelationLockModesAsync("public.deck_commanders"));
        }
        finally
        {
            held.Open();
        }

        Assert.IsType<DeckConstructionOutcome.Succeeded>(await put);
        Assert.Equal(
            [(DeckConstructionFaultPoint.AfterDeckLock, 1), (DeckConstructionFaultPoint.AfterCatalogLocks, 1), (DeckConstructionFaultPoint.BeforeCommit, 1)],
            host.Faults.VisitsOf(DeckMutationKind.Entry).TakeLast(3));
    }

    [Fact]
    public async Task MutationsWithoutACatalogReferenceTakeOnlyTheDeckLock()
    {
        await using var host = await CreateAsync(fixture);
        var owner = await host.NewUserAsync();
        var deckId = await host.CreateDeckAsync(owner);
        var workspace = await host.PutEntryAsync(owner, deckId, "mainboard", Island, 2);
        workspace = await host.DesignateAsync(owner, deckId, Atraxa);
        var entryId = workspace.Entries.Single().Id;

        var held = host.Faults.Hold(DeckConstructionFaultPoint.BeforeCommit, DeckMutationKind.Entry);
        var change = host.Construction.SetEntryQuantityAsync(owner, deckId, entryId, 3, Cancellation);
        await held.Reached;
        try
        {
            Assert.True(await host.CanLockForUpdateNowAsync("public.catalog_oracle_cards", Island));
            Assert.True(await host.CanLockForUpdateNowAsync("public.catalog_oracle_cards", Atraxa));
            Assert.False(await host.CanLockForUpdateNowAsync("public.decks", deckId));
        }
        finally
        {
            held.Open();
        }

        Assert.IsType<DeckConstructionOutcome.Succeeded>(await change);
        Assert.IsType<DeckConstructionOutcome.Succeeded>(await host.Construction.RemoveCommanderAsync(owner, deckId, workspace.Commanders.Single().Id, Cancellation));
        Assert.IsType<DeckConstructionOutcome.Succeeded>(await host.Construction.RemoveEntryAsync(owner, deckId, entryId, Cancellation));
        Assert.IsType<DeckConstructionOutcome.Succeeded>(await host.Construction.UpdateMetadataAsync(owner, deckId, new DeckMetadataChange("x", null, null), Cancellation));
        Assert.IsType<DeckConstructionOutcome.Deleted>(await host.Construction.DeleteAsync(owner, deckId, Cancellation));

        Assert.DoesNotContain(host.Faults.Visits, static visit =>
            visit.Point == DeckConstructionFaultPoint.AfterCatalogLocks &&
            visit.Kind is DeckMutationKind.Update or DeckMutationKind.Delete);
        Assert.Equal(
            [DeckConstructionFaultPoint.AfterDeckLock, DeckConstructionFaultPoint.BeforeCommit],
            host.Faults.VisitsOf(DeckMutationKind.Commander).TakeLast(2).Select(static visit => visit.Point));
    }

    [Fact]
    public async Task AManualMutationRetriesOneDeadlockAndCommits()
    {
        await using var host = await CreateAsync(fixture);
        var owner = await host.NewUserAsync();
        var deckId = await host.CreateDeckAsync(owner);
        host.Faults.Deadlock(DeckConstructionFaultPoint.AfterCatalogLocks, DeckMutationKind.Entry, attempt: 1);
        var mark = host.Mark();

        var workspace = await host.PutEntryAsync(owner, deckId, "mainboard", LightningBolt, 4);

        Assert.Equal(4, Assert.Single(workspace.Entries).Quantity);
        var retried = host.Event(1825, mark);
        Assert.Equal(("entry", "committed", "decks"), (retried["kind"], retried["outcome"], retried["route"]));
        Assert.Equal("added", host.Event(1823, mark)["change"]);
        Assert.Equal(
            [1, 1, 2, 2, 2],
            host.Faults.VisitsOf(DeckMutationKind.Entry).Select(static visit => visit.Attempt));
    }

    public static TheoryData<string> ManualMutations => ["entry put", "entry patch", "entry delete", "commander designation", "commander removal"];

    /// <summary>
    /// "A retried manual mutation deadlocks again": each manual entry and commander mutation
    /// whose retry also deadlocks answers conflict, writes no entry or commander row, emits
    /// one retry event, and makes no third attempt.
    /// </summary>
    [Theory]
    [MemberData(nameof(ManualMutations))]
    public async Task ASecondDeadlockAnswersConflictAndWritesNothing(string mutation)
    {
        await using var host = await CreateAsync(fixture);
        var owner = await host.NewUserAsync();
        var deckId = await host.CreateDeckAsync(owner);
        var entryId = Assert.Single((await host.PutEntryAsync(owner, deckId, "mainboard", Island, 5)).Entries).Id;
        var commanderId = Assert.Single((await host.DesignateAsync(owner, deckId, Atraxa)).Commanders).Id;
        var before = await host.ConstructionAsync(owner, deckId);
        var kind = mutation.StartsWith("entry", StringComparison.Ordinal) ? DeckMutationKind.Entry : DeckMutationKind.Commander;
        var earlierVisits = host.Faults.VisitsOf(kind).Count;
        host.Faults.Deadlock(DeckConstructionFaultPoint.BeforeCommit, kind, attempt: 1);
        host.Faults.Deadlock(DeckConstructionFaultPoint.BeforeCommit, kind, attempt: 2);
        var mark = host.Mark();

        var outcome = mutation switch
        {
            "entry put" => await host.Construction.PutEntryAsync(owner, deckId, new DeckEntryPut("mainboard", LightningBolt, null, 4), Cancellation),
            "entry patch" => await host.Construction.SetEntryQuantityAsync(owner, deckId, entryId, 2, Cancellation),
            "entry delete" => await host.Construction.RemoveEntryAsync(owner, deckId, entryId, Cancellation),
            "commander designation" => await host.Construction.DesignateCommanderAsync(owner, deckId, new DeckCommanderDesignation(Island, null, null), Cancellation),
            "commander removal" => await host.Construction.RemoveCommanderAsync(owner, deckId, commanderId, Cancellation),
            _ => throw new ArgumentOutOfRangeException(nameof(mutation), mutation, null)
        };

        Assert.IsType<DeckConstructionOutcome.Conflict>(outcome);
        var after = await host.ConstructionAsync(owner, deckId);
        Assert.Equal(Shape(before), Shape(after));
        Assert.Equal(before.ContentFingerprint, after.ContentFingerprint);
        Assert.Equal([1825], host.EventIds(mark));
        var retried = host.Event(1825, mark);
        Assert.Equal((DeckMutationKindTokens.ToToken(kind), "conflict"), (retried["kind"], retried["outcome"]));
        var visits = host.Faults.VisitsOf(kind).Skip(earlierVisits).ToList();
        Assert.Equal(
            [1, 2],
            visits.Where(static visit => visit.Point == DeckConstructionFaultPoint.BeforeCommit).Select(static visit => visit.Attempt));
        Assert.All(visits, static visit => Assert.InRange(visit.Attempt, 1, 2));
    }

    /// <summary>
    /// "Address another deck's entry": removing or changing an entry, or removing a commander,
    /// through another deck the same owner holds answers item-not-found, and neither deck
    /// changes.
    /// </summary>
    [Fact]
    public async Task AnotherDecksEntryOrCommanderIsNotFoundAndNeitherDeckChanges()
    {
        await using var host = await CreateAsync(fixture);
        var owner = await host.NewUserAsync();
        var first = await host.CreateDeckAsync(owner, "First");
        var second = await host.CreateDeckAsync(owner, "Second");
        var entryId = Assert.Single((await host.PutEntryAsync(owner, first, "mainboard", Island, 3)).Entries).Id;
        var commanderId = Assert.Single((await host.DesignateAsync(owner, first, Atraxa)).Commanders).Id;
        await host.PutEntryAsync(owner, second, "mainboard", Island, 3);
        await host.DesignateAsync(owner, second, Atraxa);
        var firstBefore = await host.ConstructionAsync(owner, first);
        var secondBefore = await host.ConstructionAsync(owner, second);
        var mark = host.Mark();

        Assert.IsType<DeckConstructionOutcome.ItemNotFound>(await host.Construction.RemoveEntryAsync(owner, second, entryId, Cancellation));
        Assert.IsType<DeckConstructionOutcome.ItemNotFound>(await host.Construction.SetEntryQuantityAsync(owner, second, entryId, 1, Cancellation));
        Assert.IsType<DeckConstructionOutcome.ItemNotFound>(await host.Construction.SetEntryQuantityAsync(owner, second, entryId, 0, Cancellation));
        Assert.IsType<DeckConstructionOutcome.ItemNotFound>(await host.Construction.RemoveCommanderAsync(owner, second, commanderId, Cancellation));

        foreach (var (deckId, before) in new[] { (first, firstBefore), (second, secondBefore) })
        {
            var after = await host.ConstructionAsync(owner, deckId);
            Assert.Equal(Shape(before), Shape(after));
            Assert.Equal(before.ContentFingerprint, after.ContentFingerprint);
            Assert.Equal(before.Entries.Select(static entry => entry.Id), after.Entries.Select(static entry => entry.Id));
            Assert.Equal(before.Commanders.Select(static commander => commander.Id), after.Commanders.Select(static commander => commander.Id));
        }

        Assert.Empty(host.EventIds(mark));
    }

    [Fact]
    public async Task ARetryThatEndsNotFoundEmitsNoRetryEvent()
    {
        await using var host = await CreateAsync(fixture);
        var owner = await host.NewUserAsync();
        var deckId = await host.CreateDeckAsync(owner);
        Task<DeckConstructionOutcome>? deletion = null;
        host.Faults.Run(DeckConstructionFaultPoint.AfterDeckLock, DeckMutationKind.Update, 1, async token =>
        {
            // A deletion queues on the deck lock, so it runs before the retry relocks.
            deletion = host.Construction.DeleteAsync(owner, deckId, token);
            await host.WaitForLockWaitersAsync("FOR UPDATE");
            throw new PostgresException("deadlock detected", "ERROR", "ERROR", "40P01");
        });
        var mark = host.Mark();

        Assert.IsType<DeckConstructionOutcome.NotFound>(await host.Construction.UpdateMetadataAsync(
            owner,
            deckId,
            new DeckMetadataChange("Renamed", null, null),
            Cancellation));

        Assert.IsType<DeckConstructionOutcome.Deleted>(await deletion!);
        Assert.Equal([1822], host.EventIds(mark));
    }

    [Fact]
    public async Task ACatalogRowGoneBeforeTheLockAnswersConflict()
    {
        await using var host = await CreateAsync(fixture);
        var owner = await host.NewUserAsync();
        var deckId = await host.CreateDeckAsync(owner);
        var vanishing = Guid.Parse("d7000000-0000-4000-8000-000000000001");
        await host.InsertSyntheticCardsAsync((vanishing, "Vanishing Relic"));
        host.Faults.Run(DeckConstructionFaultPoint.AfterDeckLock, DeckMutationKind.Entry, 1, token =>
            host.Fixture.ExecuteMigratorAsync($"DELETE FROM public.catalog_oracle_cards WHERE id = '{vanishing}'", token));
        var mark = host.Mark();

        Assert.IsType<DeckConstructionOutcome.Conflict>(await host.Construction.PutEntryAsync(
            owner,
            deckId,
            new DeckEntryPut("mainboard", vanishing, null, 1),
            Cancellation));

        Assert.Empty((await host.ConstructionAsync(owner, deckId)).Entries);
        Assert.Empty(host.EventIds(mark));
    }

    [Fact]
    public async Task AnUnreadableCatalogAnswersConflictAfterTheOwnerCheck()
    {
        await using var host = await CreateAsync(fixture);
        var owner = await host.NewUserAsync();
        var other = await host.NewUserAsync();
        var deckId = await host.CreateDeckAsync(owner);
        await host.Fixture.ExecuteMigratorAsync("REVOKE SELECT ON TABLE public.catalog_oracle_cards FROM grimoire_web", Cancellation);
        try
        {
            Assert.IsType<DeckConstructionOutcome.NotFound>(await host.Construction.PutEntryAsync(
                other,
                deckId,
                new DeckEntryPut("mainboard", LightningBolt, null, 1),
                Cancellation));
            Assert.Equal(
                ["is invalid"],
                Assert.IsType<DeckConstructionOutcome.Invalid>(await host.Construction.PutEntryAsync(
                    owner,
                    deckId,
                    new DeckEntryPut("nope", LightningBolt, null, 1),
                    Cancellation)).Errors["section"]);
            Assert.IsType<DeckConstructionOutcome.Conflict>(await host.Construction.PutEntryAsync(
                owner,
                deckId,
                new DeckEntryPut("mainboard", LightningBolt, null, 1),
                Cancellation));
        }
        finally
        {
            await host.Fixture.ExecuteMigratorAsync("GRANT SELECT ON TABLE public.catalog_oracle_cards TO grimoire_web", Cancellation);
        }
    }

    private static async Task<long> CountAsync(DeckServicesTestHost host, string sql, Guid deckId) =>
        (long)(await ScalarAsync(host, sql, deckId))!;

    private static async Task<string> TextAsync(DeckServicesTestHost host, string sql, Guid deckId) =>
        (string)(await ScalarAsync(host, sql, deckId))!;

    private static async Task<object?> ScalarAsync(DeckServicesTestHost host, string sql, Guid deckId)
    {
        await using var connection = new NpgsqlConnection(host.Fixture.AdminConnectionString);
        await connection.OpenAsync(Cancellation);
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("deck", NpgsqlDbType.Uuid, deckId);
        return await command.ExecuteScalarAsync(Cancellation);
    }
}
