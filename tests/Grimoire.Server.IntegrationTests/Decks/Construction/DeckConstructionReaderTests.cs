using System.Text.Json;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Decks.Contracts;
using Grimoire.Server.Features.Decks.Internal.Construction;
using Grimoire.Server.IntegrationTests.Persistence;
using Npgsql;
using NpgsqlTypes;
using static Grimoire.Server.IntegrationTests.Decks.Construction.DeckCards;
using static Grimoire.Server.IntegrationTests.Decks.Construction.DeckServicesTestHost;

namespace Grimoire.Server.IntegrationTests.Decks.Construction;

/// <summary>
/// The published construction reader, the workspace reader, and the default Commander
/// validation form: owner scope, second precision, list orders, card presentation, and the
/// default form reading the latest banlist snapshot and Commander readiness at call time.
/// </summary>
[Collection(DeckConstructionPostgreSqlTestGroup.Name)]
public sealed class DeckConstructionReaderTests(PostgreSqlFixture fixture)
{
    private static readonly Guid LatestCommanderSnapshot = Guid.Parse("b1000000-0000-4000-8000-000000000001");

    [Fact]
    public async Task TheReaderReturnsEveryConstructionFieldForTheOwnerOnly()
    {
        await using var host = await CreateAsync(fixture);
        var owner = await host.NewUserAsync();
        var other = await host.NewUserAsync();
        var deckId = await host.CreateDeckAsync(owner, "Atraxa Superfriends");
        await host.PutEntryAsync(owner, deckId, "mainboard", CommandTower, 1, CommandTowerCmd);
        await host.PutEntryAsync(owner, deckId, "sideboard", LightningBolt, 2);
        var workspace = await host.DesignateAsync(owner, deckId, Atraxa, AtraxaC16);

        var construction = Assert.IsType<DecksResult<DeckConstruction?>.Available>(
            await host.Reader.ReadAsync(owner, deckId, Cancellation)).Value;

        Assert.NotNull(construction);
        Assert.Equal((deckId, "Atraxa Superfriends", "commander", FixedNow, FixedNow), (construction.Id, construction.Name, construction.Format, construction.InsertedAt, construction.UpdatedAt));
        Assert.Equal(workspace.DeckFingerprint, construction.ContentFingerprint);
        Assert.Equal(64, construction.ContentFingerprint.Length);
        Assert.Equal(
            [("mainboard", CommandTower, (Guid?)CommandTowerCmd, 1), ("sideboard", LightningBolt, null, 2)],
            construction.Entries.Select(static entry => (entry.Section, entry.OracleCardId, entry.CatalogPrintId, entry.Quantity)).OrderBy(static entry => entry.Section));
        var commander = Assert.Single(construction.Commanders);
        var designated = Assert.Single(workspace.Commanders);
        Assert.Equal(
            (designated.Id, 0, "commander", designated.DesignationId, Atraxa, (Guid?)AtraxaC16, FixedNow),
            (commander.Id, commander.Position, commander.Role, commander.DesignationId, commander.OracleCardId, commander.CatalogPrintId, commander.InsertedAt));

        Assert.Null(Assert.IsType<DecksResult<DeckConstruction?>.Available>(await host.Reader.ReadAsync(other, deckId, Cancellation)).Value);
        Assert.Null(Assert.IsType<DecksResult<DeckConstruction?>.Available>(await host.Reader.ReadAsync(owner, Guid.NewGuid(), Cancellation)).Value);
    }

