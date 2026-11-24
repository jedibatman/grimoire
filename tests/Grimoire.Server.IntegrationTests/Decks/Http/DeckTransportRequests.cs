using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Grimoire.Server.Http;
using Grimoire.Server.IntegrationTests.Accounts;

namespace Grimoire.Server.IntegrationTests.Decks.Http;

/// <summary>One <c>/app-api/decks/**</c> operation with a well-formed request.</summary>
/// <param name="Name">The endpoint name.</param>
/// <param name="Method">The HTTP method.</param>
/// <param name="Template">The path, with <c>{deck}</c>, <c>{entry}</c>, and <c>{commander}</c> placeholders.</param>
/// <param name="Body">A fresh well-formed body, or null for an operation without one.</param>
internal sealed record DeckOperation(string Name, HttpMethod Method, string Template, Func<HttpContent>? Body)
{
    public bool AddressesDeck => Template.Contains("{deck}", StringComparison.Ordinal);

    public bool IsUnsafe => Method != HttpMethod.Get;

    public string Path(string deck, string entry, string commander) =>
        Template.Replace("{deck}", deck, StringComparison.Ordinal)
            .Replace("{entry}", entry, StringComparison.Ordinal)
            .Replace("{commander}", commander, StringComparison.Ordinal);

    public string Path(DeckSeed seed) =>
        Path(seed.DeckId.ToString("D"), seed.EntryId.ToString("D"), seed.CommanderId.ToString("D"));

    public string AnyPath() =>
        Path(Guid.NewGuid().ToString("D"), Guid.NewGuid().ToString("D"), Guid.NewGuid().ToString("D"));

    public override string ToString() => Name;
}

/// <summary>A seeded owner deck: one mainboard entry and one commander, over a small catalog.</summary>
internal sealed record DeckSeed(
    Guid DeckId,
    Guid EntryId,
    Guid CommanderId,
    Guid ElvesId,
    Guid EzuriId,
    Guid ForestId,
    Guid ElvesAlternatePrintId,
    Guid ForestAlternatePrintId);

/// <summary>Requests, bodies, and answer checks shared by the deck transport tests.</summary>
internal static class DeckRequests
{
    public const string Prefix = "/app-api/decks";
    public const string XsrfHeader = "X-XSRF-TOKEN";
    public const int MaxBodyBytes = 512 * 1024;

    public static readonly Guid ElvesId = Guid.Parse("60000000-0000-4000-8000-000000000001");
    public static readonly Guid EzuriId = Guid.Parse("60000000-0000-4000-8000-000000000002");
    public static readonly Guid ForestId = Guid.Parse("60000000-0000-4000-8000-000000000003");
    public static readonly Guid ElvesAlternatePrintId = Guid.Parse("70000000-0000-4000-8000-000000000001");
    public static readonly Guid ForestAlternatePrintId = Guid.Parse("70000000-0000-4000-8000-000000000003");

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    public static IReadOnlyList<DeckOperation> Operations { get; } =
    [
        new("ListDecks", HttpMethod.Get, Prefix, null),
        new("CreateDeck", HttpMethod.Post, Prefix, static () => Json(new { name = "Elves" })),
        new("GetDeck", HttpMethod.Get, Prefix + "/{deck}", null),
        new("UpdateDeck", HttpMethod.Patch, Prefix + "/{deck}", static () => Json(new { name = "Elves II" })),
        new("DeleteDeck", HttpMethod.Delete, Prefix + "/{deck}", null),
        new(
            "PutDeckEntry",
            HttpMethod.Put,
            Prefix + "/{deck}/entries",
            static () => Json(new { section = "mainboard", oracleCardId = ForestId, quantity = 4 })),
        new("UpdateDeckEntry", HttpMethod.Patch, Prefix + "/{deck}/entries/{entry}", static () => Json(new { quantity = 2 })),
        new("RemoveDeckEntry", HttpMethod.Delete, Prefix + "/{deck}/entries/{entry}", null),
        new("DesignateDeckCommander", HttpMethod.Post, Prefix + "/{deck}/commanders", static () => Json(new { oracleCardId = ForestId })),
        new("RemoveDeckCommander", HttpMethod.Delete, Prefix + "/{deck}/commanders/{commander}", null),
        new(
            "PreviewDeckImport",
            HttpMethod.Post,
            Prefix + "/{deck}/import/preview",
            static () => Json(new { mode = "merge_add", text = "4 Llanowar Elves" })),
        new(
            "PreviewDeckImportFile",
            HttpMethod.Post,
            Prefix + "/{deck}/import/preview-file",
            static () => Upload("merge_add", ("deck.txt", Encoding.UTF8.GetBytes("4 Llanowar Elves")))),
        new(
            "ApplyDeckImport",
            HttpMethod.Post,
            Prefix + "/{deck}/import/apply",
            static () => Json(new { mode = "merge_add", text = "4 Llanowar Elves", deckFingerprint = "a", previewFingerprint = "b" }))
    ];

