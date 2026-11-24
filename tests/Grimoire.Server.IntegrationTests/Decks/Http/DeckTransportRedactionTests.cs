using System.Net;
using System.Text;
using System.Text.Json;
using Grimoire.Server.Features.Decks.Contracts;
using Grimoire.Server.IntegrationTests.Diagnostics;
using Microsoft.Extensions.Logging;
using static Grimoire.Server.IntegrationTests.Decks.Http.DeckRequests;

namespace Grimoire.Server.IntegrationTests.Decks.Http;

/// <summary>
/// Drives every construction, import, and deck-unavailable event through the transport with
/// one sentinel in each caller-controlled value: deck names and notes, card names, import
/// text, file names, fingerprints, invalid tokens, malformed bodies, and malformed path
/// identifiers. Application categories are captured down to <c>Trace</c> and the rest at the
/// application's own filters; no captured entry may carry the sentinel.
/// </summary>
public sealed class DeckTransportRedactionTests
{
    private const string Sentinel = "zq7sentinel";

    private static readonly int[] ConstructionAndImportEvents = [1820, 1821, 1822, 1823, 1824, 1825, 1850, 1851, 1852, 1853];

    [Fact]
    public async Task ConstructionAndImportEventsCarryNoCallerValue()
    {
        using var logs = new TestLogCollectorProvider();
        using var host = DeckTransportTestHost.Create(logs: logs, applicationLevel: LogLevel.Trace);
        var elves = Guid.Parse("61000000-0000-4000-8000-000000000001");
        var ezuri = Guid.Parse("61000000-0000-4000-8000-000000000002");
        host.Services.AddCard(elves, "Zq7sentinel Elves", 0.25m, setCode: Sentinel);
        host.Services.AddCard(ezuri, "Ezuri Zq7sentinel", 1.00m);
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, TestContext.Current.CancellationToken);

        async Task<JsonDocument> ExpectAsync(HttpStatusCode status, HttpMethod method, string path, HttpContent? content = null)
        {
            var response = await SendAsync(browser, method, path, content);
            var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
            Assert.True(response.StatusCode == status, $"{method} {path}: expected {(int)status}, got {(int)response.StatusCode}: {text}");
            response.Dispose();
            return JsonDocument.Parse(text.Length == 0 ? "{}" : text);
        }

        // Create, plain and with an import that applies, then one that is incomplete (1820, 1850, 1851, 1853).
        Guid deck;
        using (var created = await ExpectAsync(
                   HttpStatusCode.Created,
                   HttpMethod.Post,
                   Prefix,
                   Json(new { name = $"Deck {Sentinel}", notes = $"Notes {Sentinel}" })))
        {
            deck = created.RootElement.GetProperty("deck").GetProperty("id").GetGuid();
        }

        (await ExpectAsync(HttpStatusCode.Created, HttpMethod.Post, Prefix, Json(new { name = Sentinel, importText = $"4 Zq7sentinel Elves\n// {Sentinel}" }))).Dispose();
        (await ExpectAsync((HttpStatusCode)422, HttpMethod.Post, Prefix, Json(new { name = Sentinel, importText = $"4 {Sentinel} Missing" }))).Dispose();
        (await ExpectAsync(HttpStatusCode.BadRequest, HttpMethod.Post, Prefix, Json(new { name = Sentinel, format = Sentinel }))).Dispose();
        (await ExpectAsync(HttpStatusCode.BadRequest, HttpMethod.Post, Prefix, RawJson($"{{{Sentinel}"))).Dispose();

        var deckPath = $"{Prefix}/{deck:D}";

        // Metadata (1821), entries (1823 added, updated, removed), commanders (1824 designated, removed).
        (await ExpectAsync(HttpStatusCode.OK, HttpMethod.Patch, deckPath, Json(new { name = $"Renamed {Sentinel}", notes = $"More {Sentinel}" }))).Dispose();
        (await ExpectAsync(HttpStatusCode.OK, HttpMethod.Put, $"{deckPath}/entries", Json(new { section = "mainboard", oracleCardId = elves, quantity = 4 }))).Dispose();
        (await ExpectAsync(HttpStatusCode.BadRequest, HttpMethod.Put, $"{deckPath}/entries", Json(new { section = Sentinel, oracleCardId = elves, quantity = 4 }))).Dispose();
        Guid entry;
        using (var updated = await ExpectAsync(HttpStatusCode.OK, HttpMethod.Put, $"{deckPath}/entries", Json(new { section = "mainboard", oracleCardId = elves, quantity = 5 })))
        {
            entry = updated.RootElement.GetProperty("entries")[0].GetProperty("id").GetGuid();
        }

        (await ExpectAsync(HttpStatusCode.OK, HttpMethod.Patch, $"{deckPath}/entries/{entry:D}", Json(new { quantity = 0 }))).Dispose();
        (await ExpectAsync(HttpStatusCode.NotFound, HttpMethod.Delete, $"{deckPath}/entries/{Sentinel}")).Dispose();
        Guid commander;
        using (var designated = await ExpectAsync(HttpStatusCode.OK, HttpMethod.Post, $"{deckPath}/commanders", Json(new { oracleCardId = ezuri, role = "commander" })))
        {
            commander = designated.RootElement.GetProperty("commanders")[0].GetProperty("id").GetGuid();
        }

        (await ExpectAsync(HttpStatusCode.BadRequest, HttpMethod.Post, $"{deckPath}/commanders", Json(new { oracleCardId = elves, role = Sentinel }))).Dispose();
        (await ExpectAsync(HttpStatusCode.OK, HttpMethod.Delete, $"{deckPath}/commanders/{commander:D}")).Dispose();