    [Fact]
    public async Task AMetadataUpdateLateInASecondStoresAndReadsTheWholeSecond()
    {
        await using var host = await CreateAsync(fixture);
        var owner = await host.NewUserAsync();
        var deckId = await host.CreateDeckAsync(owner);
        host.Clock.Advance(new DateTimeOffset(2026, 11, 25, 12, 0, 0, 700, TimeSpan.Zero) - FixedNow);

        Assert.IsType<DeckConstructionOutcome.Succeeded>(await host.Construction.UpdateMetadataAsync(
            owner,
            deckId,
            new DeckMetadataChange("Renamed", null, null),
            Cancellation));

        await using var connection = new NpgsqlConnection(fixture.AdminConnectionString);
        await connection.OpenAsync(Cancellation);
        await using var command = new NpgsqlCommand("SELECT updated_at::text FROM public.decks WHERE id = @deck", connection);
        command.Parameters.AddWithValue("deck", NpgsqlDbType.Uuid, deckId);
        Assert.Equal("2026-11-25 12:00:00", await command.ExecuteScalarAsync(Cancellation));
        var construction = Assert.IsType<DecksResult<DeckConstruction?>.Available>(await host.Reader.ReadAsync(owner, deckId, Cancellation)).Value!;
        Assert.Equal(new DateTimeOffset(2026, 11, 25, 12, 0, 0, TimeSpan.Zero), construction.UpdatedAt);
        Assert.Equal(TimeSpan.Zero, construction.UpdatedAt.Offset);
    }

    [Fact]
    public async Task CommanderDeckSummariesListOnlyTheCallersCommanderDecksByLowerNameThenInsertion()
    {
        await using var host = await CreateAsync(fixture);
        var owner = await host.NewUserAsync();
        var other = await host.NewUserAsync();
        var beta = await host.CreateDeckAsync(owner, "beta");
        host.Clock.Advance(TimeSpan.FromSeconds(1));
        var upperAlpha = await host.CreateDeckAsync(owner, "Alpha");
        host.Clock.Advance(TimeSpan.FromSeconds(1));
        var lowerAlpha = await host.CreateDeckAsync(owner, "alpha");
        await host.CreateDeckAsync(owner, "Aardvark", "modern");
        await host.CreateDeckAsync(other, "Aaa");

        var summaries = Assert.IsType<DecksResult<IReadOnlyList<DeckSummary>>.Available>(
            await host.Reader.ListCommanderDecksAsync(owner, Cancellation)).Value;

        Assert.Equal([upperAlpha, lowerAlpha, beta], summaries.Select(static summary => summary.Id));
        Assert.All(summaries, static summary => Assert.Equal("commander", summary.Format));
        Assert.Equal(FixedNow.AddSeconds(1), summaries[0].InsertedAt);
    }

    [Fact]
    public async Task TheWorkspaceListFollowsMetadataEdits()
    {
        await using var host = await CreateAsync(fixture);
        var owner = await host.NewUserAsync();
        var first = await host.CreateDeckAsync(owner, "First");
        host.Clock.Advance(TimeSpan.FromSeconds(1));
        var second = await host.CreateDeckAsync(owner, "Second");
        var third = await host.CreateDeckAsync(owner, "third");
        var fourth = await host.CreateDeckAsync(owner, "Third");
        host.Clock.Advance(TimeSpan.FromSeconds(1));
        await host.PutEntryAsync(owner, second, "mainboard", Island, 1);

        // A quantity change leaves updated_at alone; ties fall to lower(name) and then the identifier.
        var ids = (await host.Workspaces.ListAsync(owner, Cancellation)).Select(static deck => deck.Id).ToList();
        Assert.Equal(second, ids[0]);
        Assert.Equal(
            new[] { third, fourth }.OrderBy(static id => id.ToString("D"), StringComparer.Ordinal),
            ids[1..3]);
        Assert.Equal(first, ids[3]);

        await host.Construction.UpdateMetadataAsync(owner, first, new DeckMetadataChange("First!", null, null), Cancellation);
        Assert.Equal(first, (await host.Workspaces.ListAsync(owner, Cancellation))[0].Id);
    }

