using System.Net;
using System.Text;
using System.Text.Json;
using Grimoire.Server.IntegrationTests.Catalog.Ingestion;
using Grimoire.Server.IntegrationTests.Persistence;
using static Grimoire.Server.IntegrationTests.Collection.Import.CollectionImportRequests;

namespace Grimoire.Server.IntegrationTests.Collection.Import;

/// <summary>
/// The moved ManaBox CSV import routes through the whole web host over a migrated database
/// (design Decision 15): a preview answers <c>200</c> with the envelope whatever the file's
/// problem, its <c>manaBoxCsv</c> section holding today's totals, rows, and issues, and no
/// source text; <c>catalog_not_synced</c> leaves the collection list readable; an apply
/// re-uploads the file and answers the applied envelope; and it judges staleness before
/// completeness and answers an incomplete rebuild with the rebuilt envelope.
/// </summary>
[Collection(CollectionDomainPostgreSqlTestGroup.Name)]
public sealed class CollectionImportHttpPostgreSqlTests(PostgreSqlFixture fixture)
{
    private const string Header =
        "Name,Set code,Set name,Collector number,Foil,Rarity,Quantity,ManaBox ID,Scryfall ID,Purchase price," +
        "Misprint,Altered,Signed,Condition,Language,Proxy,Purchase price currency,Added";

    private const string Row = "Lightning Bolt,STA,Strixhaven Mystical Archive,105,normal,rare,1,1,,1.00,false,false,false,near_mint,en,false,USD,x";

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task BeforeAnyCatalogImportAPreviewIsNotSyncedAndTheListStillReads()
    {
        using var world = await PostgreSqlCollectionTransportWorld.CreateAsync(fixture, Cancellation);
        var browser = await world.CreateBrowserAsync(Cancellation);

        using var response = await browser.SendAsync(PreviewRequest(browser, Encoding.UTF8.GetBytes($"{Header}\n{Row}\n")), Cancellation);
        var preview = await OkAsync(response);

        Assert.False(preview.GetProperty("complete").GetBoolean());
        Assert.Equal(["catalog_not_synced"], Codes(preview));
        Assert.Equal(
            ["format", "mode", "complete", "previewFingerprint", "sourceHash", "manaBoxCsv", "grimoireBackup"],
            preview.EnumerateObject().Select(static member => member.Name));
        Assert.Equal("manabox-csv", preview.GetProperty("format").GetString());
        Assert.Equal("add", preview.GetProperty("mode").GetString());
        Assert.Equal(JsonValueKind.Null, preview.GetProperty("grimoireBackup").ValueKind);
        Assert.Equal(64, preview.GetProperty("previewFingerprint").GetString()!.Length);
        Assert.Equal(64, preview.GetProperty("sourceHash").GetString()!.Length);
        Assert.Equal(
            ["totals", "rows", "issues"],
            Section(preview).EnumerateObject().Select(static member => member.Name));
        Assert.Equal(
            ["severity", "code", "message", "lineNumber", "details"],
            Section(preview).GetProperty("issues")[0].EnumerateObject().Select(static member => member.Name));
        Assert.Equal("error", Section(preview).GetProperty("issues")[0].GetProperty("severity").GetString());

        using var list = await browser.SendAsync(new HttpRequestMessage(HttpMethod.Get, "/app-api/collection/cards"), Cancellation);
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
    }

    /// <summary>
    /// With the catalog seeded, a complete preview carries each row's resolved print in
    /// camelCase, and its apply answers the copies added, groups touched, and rows skipped.
    /// </summary>
    [Fact]
    public async Task ACompletePreviewAppliesThroughTheRoutes()
    {
        using var world = await PostgreSqlCollectionTransportWorld.CreateAsync(fixture, Cancellation);
        await using (var catalog = await CatalogImportDatabase.ConnectAsync(fixture, Cancellation))
        {
            catalog.WriteSeedBundle(
                IngestionTestSupport.JsonArray([CollectionTestDatabase.PrintA1, CollectionTestDatabase.PrintA2]),
                CollectionTestDatabase.SetsBody());
            await catalog.SeedAsync(Cancellation);
        }

        var browser = await world.CreateBrowserAsync(Cancellation);
        var file = Encoding.UTF8.GetBytes(
            $"{Header}\n" +
            $"Lightning Bolt,LDG,Ledger,161,foil,rare,2,1,{CollectionTestDatabase.P1},1.00,false,false,false,near_mint,en,false,USD,x\n" +
            "Lightning Bolt,LDG,Ledger,162,foil,rare,1,2,,1.00,false,false,false,near_mint,en,false,USD,x\n");
        JsonElement preview = default;
        for (var attempt = 0; attempt < 300; attempt++)
        {
            // The host observes the new catalog on its next readiness poll; 30 seconds covers a slow runner.
            using var previewResponse = await browser.SendAsync(PreviewRequest(browser, file), Cancellation);
            preview = await OkAsync(previewResponse);
            if (!Codes(preview).Contains("catalog_not_synced"))
            {
                break;
            }

            await Task.Delay(100, Cancellation);
        }

        Assert.True(preview.GetProperty("complete").GetBoolean(), preview.ToString());
        var row = Section(preview).GetProperty("rows")[0];
        Assert.Equal(
            ["lineNumber", "status", "sourceName", "sourceSetCode", "sourceCollectorNumber", "print", "finish", "condition", "copies"],
            row.EnumerateObject().Select(static member => member.Name));
        Assert.Equal(
            ["id", "name", "setCode", "collectorNumber"],
            row.GetProperty("print").EnumerateObject().Select(static member => member.Name));
        Assert.Equal("importable", row.GetProperty("status").GetString());
        Assert.Equal("skipped", Section(preview).GetProperty("rows")[1].GetProperty("status").GetString());
        Assert.Equal(
            ["rowsRead", "importableRows", "skippedRows", "copiesToAdd", "importGroups"],
            Section(preview).GetProperty("totals").EnumerateObject().Select(static member => member.Name));

        using var response = await browser.SendAsync(
            ApplyRequest(browser, file, preview.GetProperty("previewFingerprint").GetString()!),
            Cancellation);

        var applied = await OkAsync(response);
        Assert.Equal(
            """{"format":"manabox-csv","manaBoxCsv":{"copiesAdded":2,"groupsTouched":1,"rowsSkipped":1},"grimoireBackup":null}""",
            applied.GetRawText());
        Assert.Equal(2, await world.CopyCountAsync(world.SessionOwner, Cancellation));
    }