        // Text and file previews (1850), an apply (1851), stale (1852), and incomplete (1853).
        var text = $"// {Sentinel}\n4 Zq7sentinel Elves\nCommander\n1 Ezuri Zq7sentinel";
        string deckFingerprint;
        string previewFingerprint;
        using (var preview = await ExpectAsync(HttpStatusCode.OK, HttpMethod.Post, $"{deckPath}/import/preview", Json(new { mode = "replace_all", text })))
        {
            deckFingerprint = preview.RootElement.GetProperty("deckFingerprint").GetString()!;
            previewFingerprint = preview.RootElement.GetProperty("previewFingerprint").GetString()!;
        }

        (await ExpectAsync(
            HttpStatusCode.OK,
            HttpMethod.Post,
            $"{deckPath}/import/preview-file",
            Upload("merge_add", ($"{Sentinel}.txt", Encoding.UTF8.GetBytes(text))))).Dispose();
        (await ExpectAsync(
            HttpStatusCode.BadRequest,
            HttpMethod.Post,
            $"{deckPath}/import/preview-file",
            Upload(Sentinel, ($"{Sentinel}.csv", Encoding.UTF8.GetBytes(text))))).Dispose();
        (await ExpectAsync(
            HttpStatusCode.Conflict,
            HttpMethod.Post,
            $"{deckPath}/import/apply",
            Json(new { mode = "replace_all", text, deckFingerprint = Sentinel, previewFingerprint = Sentinel }))).Dispose();
        (await ExpectAsync(
            HttpStatusCode.OK,
            HttpMethod.Post,
            $"{deckPath}/import/apply",
            Json(new { mode = "replace_all", text, deckFingerprint, previewFingerprint }))).Dispose();
        var missing = $"1 {Sentinel} Missing";
        using (var incomplete = await ExpectAsync(HttpStatusCode.OK, HttpMethod.Post, $"{deckPath}/import/preview", Json(new { mode = "merge_add", text = missing })))
        {
            (await ExpectAsync(
                (HttpStatusCode)422,
                HttpMethod.Post,
                $"{deckPath}/import/apply",
                Json(new
                {
                    mode = "merge_add",
                    text = missing,
                    deckFingerprint = incomplete.RootElement.GetProperty("deckFingerprint").GetString(),
                    previewFingerprint = incomplete.RootElement.GetProperty("previewFingerprint").GetString()
                }))).Dispose();
        }

        // A second deadlock: a conflict (1825) and a stale apply (1852, 1825).
        host.Services.Deadlocks = true;
        (await ExpectAsync(HttpStatusCode.Conflict, HttpMethod.Patch, deckPath, Json(new { name = Sentinel }))).Dispose();
        (await ExpectAsync(
            HttpStatusCode.Conflict,
            HttpMethod.Post,
            $"{deckPath}/import/apply",
            Json(new { mode = "merge_add", text = Sentinel, deckFingerprint = Sentinel, previewFingerprint = Sentinel }))).Dispose();
        host.Services.Deadlocks = false;

        // Reads, a malformed identifier, and the delete (1822).
        (await ExpectAsync(HttpStatusCode.OK, HttpMethod.Get, Prefix)).Dispose();
        (await ExpectAsync(HttpStatusCode.OK, HttpMethod.Get, deckPath)).Dispose();
        (await ExpectAsync(HttpStatusCode.NotFound, HttpMethod.Get, $"{Prefix}/{Sentinel}")).Dispose();
        (await ExpectAsync(HttpStatusCode.NoContent, HttpMethod.Delete, deckPath)).Dispose();

        var entries = logs.Entries;
        Assert.Superset(ConstructionAndImportEvents.ToHashSet(), entries.Select(static entry => entry.EventId.Id).ToHashSet());
        Assert.Contains(entries, static entry => entry.EventId.Id == 1820 && entry.Message.Contains("withImport=True", StringComparison.Ordinal));
        Assert.Contains(entries, static entry => entry.EventId.Id == 1850 && entry.Message.Contains("source=file", StringComparison.Ordinal));
        Assert.Contains(entries, static entry => entry.EventId.Id == 1850 && entry.Message.Contains("source=create", StringComparison.Ordinal));
        Assert.Contains(entries, static entry => entry.EventId.Id == 1852 && entry.Message.Contains("reason=deadlock", StringComparison.Ordinal));
        AssertNoSentinel(entries);
    }

    [Theory]
    [InlineData(DecksState.Absent)]
    [InlineData(DecksState.Incompatible)]
    public async Task TheUnavailableEventCarriesNoCallerValue(DecksState state)
    {
        using var logs = new TestLogCollectorProvider();
        using var host = DeckTransportTestHost.Create(state, logs, LogLevel.Trace);
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, TestContext.Current.CancellationToken);

        foreach (var operation in DeckRequests.Operations)
        {
            var path = operation.Path(Sentinel, Sentinel, Sentinel);
            HttpContent? body = operation.Body is null
                ? null
                : operation.Name == "PreviewDeckImportFile"
                    ? Upload(Sentinel, ($"{Sentinel}.txt", Encoding.UTF8.GetBytes(Sentinel)))
                    : Json(new { name = Sentinel, notes = Sentinel, text = Sentinel, mode = Sentinel, importText = Sentinel });
            using var response = await SendAsync(browser, operation.Method, path, body);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        }

        Assert.Equal(DeckRequests.Operations.Count, logs.Entries.Count(static entry => entry.EventId.Id == 1804));
        Assert.Empty(host.Services.Calls);
        AssertNoSentinel(logs.Entries);
    }

    private static void AssertNoSentinel(IReadOnlyList<CapturedLogEntry> entries)
    {
        Assert.NotEmpty(entries);
        Assert.All(entries, static entry => Assert.DoesNotContain(Sentinel, entry.SearchableText, StringComparison.OrdinalIgnoreCase));
    }
}