    [Fact]
    public async Task TheWorkspacePresentsEachCardFromTheReportsOneCardRead()
    {
        await using var host = await CreateAsync(fixture);
        var owner = await host.NewUserAsync();
        var deckId = await host.CreateDeckAsync(owner);
        host.Clock.Advance(TimeSpan.FromSeconds(1));
        await host.PutEntryAsync(owner, deckId, "maybeboard", Island, 1);
        await host.PutEntryAsync(owner, deckId, "sideboard", WearTear, 1);
        await host.PutEntryAsync(owner, deckId, "mainboard", CommandTower, 1, CommandTowerCmd);
        host.Clock.Advance(TimeSpan.FromSeconds(1));
        await host.PutEntryAsync(owner, deckId, "mainboard", Krenko, 1);
        await host.DesignateAsync(owner, deckId, Atraxa);
        var calls = host.Reports.Calls;

        var workspace = await host.Workspaces.ReadAsync(owner, deckId, Cancellation);

        Assert.NotNull(workspace);
        Assert.Equal(calls + 1, host.Reports.Calls);
        Assert.NotNull(workspace.Report);
        Assert.Equal(CatalogState.Available, workspace.CatalogState);
        Assert.Equal(
            [(DeckSection.Mainboard, CommandTower), (DeckSection.Mainboard, Krenko), (DeckSection.Sideboard, WearTear), (DeckSection.Maybeboard, Island)],
            workspace.Entries.Select(static entry => (entry.Section, entry.OracleCardId)));
        var tower = workspace.Entries[0].Card!;
        Assert.Equal(("Command Tower", CommandTowerCmd), (tower.Name, tower.DisplayPrint!.Id));
        Assert.Empty(tower.Faces);
        var krenko = workspace.Entries[1].Card!;
        Assert.Equal(("Krenko, Mob Boss", "{2}{R}{R}", 4m), (krenko.Name, krenko.ManaCost, krenko.ManaValue));
        Assert.Equal(["R"], krenko.ColorIdentity!);
        Assert.NotNull(krenko.DisplayPrint);
        var wearTear = workspace.Entries[2].Card!;
        Assert.Equal(["Wear", "Tear"], wearTear.Faces.Select(static face => face.Name));
        Assert.Equal("Atraxa, Praetors' Voice", workspace.Commanders.Single().Card!.Name);
        Assert.Equal(Atraxa2Xm, workspace.Commanders.Single().Card!.DisplayPrint!.Id);
        Assert.Equal(
            [(DeckSection.Mainboard, CommandTower, (Guid?)CommandTowerCmd), (DeckSection.Mainboard, Krenko, null), (DeckSection.Sideboard, WearTear, null), (DeckSection.Maybeboard, Island, null)],
            host.Reports.LastRequest!.Entries.Select(static entry => (entry.Section, entry.OracleCardId, entry.CatalogPrintId)));
        Assert.Equal([new Features.Decks.Internal.Reporting.DeckCardReference(Atraxa, null)], host.Reports.LastRequest.Commanders);
    }

    [Fact]
    public async Task AnUnreadableCatalogLeavesTheConstructionWithoutCardsOrReport()
    {
        await using var host = await CreateAsync(fixture);
        var owner = await host.NewUserAsync();
        var deckId = await host.CreateDeckAsync(owner);
        await host.PutEntryAsync(owner, deckId, "mainboard", Island, 3);
        host.Reports.Unavailable = CatalogState.Incompatible;

        var workspace = await host.Workspaces.ReadAsync(owner, deckId, Cancellation);

        Assert.NotNull(workspace);
        Assert.Equal(CatalogState.Incompatible, workspace.CatalogState);
        Assert.Null(workspace.Report);
        Assert.Null(Assert.Single(workspace.Entries).Card);
        Assert.Equal(3, workspace.Entries[0].Quantity);
    }

