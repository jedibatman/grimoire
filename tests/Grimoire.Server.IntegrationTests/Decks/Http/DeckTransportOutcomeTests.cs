using System.Net;
using System.Text.Json;
using Grimoire.Server.Features.Decks.Internal.Construction;
using Grimoire.Server.Features.Decks.Internal.Http;
using Grimoire.Server.Features.Decks.Internal.Import.Preview;
using static Grimoire.Server.IntegrationTests.Decks.Http.DeckRequests;

namespace Grimoire.Server.IntegrationTests.Decks.Http;

/// <summary>
/// How each service outcome reaches the wire: status, Problem type, and body shape, with the
/// session user as the only owner. The services are in-memory doubles; the services' PostgreSQL
/// contract tests own the rules behind each outcome.
/// </summary>
public sealed class DeckTransportOutcomeTests
{
    [Fact]
    public async Task ListAnswersOnlyTheSessionUsersDecks()
    {
        using var host = DeckTransportTestHost.Create();
        var seed = Seed(host);
        var newer = host.Services.AddDeck(DeckTransportTestHost.OwnerId, "Merfolk", "modern");
        host.Services.AddDeck(DeckTransportTestHost.OtherUserId, "Someone else's");
        using var client = host.CreateClient();
        var owner = await host.CreateBrowserAsync(client, TestContext.Current.CancellationToken);
        var other = await host.CreateBrowserAsync(client, DeckTransportTestHost.OtherUserId, TestContext.Current.CancellationToken);

        using var mine = await OkAsync(await SendAsync(owner, HttpMethod.Get, Prefix));
        using var theirs = await OkAsync(await SendAsync(other, HttpMethod.Get, Prefix));

        var decks = mine.RootElement.GetProperty("decks").EnumerateArray().ToArray();
        Assert.Equal([newer, seed.DeckId], decks.Select(static deck => deck.GetProperty("id").GetGuid()));
        Assert.Equal(
            ["format", "id", "insertedAt", "name", "updatedAt"],
            decks[0].EnumerateObject().Select(static member => member.Name).Order(StringComparer.Ordinal));
        Assert.Equal("modern", decks[0].GetProperty("format").GetString());
        Assert.Equal("Someone else's", Assert.Single(theirs.RootElement.GetProperty("decks").EnumerateArray()).GetProperty("name").GetString());
        Assert.Equal(
            [DeckTransportTestHost.OwnerId, DeckTransportTestHost.OtherUserId],
            host.Services.Calls.Select(static call => call.OwnerId));
    }

    [Fact]
    public async Task CreateAnswers201WithTheLocationAndTheWorkspace()
    {
        using var host = DeckTransportTestHost.Create();
        Seed(host);
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, TestContext.Current.CancellationToken);

        using var response = await SendAsync(browser, HttpMethod.Post, Prefix, Json(new { name = "Elf Ball", notes = "Go wide" }));

