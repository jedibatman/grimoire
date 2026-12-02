using System.Collections.Immutable;
using System.Net.Http.Headers;
using System.Text.Json;
using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.DeckSupport;
using Grimoire.Server.Features.Catalog.Internal.RulesSupport;

namespace Grimoire.Server.IntegrationTests.Catalog.RulesSupport;

/// <summary>The four rules support reads, by their documented paths and a request path on each transport.</summary>
internal static class RulesSupportRoutes
{
    public const string Browser = "/app-api/catalog/mtg";
    public const string Public = "/api/v1/catalog/mtg";
    public const string ProblemJson = "application/problem+json";
    public const string Json = "application/json";

    public const string CardTemplate = "/cards/{id}/rules-support";
    public const string FormatsTemplate = "/rules-support/formats";
    public const string FormatTemplate = "/rules-support/formats/{format}";
    public const string CardsTemplate = "/rules-support/formats/{format}/cards";

    public static string Card(Guid id) => $"/cards/{id:D}/rules-support";

    public static string Format(string format) => $"/rules-support/formats/{format}";

    public static string Cards(string format, string query = "") => $"/rules-support/formats/{format}/cards{query}";

    /// <summary>One request path of each operation, with the template it documents.</summary>
    public static IReadOnlyList<(string Template, string Suffix)> ReadOperations(Guid card, string format = "commander") =>
    [
        (CardTemplate, Card(card)),
        (FormatsTemplate, FormatsTemplate),
        (FormatTemplate, Format(format)),
        (CardsTemplate, Cards(format)),
    ];

    public static async Task<HttpResponseMessage> SendBearerAsync(HttpClient client, string path, params string[] scopes)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            TestBearerHandler.Token(scopes.Length == 0 ? [ApiScopes.CatalogRead] : scopes));

        // The session cookie is injected only when no Cookie header is present; an unrelated
        // one keeps the bearer request cookie-free.
        request.Headers.TryAddWithoutValidation("Cookie", "unrelated=1");
        return await client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    public static async Task<JsonDocument> ReadProblemAsync(HttpResponseMessage response)
    {
        Assert.Equal(ProblemJson, response.Content.Headers.ContentType?.MediaType);
        var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.False(string.IsNullOrWhiteSpace(document.RootElement.GetProperty("traceId").GetString()));
        return document;
    }

    public static async Task<JsonDocument> ReadEnvelopeAsync(HttpResponseMessage response)
    {
        Assert.Equal(Json, response.Content.Headers.ContentType?.MediaType);
        var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal(["errors"], document.RootElement.EnumerateObject().Select(static entry => entry.Name));
        return document;
    }
}

/// <summary>Deck catalog facts for synthetic single-faced cards.</summary>
internal static class RulesSupportCards
{
    public static DeckCatalogCardFacts Card(
        Guid id,
        string name,
        string? typeLine,
        string manaCost,
        string oracleText,
        params string[] legalFormats)
    {
        return new DeckCatalogCardFacts
        {
            OracleCardId = id.ToString("D"),
            Name = name,
            FaceNames = [name],
            Layout = "normal",
            OracleText = oracleText,
            Keywords = [],
            ColorIdentity = [],
            Cmc = 1m,
            PayloadName = name,
            PayloadManaCost = manaCost,
            PayloadTypeLine = typeLine,
            Legalities = legalFormats.ToImmutableSortedDictionary(static format => format, static _ => "legal", StringComparer.Ordinal),
        };
    }
}

/// <summary>
/// The per-card read the card route calls, over a fixed set of facts: each card's stored
/// Commander legality is its facts' own, and an unknown identifier is not found.
/// </summary>
internal sealed class FakeRulesSupportCardReads(IEnumerable<DeckCatalogCardFacts>? cards = null, DateTimeOffset? catalogDataAsOf = null)
    : IRulesSupportCardReads
{
    private readonly Dictionary<Guid, DeckCatalogCardFacts> _cards =
        (cards ?? []).ToDictionary(static card => Guid.Parse(card.OracleCardId));

    private int _calls;

    public int Calls => Volatile.Read(ref _calls);

    public Task<CatalogRulesSupportCard> GetRulesSupportCardAsync(Guid oracleCardId, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _calls);
        return Task.FromResult<CatalogRulesSupportCard>(_cards.TryGetValue(oracleCardId, out var facts)
            ? new CatalogRulesSupportCard.Found(
                facts,
                facts.Legalities is { } legalities && legalities.TryGetValue("commander", out var commander) ? commander : null,
                catalogDataAsOf)
            : new CatalogRulesSupportCard.NotFound());
    }
}

/// <summary>
/// A facts stream over a fixed set of cards, keyed by one import and dated by
/// <paramref name="catalogDataAsOf"/>, that can fail its read instead.
/// </summary>
internal sealed class FixedRulesSupportCardSource(IEnumerable<DeckCatalogCardFacts>? cards = null, DateTimeOffset? catalogDataAsOf = null)
    : IRulesSupportCardSource
{
    public static readonly RulesSupportImport Import = new(
        Guid.Parse("10000000-0000-0000-0000-0000000000a1"),
        new DateTime(2026, 11, 20, 23, 0, 0, DateTimeKind.Utc),
        new DateTime(2026, 11, 20, 22, 0, 0, DateTimeKind.Utc));

    private readonly DeckCatalogCardFacts[] _cards = [.. cards ?? []];
    private int _observations;
    private int _reads;

    public Exception? Failure { get; init; }

    public int Observations => Volatile.Read(ref _observations);

    public int Reads => Volatile.Read(ref _reads);

    public Task<RulesSupportObservation> ObserveAsync(CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _observations);
        return Task.FromResult<RulesSupportObservation>(new RulesSupportObservation.Observed(CatalogState.Available, Import));
    }

    public Task<RulesSupportCardsRead> ReadAsync(IRulesSupportCardSink sink, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _reads);
        sink.Begin(Import, catalogDataAsOf);
        if (Failure is { } failure)
        {
            throw failure;
        }

        foreach (var card in _cards)
        {
            sink.Add(card);
        }

        return Task.FromResult<RulesSupportCardsRead>(new RulesSupportCardsRead.Completed(_cards.Length));
    }
}