    [Fact]
    public async Task TheDefaultFormValidatesAgainstTheLatestSnapshotAndCommanderReadiness()
    {
        await using var host = await CreateAsync(fixture);
        var owner = await host.NewUserAsync();
        var deckId = await host.CreateDeckAsync(owner);
        await host.DesignateAsync(owner, deckId, Atraxa);
        await host.PutEntryAsync(owner, deckId, "mainboard", BlackLotus, 1);
        await host.PutEntryAsync(owner, deckId, "mainboard", SolRing, 1);
        await host.PutEntryAsync(owner, deckId, "mainboard", Forest, 97);

        var report = Assert.IsType<DecksResult<DeckCommanderValidationReport?>.Available>(
            await host.Validation.ValidateAsync(owner, deckId, Cancellation)).Value;

        Assert.NotNull(report);
        Assert.Equal(DeckCommanderValidationStatus.Invalid, report.Status);
        var ban = Assert.Single(report.Errors, static error => error.Code == DeckCommanderValidationCodes.BanlistViolation);
        Assert.Equal((BlackLotus, (Guid?)LatestCommanderSnapshot), (ban.OracleCardId!.Value, ban.BanlistSnapshotId));
        Assert.DoesNotContain(report.Errors, static error => error.Code == DeckCommanderValidationCodes.BanlistViolation && error.OracleCardId == SolRing);
        Assert.Equal(LatestCommanderSnapshot, report.Facts.BanlistSnapshotId);
        var readiness = await host.Readiness.GetAsync(Cancellation);
        Assert.Equal(readiness.State == CatalogState.Available && readiness.CommanderReady, report.Facts.CatalogReady);

        // The explicit form gives the same report for the same inputs the default form read.
        var construction = await host.ConstructionAsync(owner, deckId);
        var cards = Assert.IsType<DeckCatalogCardsResult.Available>(await host.Cards.GetAsync(
            [.. construction.Entries.Select(static entry => entry.OracleCardId).Append(Atraxa)],
            [],
            Cancellation));
        var facts = cards.Cards.Values.Select(static card => Features.Decks.Internal.Validation.DeckCatalogCardFactsMapping.ToCatalogCardFacts(card.Facts)).ToList();
        var snapshot = Assert.IsType<DecksResult<DeckCommanderBanlistSnapshot?>.Available>(
            await new Features.Decks.Internal.Banlists.DeckCommanderBanlistReader(host.Gate, host.Contexts).ReadLatestAsync("commander", Cancellation)).Value;
        var explicitReport = host.Validation.Validate(construction, facts, snapshot, report.Facts.CatalogReady);
        Assert.Equal(JsonSerializer.Serialize(report), JsonSerializer.Serialize(explicitReport));
    }

    [Fact]
    public async Task TheDefaultFormAnswersNullForAnotherUsersDeck()
    {
        await using var host = await CreateAsync(fixture);
        var owner = await host.NewUserAsync();
        var other = await host.NewUserAsync();
        var deckId = await host.CreateDeckAsync(owner);

        Assert.Null(Assert.IsType<DecksResult<DeckCommanderValidationReport?>.Available>(
            await host.Validation.ValidateAsync(other, deckId, Cancellation)).Value);
        Assert.Null(Assert.IsType<DecksResult<DeckCommanderValidationReport?>.Available>(
            await host.Validation.ValidateAsync(owner, Guid.NewGuid(), Cancellation)).Value);
    }

    [Fact]
    public async Task ValidateACommanderDeckWithAWithheldLegality()
    {
        await using var host = await CreateAsync(fixture);
        var owner = await host.NewUserAsync();
        var deckId = await host.CreateDeckAsync(owner);
        await host.DesignateAsync(owner, deckId, Atraxa);
        await host.PutEntryAsync(owner, deckId, "mainboard", NewmoonHerald, 1);
        await host.SetCatalogDataTimeAsync(new DateTime(2026, 11, 19, 8, 0, 0, DateTimeKind.Unspecified));
        try
        {
            var report = Assert.IsType<DecksResult<DeckCommanderValidationReport?>.Available>(
                await host.Validation.ValidateAsync(owner, deckId, Cancellation)).Value!;

            var warning = Assert.Single(report.Warnings, static warning => warning.Code == DeckCommanderValidationCodes.CommanderLegalityUnavailable);
            Assert.Equal(NewmoonHerald, warning.OracleCardId);
            Assert.DoesNotContain(report.Errors, static error =>
                error.Code == DeckCommanderValidationCodes.CommanderLegalityViolation && error.OracleCardId == NewmoonHerald);
        }
        finally
        {
            await host.SetCatalogDataTimeAsync(null);
        }

        // With the catalog data dated after the release, the stored not_legal applies.
        var current = Assert.IsType<DecksResult<DeckCommanderValidationReport?>.Available>(
            await host.Validation.ValidateAsync(owner, deckId, Cancellation)).Value!;
        Assert.Contains(current.Errors, static error =>
            error.Code == DeckCommanderValidationCodes.CommanderLegalityViolation && error.OracleCardId == NewmoonHerald);
    }
}