    [Fact]
    public async Task AFileOverTheImportLimitButWithinTheBodyLimitPreviewsAsTooLarge()
    {
        using var world = await PostgreSqlCollectionTransportWorld.CreateAsync(fixture, Cancellation);
        var browser = await world.CreateBrowserAsync(Cancellation);
        var file = Encoding.UTF8.GetBytes($"{Header}\n").Concat(Enumerable.Repeat((byte)'a', 2_100_000)).ToArray();

        using var response = await browser.SendAsync(PreviewRequest(browser, file), Cancellation);
        var preview = await OkAsync(response);

        Assert.Equal(["file_too_large"], Codes(preview));
        Assert.Empty(Section(preview).GetProperty("rows").EnumerateArray());
        Assert.False(preview.GetProperty("complete").GetBoolean());
    }

    [Fact]
    public async Task AControlCharacterIsAnInvalidEncoding()
    {
        using var world = await PostgreSqlCollectionTransportWorld.CreateAsync(fixture, Cancellation);
        var browser = await world.CreateBrowserAsync(Cancellation);

        using var response = await browser.SendAsync(PreviewRequest(browser, Encoding.UTF8.GetBytes($"{Header}\n{Row}\u0001\n")), Cancellation);

        Assert.Equal(["invalid_encoding"], Codes(await OkAsync(response)));
    }

    [Fact]
    public async Task AnIncompleteApplyAnswersItsRebuiltPreviewAndWritesNothing()
    {
        using var world = await PostgreSqlCollectionTransportWorld.CreateAsync(fixture, Cancellation);
        var browser = await world.CreateBrowserAsync(Cancellation);
        var file = Encoding.UTF8.GetBytes($"{Header}\n{Row}\n");
        using var previewResponse = await browser.SendAsync(PreviewRequest(browser, file), Cancellation);
        var preview = await OkAsync(previewResponse);

        using var response = await browser.SendAsync(
            ApplyRequest(browser, file, preview.GetProperty("previewFingerprint").GetString()!),
            Cancellation);

        var problem = await ProblemAsync(response, HttpStatusCode.UnprocessableEntity, "urn:grimoire:problem:collection-import-incomplete");
        Assert.Equal("The collection import is incomplete.", problem.GetProperty("title").GetString());
        Assert.Equal(preview.GetRawText(), problem.GetProperty("preview").GetRawText());
        Assert.Equal(0, await world.CopyCountAsync(world.SessionOwner, Cancellation));
    }

    [Fact]
    public async Task AForgedAndIncompleteApplyIsStale()
    {
        using var world = await PostgreSqlCollectionTransportWorld.CreateAsync(fixture, Cancellation);
        var browser = await world.CreateBrowserAsync(Cancellation);

        using var response = await browser.SendAsync(ApplyRequest(browser, Encoding.UTF8.GetBytes($"{Header}\n"), new string('0', 64)), Cancellation);

        var problem = await ProblemAsync(response, HttpStatusCode.Conflict, "urn:grimoire:problem:collection-import-stale");
        Assert.Equal("The preview is out of date. Preview the file again.", problem.GetProperty("title").GetString());
        Assert.False(problem.TryGetProperty("preview", out _));
        Assert.Equal(0, await world.CopyCountAsync(world.SessionOwner, Cancellation));
    }

    /// <summary>The envelope's <c>manaBoxCsv</c> section.</summary>
    private static JsonElement Section(JsonElement preview) => preview.GetProperty("manaBoxCsv");

    private static string[] Codes(JsonElement preview) =>
        [.. Section(preview).GetProperty("issues").EnumerateArray().Select(static issue => issue.GetProperty("code").GetString()!)];

    private static async Task<JsonElement> OkAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync(Cancellation);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{response.StatusCode}: {text}");
        return JsonElement.Parse(text);
    }

    private static async Task<JsonElement> ProblemAsync(HttpResponseMessage response, HttpStatusCode status, string type)
    {
        var text = await response.Content.ReadAsStringAsync(Cancellation);
        Assert.True(response.StatusCode == status, $"{response.StatusCode}: {text}");
        var body = JsonElement.Parse(text);
        Assert.Equal(type, body.GetProperty("type").GetString());
        return body;
    }
}
