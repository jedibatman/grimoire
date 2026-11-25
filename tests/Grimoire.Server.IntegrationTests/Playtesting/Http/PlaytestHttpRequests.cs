using System.Net;
using System.Text.Json;
using Grimoire.Server.Http;
using Grimoire.Server.IntegrationTests.Accounts;
using Grimoire.Server.IntegrationTests.Decks.Http;

namespace Grimoire.Server.IntegrationTests.Playtesting.Http;

/// <summary>One <c>/app-api/playtests/**</c> operation with a well-formed request.</summary>
/// <param name="Name">The endpoint name.</param>
/// <param name="Method">The HTTP method.</param>
/// <param name="Template">The path, with <c>{deck}</c> or <c>{session}</c>.</param>
/// <param name="Body">A fresh well-formed body, or null for an operation without one.</param>
internal sealed record PlaytestOperation(string Name, HttpMethod Method, string Template, Func<HttpContent>? Body)
{
    public bool AddressesSession => Template.Contains("{session}", StringComparison.Ordinal);

    public bool IsUnsafe => Method != HttpMethod.Get;

    public string Path(string value) =>
        Template.Replace("{deck}", value, StringComparison.Ordinal).Replace("{session}", value, StringComparison.Ordinal);

    public string AnyPath() => AddressesSession ? Path("AAAAAAAAAAAAAAAAAAAAAA") : Path(Guid.NewGuid().ToString("D"));

    public override string ToString() => Name;
}

/// <summary>Requests and answer checks shared by the playtest transport tests.</summary>
internal static class PlaytestHttp
{
    public const string Prefix = "/app-api/playtests";
    public const int MaxBodyBytes = 16 * 1024;

    /// <summary>The members whose values are open maps; their keys stay as the engine or readiness gave them.</summary>
    private static readonly HashSet<string> OpenMaps = new(StringComparer.Ordinal) { "args", "value", "details", "public", "private" };

    public static IReadOnlyList<PlaytestOperation> Operations { get; } =
    [
        new("GetPlaytestSetup", HttpMethod.Get, Prefix + "/decks/{deck}", null),
        new("CheckPlaytestReadiness", HttpMethod.Post, Prefix + "/decks/{deck}/readiness", static () => TableBody()),
        new("StartPlaytestSession", HttpMethod.Post, Prefix + "/decks/{deck}/sessions", static () => TableBody()),
        new("GetPlaytestSession", HttpMethod.Get, Prefix + "/sessions/{session}", null),
        new(
            "ApplyPlaytestAction",
            HttpMethod.Post,
            Prefix + "/sessions/{session}/actions",
            static () => DeckRequests.Json(new { commandId = Guid.NewGuid(), expectedStateHash = "h", actionId = "keep_hand" })),
        new(
            "AdvancePlaytestSession",
            HttpMethod.Post,
            Prefix + "/sessions/{session}/advance",
            static () => DeckRequests.Json(new { commandId = Guid.NewGuid(), expectedStateHash = "h" })),
        new("DeletePlaytestSession", HttpMethod.Delete, Prefix + "/sessions/{session}", null),
    ];

    public static PlaytestOperation Operation(string name) => Operations.Single(operation => operation.Name == name);

    public static TheoryData<string> AllOperations() => [.. Operations.Select(static operation => operation.Name)];

    public static TheoryData<string> UnsafeOperations() =>
        [.. Operations.Where(static operation => operation.IsUnsafe).Select(static operation => operation.Name)];

    public static TheoryData<string> SessionOperations() =>
        [.. Operations.Where(static operation => operation.AddressesSession).Select(static operation => operation.Name)];

    public static TheoryData<string> DeckOperations() =>
        [.. Operations.Where(static operation => !operation.AddressesSession).Select(static operation => operation.Name)];

    public static HttpContent TableBody(params IEnumerable<object> opponents) =>
        DeckRequests.Json(new { opponentDeckIds = opponents.Any() ? opponents.ToArray() : ScriptedPlaytestReadiness.Opponents.Select(static id => (object)id.ToString("D")).ToArray() });

    public static string DeckPath(Guid deckId, string suffix = "") => $"{Prefix}/decks/{deckId:D}{suffix}";

    public static string SessionPath(string sessionId, string suffix = "") => $"{Prefix}/sessions/{sessionId}{suffix}";