    public static DeckOperation Operation(string name) => Operations.Single(operation => operation.Name == name);

    public static TheoryData<string> AllOperations() => [.. Operations.Select(static operation => operation.Name)];

    public static TheoryData<string> UnsafeOperations() =>
        [.. Operations.Where(static operation => operation.IsUnsafe).Select(static operation => operation.Name)];

    public static TheoryData<string> BodyOperations() =>
        [.. Operations.Where(static operation => operation.Body is not null).Select(static operation => operation.Name)];

    public static TheoryData<string> DeckOperations() =>
        [.. Operations.Where(static operation => operation.AddressesDeck).Select(static operation => operation.Name)];

    public static TheoryData<string> DeckMutations() =>
    [
        .. Operations
            .Where(static operation => operation.AddressesDeck && operation.IsUnsafe && !operation.Name.Contains("Import", StringComparison.Ordinal))
            .Select(static operation => operation.Name)
    ];

    /// <summary>The catalog and an owner deck holding four Llanowar Elves and Ezuri as commander.</summary>
    public static DeckSeed Seed(DeckTransportTestHost host, string deckName = "Elves")
    {
        var services = host.Services;
        services.AddCard(ElvesId, "Llanowar Elves", 0.25m);
        services.AddCard(EzuriId, "Ezuri, Renegade Leader", 1.50m);
        services.AddCard(ForestId, "Forest");
        services.AddPrint(ElvesAlternatePrintId, ElvesId, 3.00m);
        services.AddPrint(ForestAlternatePrintId, ForestId);
        var deck = services.AddDeck(DeckTransportTestHost.OwnerId, deckName);
        var entry = services.AddEntry(deck, ElvesId, 4);
        var commander = services.AddCommander(deck, EzuriId);
        return new DeckSeed(deck, entry, commander, ElvesId, EzuriId, ForestId, ElvesAlternatePrintId, ForestAlternatePrintId);
    }

    public static StringContent Json(object body) =>
        new(JsonSerializer.Serialize(body, Web), Encoding.UTF8, "application/json");

    public static StringContent RawJson(string text, string mediaType = "application/json") =>
        new(text, Encoding.UTF8, mediaType);

    public static MultipartFormDataContent Upload(string? mode, params (string Name, byte[] Content)[] files)
    {
        var form = new MultipartFormDataContent();
        if (mode is not null)
        {
            form.Add(new StringContent(mode), "mode");
        }

        foreach (var (name, content) in files)
        {
            var part = new ByteArrayContent(content);
            part.Headers.ContentType = new MediaTypeHeaderValue("text/plain");
            form.Add(part, "file", name);
        }

        return form;
    }

    /// <summary>
    /// Sends through <paramref name="browser"/>'s cookies with the protection headers the SPA
    /// sends, unless a test leaves one off.
    /// </summary>
    public static async Task<HttpResponseMessage> SendAsync(
        AccountBrowser browser,
        HttpMethod method,
        string path,
        HttpContent? content = null,
        bool antiforgery = true,
        bool expectedUser = true)
    {
        using var request = new HttpRequestMessage(method, path) { Content = content };
        if (antiforgery && browser.AntiforgeryToken is { } token)
        {
            request.Headers.Add(XsrfHeader, token);
        }

        if (expectedUser && browser.ExpectedUser is { } user)
        {
            request.Headers.Add(AppApiRequestProtection.ExpectedUserHeader, user.ToString("D"));
        }

        return await browser.SendAsync(request, TestContext.Current.CancellationToken);
    }