        using var body = await OkAsync(response, HttpStatusCode.Created);
        var workspace = body.RootElement;
        var id = workspace.GetProperty("deck").GetProperty("id").GetGuid();
        Assert.Equal($"/app-api/decks/{id:D}", response.Headers.Location?.OriginalString);
        Assert.Equal("Elf Ball", workspace.GetProperty("deck").GetProperty("name").GetString());
        Assert.Equal(DeckConstructionTokens.DefaultFormat, workspace.GetProperty("deck").GetProperty("format").GetString());
        Assert.Equal("Go wide", workspace.GetProperty("deck").GetProperty("notes").GetString());
        Assert.Equal("available", workspace.GetProperty("catalogState").GetString());
        Assert.Equal(64, workspace.GetProperty("deckFingerprint").GetString()!.Length);
        Assert.Empty(workspace.GetProperty("entries").EnumerateArray());
        Assert.Equal(0, workspace.GetProperty("report").GetProperty("totalRequiredQuantity").GetInt64());
        var call = Assert.Single(host.Services.Calls);
        Assert.Equal(DeckTransportTestHost.OwnerId, call.OwnerId);
        Assert.Equal(new DeckCreateRequest("Elf Ball", null, "Go wide", null), call.Request);
    }

    [Fact]
    public async Task CreateWithoutANameIsTheServicesValidationProblem()
    {
        using var host = DeckTransportTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, TestContext.Current.CancellationToken);

        using var response = await SendAsync(browser, HttpMethod.Post, Prefix, Json(new { format = "highlander" }));

        var errors = await ValidationAsync(response, "format", "name");
        Assert.Equal([InMemoryDeckServices.BlankName], Messages(errors, "name"));
        Assert.Equal([InMemoryDeckServices.NotAToken], Messages(errors, "format"));
        Assert.Equal(new DeckCreateRequest(null, "highlander", null, null), Assert.Single(host.Services.Calls).Request);
    }

    /// <summary>
    /// The transport passes metadata through untouched and imposes no length of its own, so the
    /// service's grapheme count decides: 120 skin-toned emoji (480 UTF-16 units) is a valid name.
    /// </summary>
    [Fact]
    public async Task MetadataLimitsAreTheServicesGraphemeCounts()
    {
        const string Wave = "\U0001F44D\U0001F3FD";
        const string Accented = "é";
        using var host = DeckTransportTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, TestContext.Current.CancellationToken);
        var name = string.Concat(Enumerable.Repeat(Wave, InMemoryDeckServices.NameLimit));
        var notes = string.Concat(Enumerable.Repeat(Accented, InMemoryDeckServices.NotesLimit));

        using (var atLimit = await SendAsync(browser, HttpMethod.Post, Prefix, Json(new { name, notes })))
        {
            using var body = await OkAsync(atLimit, HttpStatusCode.Created);
            Assert.Equal(name, body.RootElement.GetProperty("deck").GetProperty("name").GetString());
            Assert.Equal(notes, body.RootElement.GetProperty("deck").GetProperty("notes").GetString());
        }

        Assert.Equal(new DeckCreateRequest(name, null, notes, null), host.Services.Calls[^1].Request);
        using var overLimit = await SendAsync(
            browser,
            HttpMethod.Post,
            Prefix,
            Json(new { name = name + Wave, notes = notes + Accented }));

        var errors = await ValidationAsync(overLimit, "name", "notes");
        Assert.Equal([InMemoryDeckServices.NameTooLong], Messages(errors, "name"));
        Assert.Equal([InMemoryDeckServices.NotesTooLong], Messages(errors, "notes"));
    }

    [Fact]
    public async Task CreateWithAnImportAppliesItOrAnswersTheImportOutcome()
    {
        using var host = DeckTransportTestHost.Create();
        Seed(host);
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, TestContext.Current.CancellationToken);

        using (var created = await SendAsync(browser, HttpMethod.Post, Prefix, Json(new { name = "Elves", importText = "4 Llanowar Elves\n2 Forest" })))
        {
            using var body = await OkAsync(created, HttpStatusCode.Created);
            Assert.Equal(2, body.RootElement.GetProperty("entries").GetArrayLength());
        }

        using (var incomplete = await SendAsync(browser, HttpMethod.Post, Prefix, Json(new { name = "Elves", importText = "4 Llanowar Elves\n1 No Such Card" })))
        {
            using var problem = await ProblemAsync(incomplete, (HttpStatusCode)422, DeckProblemTypes.ImportIncomplete);
            Assert.Equal(DeckFailureText.ImportIncompleteTitle, problem.RootElement.GetProperty("title").GetString());
            var preview = problem.RootElement.GetProperty(DeckProblemTypes.PreviewMember);
            Assert.False(preview.GetProperty("complete").GetBoolean());
            Assert.Equal("replace_all", preview.GetProperty("mode").GetString());
            Assert.Equal("unresolved", preview.GetProperty("rows")[1].GetProperty("status").GetString());
            Assert.Contains(
                preview.GetProperty("issues").EnumerateArray(),
                static issue => issue.GetProperty("code").GetString() == "unresolved_card" && issue.GetProperty("severity").GetString() == "error");
        }

        host.Services.Deadlocks = true;
        using var stale = await SendAsync(browser, HttpMethod.Post, Prefix, Json(new { name = "Elves", importText = "4 Llanowar Elves" }));
        using var staleProblem = await ProblemAsync(stale, HttpStatusCode.Conflict, DeckProblemTypes.ImportStale);
        Assert.Equal(DeckFailureText.ImportStaleTitle, staleProblem.RootElement.GetProperty("title").GetString());
    }

    [Fact]
    public async Task GetAnswersTheWorkspaceWithWireTokensAndDecimalStrings()
    {
        using var host = DeckTransportTestHost.Create();
        var seed = Seed(host);
        host.Services.AddEntry(seed.DeckId, seed.ForestId, 2, "sideboard", seed.ForestAlternatePrintId);
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, TestContext.Current.CancellationToken);

        using var body = await OkAsync(await SendAsync(browser, HttpMethod.Get, $"{Prefix}/{seed.DeckId:D}"));

        var workspace = body.RootElement;
        Assert.Equal(host.Services.Fingerprint(seed.DeckId), workspace.GetProperty("deckFingerprint").GetString());
        var entries = workspace.GetProperty("entries").EnumerateArray().ToArray();
        Assert.Equal(["mainboard", "sideboard"], entries.Select(static entry => entry.GetProperty("section").GetString()));
        Assert.Equal(seed.EntryId, entries[0].GetProperty("id").GetGuid());
        Assert.Equal(JsonValueKind.Null, entries[0].GetProperty("catalogPrintId").ValueKind);
        Assert.Equal("0.25", entries[0].GetProperty("card").GetProperty("displayPrint").GetProperty("priceUsd").GetString());
        Assert.Equal(2, entries[0].GetProperty("card").GetProperty("manaValue").GetDecimal());
        Assert.Equal(seed.ForestAlternatePrintId, entries[1].GetProperty("catalogPrintId").GetGuid());
        Assert.Equal(seed.ForestAlternatePrintId, entries[1].GetProperty("card").GetProperty("displayPrint").GetProperty("id").GetGuid());
        var commander = Assert.Single(workspace.GetProperty("commanders").EnumerateArray());
        Assert.Equal(seed.CommanderId, commander.GetProperty("id").GetGuid());
        Assert.Equal("commander", commander.GetProperty("role").GetString());
        var report = workspace.GetProperty("report");
        Assert.Equal(6, report.GetProperty("totalRequiredQuantity").GetInt64());
        Assert.Equal(JsonValueKind.String, report.GetProperty("currentValueUsd").ValueKind);
        Assert.Equal(seed.EntryId, report.GetProperty("entries")[0].GetProperty("entryId").GetGuid());
        Assert.Equal("Commander", report.GetProperty("legality").GetProperty("label").GetString());
    }

    [Fact]
    public async Task UnknownOwnershipLeavesTheReportsOwnershipMembersNull()
    {
        using var host = DeckTransportTestHost.Create();
        var seed = Seed(host);
        host.Services.OwnershipUnknown = true;
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, TestContext.Current.CancellationToken);

        using var body = await OkAsync(await SendAsync(browser, HttpMethod.Get, $"{Prefix}/{seed.DeckId:D}"));

        var report = body.RootElement.GetProperty("report");
        Assert.Equal(JsonValueKind.Null, report.GetProperty("totalOwnedQuantity").ValueKind);
        Assert.Equal(JsonValueKind.Null, report.GetProperty("entries")[0].GetProperty("ownedQuantity").ValueKind);
    }

    /// <summary>
    /// Another user's deck is <c>404</c> <c>deck-not-found</c> on every operation, the same as
    /// an unknown deck; the service is asked as the session user and the deck is untouched.
    /// </summary>
    [Theory]
    [MemberData(nameof(DeckRequests.DeckOperations), MemberType = typeof(DeckRequests))]
    public async Task AnotherUsersDeckIsDeckNotFound(string name)
    {
        var operation = Operation(name);
        using var host = DeckTransportTestHost.Create();
        var seed = Seed(host);
        var fingerprint = host.Services.Fingerprint(seed.DeckId);
        using var client = host.CreateClient();
        var other = await host.CreateBrowserAsync(client, DeckTransportTestHost.OtherUserId, TestContext.Current.CancellationToken);

        using (var response = await SendAsync(other, operation, operation.Path(seed)))
        {
            using var problem = await ProblemAsync(response, HttpStatusCode.NotFound, DeckProblemTypes.DeckNotFound);
        }

        using (var unknown = await SendAsync(other, operation, operation.AnyPath()))
        {
            using var problem = await ProblemAsync(unknown, HttpStatusCode.NotFound, DeckProblemTypes.DeckNotFound);
        }

        Assert.Equal(2, host.Services.Calls.Count);
        Assert.All(host.Services.Calls, static call => Assert.Equal(DeckTransportTestHost.OtherUserId, call.OwnerId));
        Assert.Equal(seed.DeckId, host.Services.Calls[0].DeckId);
        Assert.True(host.Services.HasDeck(seed.DeckId));
        Assert.Equal(fingerprint, host.Services.Fingerprint(seed.DeckId));
    }

    [Fact]
    public async Task UpdateAnswersTheWorkspaceOrTheServicesValidationProblem()
    {
        using var host = DeckTransportTestHost.Create();
        var seed = Seed(host);
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, TestContext.Current.CancellationToken);
        var path = $"{Prefix}/{seed.DeckId:D}";

        using (var updated = await SendAsync(browser, HttpMethod.Patch, path, Json(new { format = "pauper", notes = "" })))
        {
            using var body = await OkAsync(updated);
            Assert.Equal("pauper", body.RootElement.GetProperty("deck").GetProperty("format").GetString());
            Assert.Equal(JsonValueKind.Null, body.RootElement.GetProperty("deck").GetProperty("notes").ValueKind);
            Assert.Equal("Elves", body.RootElement.GetProperty("deck").GetProperty("name").GetString());
        }

        Assert.Equal(new DeckMetadataChange(null, "pauper", ""), host.Services.Calls[^1].Request);
        using var invalid = await SendAsync(browser, HttpMethod.Patch, path, Json(new { name = " ", format = "Commander" }));
        var errors = await ValidationAsync(invalid, "format", "name");
        Assert.Equal([InMemoryDeckServices.NotAToken], Messages(errors, "format"));
    }

    [Fact]
    public async Task DeleteAnswers204WithNoBody()
    {
        using var host = DeckTransportTestHost.Create();
        var seed = Seed(host);
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, TestContext.Current.CancellationToken);

        using var response = await SendAsync(browser, HttpMethod.Delete, $"{Prefix}/{seed.DeckId:D}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Empty(await response.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken));
        Assert.False(host.Services.HasDeck(seed.DeckId));
        using var again = await SendAsync(browser, HttpMethod.Delete, $"{Prefix}/{seed.DeckId:D}");
        using var _ = await ProblemAsync(again, HttpStatusCode.NotFound, DeckProblemTypes.DeckNotFound);
    }

    /// <summary>A manual mutation whose deadlock retry deadlocks again is <c>409</c> <c>deck-conflict</c>.</summary>
    [Theory]
    [MemberData(nameof(DeckRequests.DeckMutations), MemberType = typeof(DeckRequests))]
    public async Task ASecondDeadlockIsDeckConflict(string name)
    {
        var operation = Operation(name);
        using var host = DeckTransportTestHost.Create();
        var seed = Seed(host);
        host.Services.Deadlocks = true;
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, TestContext.Current.CancellationToken);

        using var response = await SendAsync(browser, operation, operation.Path(seed));

        using var problem = await ProblemAsync(response, HttpStatusCode.Conflict, DeckProblemTypes.Conflict);
        Assert.Equal(DeckFailureText.ConflictTitle, problem.RootElement.GetProperty("title").GetString());
        Assert.True(host.Services.HasDeck(seed.DeckId));
    }

    [Fact]
    public async Task PutEntryAddsOrReplacesAndPassesAManualPrint()
    {
        using var host = DeckTransportTestHost.Create();
        var seed = Seed(host);
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, TestContext.Current.CancellationToken);
        var path = $"{Prefix}/{seed.DeckId:D}/entries";

        using (var added = await SendAsync(
                   browser,
                   HttpMethod.Put,
                   path,
                   Json(new { section = "mainboard", oracleCardId = seed.ElvesId, catalogPrintId = seed.ElvesAlternatePrintId, quantity = 2 })))
        {
            using var body = await OkAsync(added);
            var entry = body.RootElement.GetProperty("entries").EnumerateArray()
                .Single(entry => entry.GetProperty("catalogPrintId").ValueKind == JsonValueKind.String);
            Assert.Equal(seed.ElvesAlternatePrintId, entry.GetProperty("catalogPrintId").GetGuid());
            Assert.Equal(seed.ElvesAlternatePrintId, entry.GetProperty("card").GetProperty("displayPrint").GetProperty("id").GetGuid());
            Assert.Equal("3.00", entry.GetProperty("card").GetProperty("displayPrint").GetProperty("priceUsd").GetString());
        }

        Assert.Equal(
            new DeckEntryPut("mainboard", seed.ElvesId, seed.ElvesAlternatePrintId, 2),
            host.Services.Calls[^1].Request);
        using var replaced = await SendAsync(
            browser,
            HttpMethod.Put,
            path,
            Json(new { section = "mainboard", oracleCardId = seed.ElvesId, quantity = 3 }));
        using var replacedBody = await OkAsync(replaced);
        Assert.Equal(
            3,
            replacedBody.RootElement.GetProperty("entries").EnumerateArray()
                .Single(entry => entry.GetProperty("id").GetGuid() == seed.EntryId).GetProperty("quantity").GetInt32());
    }

    /// <summary>A print of another Oracle card is the service's <c>catalogPrintId</c> error, on entries and commanders.</summary>
    [Fact]
    public async Task APrintOfAnotherOracleCardIsAValidationProblem()
    {
        using var host = DeckTransportTestHost.Create();
        var seed = Seed(host);
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, TestContext.Current.CancellationToken);

        using (var entry = await SendAsync(
                   browser,
                   HttpMethod.Put,
                   $"{Prefix}/{seed.DeckId:D}/entries",
                   Json(new { section = "mainboard", oracleCardId = seed.ForestId, catalogPrintId = seed.ElvesAlternatePrintId, quantity = 1 })))
        {
            var errors = await ValidationAsync(entry, "catalogPrintId");
            Assert.Equal([InMemoryDeckServices.OtherOraclePrint], Messages(errors, "catalogPrintId"));
        }

        using var commander = await SendAsync(
            browser,
            HttpMethod.Post,
            $"{Prefix}/{seed.DeckId:D}/commanders",
            Json(new { oracleCardId = seed.ElvesId, catalogPrintId = seed.ForestAlternatePrintId }));
        var commanderErrors = await ValidationAsync(commander, "catalogPrintId");
        Assert.Equal([InMemoryDeckServices.OtherOraclePrint], Messages(commanderErrors, "catalogPrintId"));
        Assert.Equal(1, host.Services.EntryCount(seed.DeckId));
    }

    /// <summary>
    /// Values the transport accepts as syntax reach the service, which answers the range: an
    /// integer beyond 64 bits, a negative one, and an unknown section.
    /// </summary>
    [Theory]
    [InlineData("""{"section":"mainboard","oracleCardId":"60000000-0000-4000-8000-000000000003","quantity":123456789012345678901234567890}""", "quantity", InMemoryDeckServices.QuantityRange)]
    [InlineData("""{"section":"mainboard","oracleCardId":"60000000-0000-4000-8000-000000000003","quantity":-1}""", "quantity", InMemoryDeckServices.QuantityRange)]
    [InlineData("""{"section":"commander","oracleCardId":"60000000-0000-4000-8000-000000000003","quantity":1}""", "section", InMemoryDeckServices.NotAToken)]
    [InlineData("""{"oracleCardId":"60000000-0000-4000-8000-000000000003","quantity":1}""", "section", InMemoryDeckServices.NotAToken)]
    [InlineData("""{"section":"mainboard","oracleCardId":"60000000-0000-4000-8000-0000000000ff","quantity":1}""", "oracleCardId", InMemoryDeckServices.UnknownCard)]
    public async Task ServiceRangesReachTheWireAsValidationProblems(string body, string key, string message)
    {
        using var host = DeckTransportTestHost.Create();
        var seed = Seed(host);
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, TestContext.Current.CancellationToken);

        using var response = await SendAsync(browser, HttpMethod.Put, $"{Prefix}/{seed.DeckId:D}/entries", RawJson(body));

        var errors = await ValidationAsync(response, key);
        Assert.Equal([message], Messages(errors, key));
        Assert.Equal(1, host.Services.CallCount("put-entry"));
    }

    [Fact]
    public async Task AnOversizedQuantityReachesTheServiceAsTheLongBound()
    {
        using var host = DeckTransportTestHost.Create();
        var seed = Seed(host);
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, TestContext.Current.CancellationToken);

        using var response = await SendAsync(
            browser,
            HttpMethod.Patch,
            $"{Prefix}/{seed.DeckId:D}/entries/{seed.EntryId:D}",
            RawJson("""{"quantity":-99999999999999999999999}"""));

        await ValidationAsync(response, "quantity");
        Assert.Equal(long.MinValue, host.Services.Calls[^1].Request);
    }

    [Fact]
    public async Task EntryQuantityChangesAndZeroRemoves()
    {
        using var host = DeckTransportTestHost.Create();
        var seed = Seed(host);
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, TestContext.Current.CancellationToken);
        var path = $"{Prefix}/{seed.DeckId:D}/entries/{seed.EntryId:D}";

        using (var changed = await SendAsync(browser, HttpMethod.Patch, path, Json(new { quantity = 2 })))
        {
            using var body = await OkAsync(changed);
            Assert.Equal(2, body.RootElement.GetProperty("entries")[0].GetProperty("quantity").GetInt32());
        }

        Assert.Equal(seed.EntryId, host.Services.Calls[^1].ItemId);
        using var removed = await SendAsync(browser, HttpMethod.Patch, path, Json(new { quantity = 0 }));
        using var removedBody = await OkAsync(removed);
        Assert.Empty(removedBody.RootElement.GetProperty("entries").EnumerateArray());
    }

    [Fact]
    public async Task RemoveEntryAndRemoveCommanderAnswerTheWorkspace()
    {
        using var host = DeckTransportTestHost.Create();
        var seed = Seed(host);
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, TestContext.Current.CancellationToken);

        using (var entry = await SendAsync(browser, HttpMethod.Delete, $"{Prefix}/{seed.DeckId:D}/entries/{seed.EntryId:D}"))
        {
            using var body = await OkAsync(entry);
            Assert.Empty(body.RootElement.GetProperty("entries").EnumerateArray());
        }

        using var commander = await SendAsync(browser, HttpMethod.Delete, $"{Prefix}/{seed.DeckId:D}/commanders/{seed.CommanderId:D}");
        using var commanderBody = await OkAsync(commander);
        Assert.Empty(commanderBody.RootElement.GetProperty("commanders").EnumerateArray());
    }

    [Fact]
    public async Task DesignateCommanderPassesTheRoleAndAnswersTheWorkspace()
    {
        using var host = DeckTransportTestHost.Create();
        var seed = Seed(host);
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, TestContext.Current.CancellationToken);
        var path = $"{Prefix}/{seed.DeckId:D}/commanders";

        using (var designated = await SendAsync(browser, HttpMethod.Post, path, Json(new { oracleCardId = seed.ElvesId, role = "partner" })))
        {
            using var body = await OkAsync(designated);
            var commanders = body.RootElement.GetProperty("commanders").EnumerateArray().ToArray();
            Assert.Equal(["commander", "partner"], commanders.Select(static commander => commander.GetProperty("role").GetString()));
            Assert.Equal([0, 1], commanders.Select(static commander => commander.GetProperty("position").GetInt32()));
            Assert.Empty(body.RootElement.GetProperty("entries").EnumerateArray());
        }

        Assert.Equal(new DeckCommanderDesignation(seed.ElvesId, null, "partner"), host.Services.Calls[^1].Request);
        using var invalid = await SendAsync(browser, HttpMethod.Post, path, Json(new { oracleCardId = seed.ForestId, role = "Partner" }));
        var errors = await ValidationAsync(invalid, "role");
        Assert.Equal([InMemoryDeckServices.NotAToken], Messages(errors, "role"));
    }

    public static TheoryData<string, string> ItemOperations() => new()
    {
        { "UpdateDeckEntry", "80000000-0000-4000-8000-000000000001" },
        { "UpdateDeckEntry", "not-an-entry" },
        { "RemoveDeckEntry", "80000000-0000-4000-8000-000000000002" },
        { "RemoveDeckEntry", "60000000000040008000000000000001" },
        { "RemoveDeckCommander", "80000000-0000-4000-8000-000000000003" },
        { "RemoveDeckCommander", "not-a-commander" }
    };

    /// <summary>
    /// An item that names nothing in the owned deck is <c>404</c> <c>deck-item-not-found</c>. A
    /// malformed item identifier still reaches the service, as null, so it answers after the
    /// deck's own checks.
    /// </summary>
    [Theory]
    [MemberData(nameof(ItemOperations))]
    public async Task AnUnknownItemIsDeckItemNotFound(string name, string item)
    {
        var operation = Operation(name);
        using var host = DeckTransportTestHost.Create();
        var seed = Seed(host);
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, TestContext.Current.CancellationToken);

        using var response = await SendAsync(browser, operation, operation.Path(seed.DeckId.ToString("D"), item, item));

        using var problem = await ProblemAsync(response, HttpStatusCode.NotFound, DeckProblemTypes.ItemNotFound);
        Assert.Equal(DeckFailureText.ItemNotFoundTitle, problem.RootElement.GetProperty("title").GetString());
        var call = Assert.Single(host.Services.Calls);
        Assert.Equal(Guid.TryParseExact(item, "D", out var id) ? id : null, call.ItemId);
        Assert.Equal(1, host.Services.EntryCount(seed.DeckId));
    }

    [Fact]
    public async Task TextPreviewPassesUtf8TextAndAnswersThePreview()
    {
        using var host = DeckTransportTestHost.Create();
        var seed = Seed(host);
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, TestContext.Current.CancellationToken);
        const string Text = "Deck\n4 Llanowar Elves\nSideboard\n2 Forest";

        using var response = await SendAsync(
            browser,
            HttpMethod.Post,
            $"{Prefix}/{seed.DeckId:D}/import/preview",
            Json(new { mode = "replace_touched_sections", text = Text }));

        using var body = await OkAsync(response);
        var preview = body.RootElement;
        Assert.Equal("replace_touched_sections", preview.GetProperty("mode").GetString());
        Assert.Equal(Text, preview.GetProperty("sourceText").GetString());
        Assert.Equal(host.Services.Fingerprint(seed.DeckId), preview.GetProperty("deckFingerprint").GetString());
        Assert.True(preview.GetProperty("complete").GetBoolean());
        var rows = preview.GetProperty("rows").EnumerateArray().ToArray();
        Assert.Equal(["mainboard", "sideboard"], rows.Select(static row => row.GetProperty("section").GetString()));
        Assert.Equal(["resolved", "resolved"], rows.Select(static row => row.GetProperty("status").GetString()));
        Assert.Equal(seed.ElvesId, rows[0].GetProperty("oracleCard").GetProperty("id").GetGuid());
        Assert.Equal("4", rows[0].GetProperty("quantity").GetRawText());
        Assert.Equal(
            ["mainboard", "sideboard"],
            preview.GetProperty("mutationSummary").GetProperty("touchedSections").EnumerateArray().Select(static section => section.GetString()));
        var call = (InMemoryDeckServices.PreviewCall)host.Services.Calls[^1].Request!;
        Assert.Equal(DeckImportMode.ReplaceTouchedSections, call.Mode);
        Assert.Equal(DeckImportSource.Text, call.SourceKind);
        Assert.Equal(System.Text.Encoding.UTF8.GetBytes(Text), call.Source);
    }

    /// <summary>
    /// The preview's wire format: a quantity beyond every fixed-width type keeps its exact
    /// digits as a JSON integer, issue detail keys stay snake_case, and every other member is
    /// camelCase.
    /// </summary>
    [Fact]
    public async Task PreviewKeepsExactQuantityDigitsAndSnakeCaseDetailKeys()
    {
        using var host = DeckTransportTestHost.Create();
        var seed = Seed(host);
        host.Services.ScriptedPreview = DeckPreviewSamples.Incomplete;
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, TestContext.Current.CancellationToken);

        using var response = await SendAsync(
            browser,
            HttpMethod.Post,
            $"{Prefix}/{seed.DeckId:D}/import/preview",
            Json(new { mode = "merge_add", text = "anything" }));

        var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        using var body = await OkAsync(response);
        Assert.Contains("\"quantity\":123456789012345678901234567890,", text, StringComparison.Ordinal);
        var rows = body.RootElement.GetProperty("rows");
        Assert.Equal(JsonValueKind.Number, rows[0].GetProperty("quantity").ValueKind);
        Assert.Equal(DeckPreviewSamples.HugeQuantity.ToString(System.Globalization.CultureInfo.InvariantCulture), rows[0].GetProperty("quantity").GetRawText());
        Assert.Equal("ambiguous", rows[0].GetProperty("status").GetString());
        Assert.Equal(
            [DeckPreviewSamples.FirstDuplicate, DeckPreviewSamples.SecondDuplicate],
            rows[0].GetProperty("candidates").EnumerateArray().Select(static candidate => candidate.GetProperty("id").GetGuid()));
        Assert.Equal(["set_without_collector"], rows[0].GetProperty("warnings").EnumerateArray().Select(static warning => warning.GetString()));
        Assert.Equal("commander", rows[1].GetProperty("section").GetString());
        Assert.Equal("CMR", rows[1].GetProperty("setCode").GetString());
        Assert.Equal(DeckPreviewSamples.SecondDuplicate, rows[1].GetProperty("catalogPrintId").GetGuid());
        var issue = body.RootElement.GetProperty("issues")[0];
        Assert.Equal("error", issue.GetProperty("severity").GetString());
        Assert.Equal("commander_entry_duplicate", issue.GetProperty("code").GetString());
        Assert.Equal(JsonValueKind.Null, issue.GetProperty("lineNumber").ValueKind);
        var detail = Assert.Single(issue.GetProperty("details").EnumerateObject());
        Assert.Equal("oracle_card_ids", detail.Name);
        Assert.Equal($"{DeckPreviewSamples.FirstDuplicate:D},{DeckPreviewSamples.SecondDuplicate:D}", detail.Value.GetString());
        Assert.Equal("warning", body.RootElement.GetProperty("issues")[1].GetProperty("severity").GetString());
        Assert.False(body.RootElement.GetProperty("complete").GetBoolean());
        Assert.Equal(
            ["commander", "mainboard"],
            body.RootElement.GetProperty("mutationSummary").GetProperty("touchedSections").EnumerateArray().Select(static section => section.GetString()));
    }

    [Fact]
    public async Task ApplyAnswersTheWorkspaceAndSummaryOrTheImportOutcome()
    {
        using var host = DeckTransportTestHost.Create();
        var seed = Seed(host);
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, TestContext.Current.CancellationToken);
        var preview = $"{Prefix}/{seed.DeckId:D}/import/preview";
        var apply = $"{Prefix}/{seed.DeckId:D}/import/apply";

        async Task<(string Deck, string Preview)> FingerprintsAsync(string text)
        {
            using var body = await OkAsync(await SendAsync(browser, HttpMethod.Post, preview, Json(new { mode = "merge_add", text })));
            return (body.RootElement.GetProperty("deckFingerprint").GetString()!, body.RootElement.GetProperty("previewFingerprint").GetString()!);
        }

        var stale = await FingerprintsAsync("2 Forest");
        using (var staleAnswer = await SendAsync(
                   browser,
                   HttpMethod.Post,
                   apply,
                   Json(new { mode = "merge_add", text = "2 Forest", deckFingerprint = stale.Deck, previewFingerprint = "stale" })))
        {
            using var staleProblem = await ProblemAsync(staleAnswer, HttpStatusCode.Conflict, DeckProblemTypes.ImportStale);
        }

        var incomplete = await FingerprintsAsync("1 No Such Card");
        using (var incompleteAnswer = await SendAsync(
                   browser,
                   HttpMethod.Post,
                   apply,
                   Json(new { mode = "merge_add", text = "1 No Such Card", deckFingerprint = incomplete.Deck, previewFingerprint = incomplete.Preview })))
        {
            using var problem = await ProblemAsync(incompleteAnswer, (HttpStatusCode)422, DeckProblemTypes.ImportIncomplete);
            Assert.Equal(incomplete.Preview, problem.RootElement.GetProperty(DeckProblemTypes.PreviewMember).GetProperty("previewFingerprint").GetString());
        }

        var held = await FingerprintsAsync("2 Forest");
        using (var applied = await SendAsync(
                   browser,
                   HttpMethod.Post,
                   apply,
                   Json(new { mode = "merge_add", text = "2 Forest", deckFingerprint = held.Deck, previewFingerprint = held.Preview })))
        {
            using var body = await OkAsync(applied);
            Assert.Equal(
                ["mutationSummary", "workspace"],
                body.RootElement.EnumerateObject().Select(static member => member.Name).Order(StringComparer.Ordinal));
            Assert.Equal(2, body.RootElement.GetProperty("workspace").GetProperty("entries").GetArrayLength());
            Assert.Equal(1, body.RootElement.GetProperty("mutationSummary").GetProperty("entriesToInsert").GetInt32());
        }

        Assert.Equal(
            new DeckImportApplyRequest(DeckImportMode.MergeAdd, "2 Forest", held.Deck, held.Preview),
            host.Services.Calls[^1].Request);

        // The deck changed, so the same held preview is now stale.
        using var replay = await SendAsync(
            browser,
            HttpMethod.Post,
            apply,
            Json(new { mode = "merge_add", text = "2 Forest", deckFingerprint = held.Deck, previewFingerprint = held.Preview }));
        using var _ = await ProblemAsync(replay, HttpStatusCode.Conflict, DeckProblemTypes.ImportStale);
    }

    [Fact]
    public async Task ApplysDeadlockIsImportStale()
    {
        using var host = DeckTransportTestHost.Create();
        var seed = Seed(host);
        host.Services.Deadlocks = true;
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, TestContext.Current.CancellationToken);

        using var response = await SendAsync(browser, Operation("ApplyDeckImport"), Operation("ApplyDeckImport").Path(seed));

        using var _ = await ProblemAsync(response, HttpStatusCode.Conflict, DeckProblemTypes.ImportStale);
    }
}