    public static Task<HttpResponseMessage> SendAsync(
        AccountBrowser browser,
        HttpMethod method,
        string path,
        HttpContent? content = null,
        bool antiforgery = true,
        bool expectedUser = true) =>
        DeckRequests.SendAsync(browser, method, path, content, antiforgery, expectedUser);

    /// <summary>Starts a session on the owner's fixture table and returns its read model.</summary>
    public static async Task<JsonElement> StartAsync(AccountBrowser browser, Guid? deckId = null, HttpContent? body = null)
    {
        using var response = await SendAsync(browser, HttpMethod.Post, DeckPath(deckId ?? ScriptedPlaytestReadiness.HumanDeck, "/sessions"), body ?? TableBody());
        using var document = await OkAsync(response, HttpStatusCode.Created);
        return document.RootElement.Clone();
    }

    public static HttpContent ActionBody(Guid commandId, string expectedStateHash, string actionId, object? choices = null) =>
        choices is null
            ? DeckRequests.Json(new { commandId, expectedStateHash, actionId })
            : DeckRequests.Json(new { commandId, expectedStateHash, actionId, choices });

    public static HttpContent AdvanceBody(Guid commandId, string expectedStateHash) =>
        DeckRequests.Json(new { commandId, expectedStateHash });

    public static Task<HttpResponseMessage> ActAsync(
        AccountBrowser browser,
        string sessionId,
        string expectedStateHash,
        string actionId,
        Guid? commandId = null,
        object? choices = null) =>
        SendAsync(browser, HttpMethod.Post, SessionPath(sessionId, "/actions"), ActionBody(commandId ?? Guid.NewGuid(), expectedStateHash, actionId, choices));

    public static Task<HttpResponseMessage> AdvanceAsync(AccountBrowser browser, string sessionId, string expectedStateHash, Guid? commandId = null) =>
        SendAsync(browser, HttpMethod.Post, SessionPath(sessionId, "/advance"), AdvanceBody(commandId ?? Guid.NewGuid(), expectedStateHash));

    public static Task<HttpResponseMessage> ReadAsync(AccountBrowser browser, string sessionId) =>
        SendAsync(browser, HttpMethod.Get, SessionPath(sessionId));

    public static Task<HttpResponseMessage> DeleteAsync(AccountBrowser browser, string sessionId) =>
        SendAsync(browser, HttpMethod.Delete, SessionPath(sessionId));

    /// <summary>A JSON success with every member camelCase outside the open maps.</summary>
    public static async Task<JsonDocument> OkAsync(HttpResponseMessage response, HttpStatusCode status = HttpStatusCode.OK)
    {
        var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.True(response.StatusCode == status, $"Expected {(int)status}, got {(int)response.StatusCode}: {text}");
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        var body = JsonDocument.Parse(text);
        AssertCamelCase(body.RootElement, "$");
        return body;
    }

    /// <summary>A Problem Details answer with the app-api instance and a trace id.</summary>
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

    /// <summary>The Problem body without its per-request trace identifier, for whole-body comparisons.</summary>
    public static string WithoutTrace(JsonDocument problem) =>
        JsonSerializer.Serialize(problem.RootElement.EnumerateObject()
            .Where(static member => member.Name != "traceId")
            .ToDictionary(static member => member.Name, static member => member.Value, StringComparer.Ordinal));

    public static string SessionId(JsonElement session) => session.GetProperty("sessionId").GetString()!;

    public static string StateHash(JsonElement session) => session.GetProperty("stateHash").GetString()!;

    public static string[] ActionIds(JsonElement session) =>
        [.. session.GetProperty("legalActions").EnumerateArray().Select(static action => action.GetProperty("id").GetString()!)];

    /// <summary>A legal action whose inputs are all optional, preferring <c>keep_hand</c>.</summary>
    public static string SimpleAction(JsonElement session)
    {
        var actions = session.GetProperty("legalActions").EnumerateArray()
            .Where(static action => action.GetProperty("inputs").EnumerateArray().All(static input => !input.GetProperty("required").GetBoolean()))
            .Select(static action => action.GetProperty("id").GetString()!)
            .ToArray();
        Assert.NotEmpty(actions);
        return actions.Contains("keep_hand", StringComparer.Ordinal) ? "keep_hand" : actions[0];
    }

    /// <summary>Every member name is camelCase, except the keys inside the open maps.</summary>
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
                    if (OpenMaps.Contains(member.Name) || (path.EndsWith(".errors", StringComparison.Ordinal)))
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
}