    public static Task<HttpResponseMessage> SendAsync(AccountBrowser browser, DeckOperation operation, string path) =>
        SendAsync(browser, operation.Method, path, operation.Body?.Invoke());

    public static async Task<JsonDocument> OkAsync(HttpResponseMessage response, HttpStatusCode status = HttpStatusCode.OK)
    {
        var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.True(response.StatusCode == status, $"Expected {(int)status}, got {(int)response.StatusCode}: {text}");
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        var body = JsonDocument.Parse(text);
        AssertCamelCase(body.RootElement, "$");
        return body;
    }

    /// <summary>A Problem Details answer with the app-api instance, a trace id, and no caller value.</summary>
    public static async Task<JsonDocument> ProblemAsync(HttpResponseMessage response, HttpStatusCode status, string type)
    {
        var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.True(response.StatusCode == status, $"Expected {(int)status} {type}, got {(int)response.StatusCode}: {text}");
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var body = JsonDocument.Parse(text);
        Assert.Equal(type, body.RootElement.GetProperty("type").GetString());
        Assert.Equal((int)status, body.RootElement.GetProperty("status").GetInt32());
        Assert.Equal(ProblemDetailsInstances.AppApi, body.RootElement.GetProperty("instance").GetString());
        Assert.False(string.IsNullOrEmpty(body.RootElement.GetProperty("traceId").GetString()));
        AssertCamelCase(body.RootElement, "$");
        return body;
    }

    /// <summary>A <c>400</c> validation Problem whose error keys are exactly <paramref name="keys"/>.</summary>
    public static async Task<JsonElement> ValidationAsync(HttpResponseMessage response, params string[] keys)
    {
        using var problem = await ProblemAsync(response, HttpStatusCode.BadRequest, ProblemTypes.Validation);
        var errors = problem.RootElement.GetProperty("errors").Clone();
        Assert.Equal(
            keys.Order(StringComparer.Ordinal),
            errors.EnumerateObject().Select(static member => member.Name).Order(StringComparer.Ordinal));
        return errors;
    }

    public static string[] Messages(JsonElement errors, string key) =>
        [.. errors.GetProperty(key).EnumerateArray().Select(static message => message.GetString()!)];

    /// <summary>
    /// Every member name is camelCase, except the keys of an issue's <c>details</c> map, which
    /// stay exactly as the service gave them.
    /// </summary>
    public static void AssertCamelCase(JsonElement element, string path)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var member in element.EnumerateObject())
                {
                    Assert.True(
                        member.Name.Length > 0 && char.IsAsciiLetterLower(member.Name[0]) && member.Name.All(char.IsAsciiLetterOrDigit),
                        $"{path}.{member.Name} is not camelCase.");
                    if (member.Name == "details" && member.Value.ValueKind == JsonValueKind.Object)
                    {
                        continue;
                    }

                    AssertCamelCase(member.Value, $"{path}.{member.Name}");
                }

                break;
            case JsonValueKind.Array:
                var index = 0;
                foreach (var item in element.EnumerateArray())
                {
                    AssertCamelCase(item, $"{path}[{index++}]");
                }

                break;
        }
    }

    /// <summary>A body that declares no length, so the server sees a chunked request.</summary>
    internal sealed class ChunkedContent : HttpContent
    {
        private readonly byte[] _bytes;

        public ChunkedContent(byte[] bytes, string mediaType)
        {
            _bytes = bytes;
            Headers.ContentType = MediaTypeHeaderValue.Parse(mediaType);
        }

        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            for (var offset = 0; offset < _bytes.Length; offset += 16 * 1024)
            {
                await stream.WriteAsync(_bytes.AsMemory(offset, Math.Min(16 * 1024, _bytes.Length - offset)));
            }
        }

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }
}
