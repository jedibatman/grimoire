using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Nodes;
using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.Features.Accounts.Internal.Provider;
using Grimoire.Server.IntegrationTests.Accounts;
using Grimoire.Server.IntegrationTests.Accounts.Provider;
using Grimoire.Server.IntegrationTests.Persistence;
using static Grimoire.Server.IntegrationTests.Collection.CollectionHttp;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Grimoire.Server.IntegrationTests.Collection;

/// <summary>
/// The public card routes behind the real bearer validation, in the real composition root
/// against PostgreSQL 16, with tokens from a real PKCE flow through the provider
/// (<see cref="ProviderTestHost"/>): the bearer policies' envelopes for a missing
/// credential, a token without the route's scope, and a browser session cookie; the
/// deleted-user, revoked, expired, forged, and malformed tokens of "Present a revoked,
/// expired, or foreign token to the target"; and "Prefer the saved actor locale", where the
/// saved locale is the user row the real bearer resolution reads on every request.
/// </summary>
[Collection(CollectionDomainPostgreSqlTestGroup.Name)]
public sealed class CollectionPublicBearerPostgreSqlTests(PostgreSqlFixture fixture)
{
    private const string BothScopes = $"{ApiScopes.CardsRead} {ApiScopes.CardsWrite}";
    private const string CreateBody = """{"card":{"game":"other","name":"Bearer Group","quantity":2,"finish":"nonfoil"}}""";
    private const string UpdateBody = """{"card":{"notes":"refused"}}""";

    private static readonly string[] DisplayMembers = ["unit_price_usd_display", "estimated_value_usd_display"];

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    /// <summary>
    /// With real tokens and a real signed-in browser: no credential and a session cookie are
    /// the exact <c>invalid_token</c> <c>401</c>, and a token holding only the other card
    /// scope is the exact <c>insufficient_scope</c> <c>403</c> naming the route's scope, on
    /// all six routes, and nothing is written. Each credential is accepted where it belongs.
    /// </summary>
    [Fact]
    public async Task MissingCredentialsOtherScopesAndSessionCookiesAreRefusedOnTheCardRoutes()
    {
        await using var host = await ProviderTestHost.StartAsync(fixture, Cancellation);
        var owner = await ProviderFlowTestSupport.CreateUserAsync(fixture, "cards.scopes@example.test", Cancellation);
        var reader = (await host.SignInAsync(owner, Cancellation, ApiScopes.CardsRead)).AccessToken;
        var writer = (await host.SignInAsync(owner, Cancellation, ApiScopes.CardsWrite)).AccessToken;
        var id = await CreateGroupAsync(host, writer);
        await AssertAcceptedAsync(host, reader);

        var browser = new AccountBrowser(host.Client);
        await browser.SignInAsync(host.Mailer, "cards.session@example.test", Cancellation);
        using (var session = await browser.SendAsync(new HttpRequestMessage(HttpMethod.Get, BrowserCards), Cancellation))
        {
            // The cookie is a live session where it belongs.
            Assert.Equal(HttpStatusCode.OK, session.StatusCode);
        }

        var cookie = $"{AccountTestHosts.SessionCookie}={browser.SessionCookie}";
        var before = await DigestAsync();

        foreach (var (method, path, scope) in Routes(id))
        {
            var body = Body(method);
            var other = scope == ApiScopes.CardsRead ? writer : reader;

            using (var anonymous = await SendPublicAsync(host.Client, method, path, token: null, body))
            {
                await AssertInvalidTokenAsync(anonymous, $"anonymous {method} {path}");
            }

            using (var wrongScope = await SendPublicAsync(host.Client, method, path, other, body))
            {
                await AssertInsufficientScopeAsync(wrongScope, scope, $"other scope {method} {path}");
            }

            using (var withCookie = await SendPublicAsync(host.Client, method, path, token: null, body, cookie: cookie))
            {
                await AssertInvalidTokenAsync(withCookie, $"session cookie {method} {path}");
            }
        }

        Assert.Equal(before, await DigestAsync());
    }

    /// <summary>
    /// A token for a deleted user, a revoked token, a forged unsigned token, a malformed
    /// token, and an expired token each answer the exact <c>invalid_token</c> <c>401</c> on
    /// all six card routes, although each real token held both card scopes and was accepted
    /// before, and nothing is written.
    /// </summary>
    [Fact]
    public async Task DeletedRevokedExpiredAndForgedTokensAreRefusedOnTheCardRoutes()
    {
        await using var host = await ProviderTestHost.StartAsync(fixture, Cancellation);
        var owner = await ProviderFlowTestSupport.CreateUserAsync(fixture, "cards.owner@example.test", Cancellation);
        var id = await CreateGroupAsync(host, (await host.SignInAsync(owner, Cancellation, BothScopes)).AccessToken);

        var removed = await ProviderFlowTestSupport.CreateUserAsync(fixture, "cards.deleted@example.test", Cancellation);
        var deleted = (await host.SignInAsync(removed, Cancellation, BothScopes)).AccessToken;
        var revoked = (await host.SignInAsync(owner, Cancellation, BothScopes)).AccessToken;
        var expiring = (await host.SignInAsync(owner, Cancellation, BothScopes)).AccessToken;
        foreach (var token in new[] { deleted, revoked, expiring })
        {
            await AssertAcceptedAsync(host, token);
        }

        await fixture.ExecuteTargetAdminAsync($"DELETE FROM public.users WHERE id = '{removed}'", Cancellation);
        using (var revocation = await ProviderFlowTestSupport.PostFormAsync(
                   host.Client,
                   ProviderDefaults.RevocationPath,
                   new Dictionary<string, string?>
                   {
                       [Parameters.Token] = revoked,
                       [Parameters.ClientId] = ProviderFlowTestSupport.DocumentationClientId
                   },
                   Cancellation))
        {
            Assert.Equal(HttpStatusCode.OK, revocation.StatusCode);
        }

        // Revoking one token leaves the owner's other token valid, so the refusals below
        // are each token's own.
        await AssertAcceptedAsync(host, expiring);
        var before = await DigestAsync();

        foreach (var (name, token) in new[]
                 {
                     ("deleted user", deleted), ("revoked", revoked), ("forged", BearerPolicyTests.ForgedJwt()), ("malformed", "not-a-token")
                 })
        {
            await AssertRefusedOnEveryRouteAsync(host, token, id, name);
        }

        // Access tokens live one hour.
        host.Clock.Offset += TimeSpan.FromMinutes(61);
        await AssertRefusedOnEveryRouteAsync(host, expiring, id, "expired");

        Assert.Equal(before, await DigestAsync());
    }

    /// <summary>
    /// "Prefer the saved actor locale": a priced, catalog-linked group read with
    /// <c>Accept-Language: en-US</c> by a user whose saved locale is <c>en-GB</c> shows the
    /// <c>en-GB</c> currency form; after the saved locale becomes <c>en-US</c>, a read with
    /// <c>Accept-Language: en-GB</c> shows the <c>$</c> form. The raw decimal members are
    /// byte for byte the same in both, on the list and on the item.
    /// </summary>
    [Fact]
    public async Task TheSavedLocaleWinsOverAcceptLanguageOnTheCardRoutes()
    {
        await using var database = await CollectionTestDatabase.CreateAsync(fixture, Cancellation);
        await using var host = await ProviderTestHost.StartAsync(fixture, Cancellation, reset: false);
        var owner = await ProviderFlowTestSupport.CreateUserAsync(fixture, "cards.locale@example.test", Cancellation);
        var reader = (await host.SignInAsync(owner, Cancellation, ApiScopes.CardsRead)).AccessToken;
        await database.InsertCopiesAsync(owner, 2, Cancellation, printId: CollectionTestDatabase.P1);

        await SaveLocaleAsync(owner, "en-GB");
        var british = await ReadGroupAsync(host, reader, acceptLanguage: "en-US");
        await SaveLocaleAsync(owner, "en-US");
        var american = await ReadGroupAsync(host, reader, acceptLanguage: "en-GB");

        foreach (var (summary, unit, estimate) in new[] { (british, "US$1.50", "US$3.00"), (american, "$1.50", "$3.00") })
        {
            var data = JsonNode.Parse(summary)!.AsObject();
            Assert.Equal(CollectionTestDatabase.P1.ToString("D"), data["catalog_print_id"]!.GetValue<string>());
            Assert.Equal("priced", data["valuation_status"]!.GetValue<string>());
            Assert.Equal(2, data["copy_count"]!.GetValue<int>());
            Assert.Equal("1.50", data["unit_price_usd"]!.GetValue<string>());
            // unit × (copies × the near-mint multiplier 1.00), keeping the multiplication's scale.
            Assert.Equal("3.0000", data["estimated_value_usd"]!.GetValue<string>());
            Assert.Equal(unit, data["unit_price_usd_display"]!.GetValue<string>());
            Assert.Equal(estimate, data["estimated_value_usd_display"]!.GetValue<string>());
        }

        Assert.Equal(WithoutDisplay(british), WithoutDisplay(american));
    }

    private static IEnumerable<(string Method, string Path, string Scope)> Routes(Guid id) =>
    [
        ("GET", PublicCards, ApiScopes.CardsRead),
        ("POST", PublicCards, ApiScopes.CardsWrite),
        ("GET", $"{PublicCards}/{id:D}", ApiScopes.CardsRead),
        ("PATCH", $"{PublicCards}/{id:D}", ApiScopes.CardsWrite),
        ("PUT", $"{PublicCards}/{id:D}", ApiScopes.CardsWrite),
        ("DELETE", $"{PublicCards}/{id:D}", ApiScopes.CardsWrite)
    ];

    private static string? Body(string method) => method switch
    {
        "POST" => CreateBody,
        "PATCH" or "PUT" => UpdateBody,
        _ => null
    };

    private static async Task AssertRefusedOnEveryRouteAsync(ProviderTestHost host, string token, Guid id, string name)
    {
        foreach (var (method, path, _) in Routes(id))
        {
            using var response = await SendPublicAsync(host.Client, method, path, token, Body(method));
            await AssertInvalidTokenAsync(response, $"{name} token on {method} {path}");
        }
    }

    /// <summary>A real token that the card list accepts: <c>200</c> with a <c>data</c> array.</summary>
    private static async Task AssertAcceptedAsync(ProviderTestHost host, string token)
    {
        using var response = await SendPublicAsync(host.Client, "GET", PublicCards, token);
        var body = await response.Content.ReadAsStringAsync(Cancellation);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"Expected 200, got {(int)response.StatusCode}: {body}");
        Assert.Equal(JsonValueKind.Array, JsonElement.Parse(body).GetProperty("data").ValueKind);
    }

    private static async Task<Guid> CreateGroupAsync(ProviderTestHost host, string token)
    {
        using var response = await SendPublicAsync(host.Client, "POST", PublicCards, token, CreateBody);
        var body = await response.Content.ReadAsStringAsync(Cancellation);
        Assert.True(response.StatusCode == HttpStatusCode.Created, $"Expected 201, got {(int)response.StatusCode}: {body}");
        return JsonElement.Parse(body).GetProperty("data").GetProperty("id").GetGuid();
    }

    /// <summary>
    /// The one group's summary from the list, after checking that the item read answers the
    /// same summary under the same <c>Accept-Language</c>.
    /// </summary>
    private static async Task<string> ReadGroupAsync(ProviderTestHost host, string token, string acceptLanguage)
    {
        var list = await ReadLocalizedAsync(host, token, PublicCards, acceptLanguage);
        var summary = Assert.Single(list.EnumerateArray()).GetRawText();
        var id = JsonElement.Parse(summary).GetProperty("id").GetGuid();
        Assert.Equal(summary, (await ReadLocalizedAsync(host, token, $"{PublicCards}/{id:D}", acceptLanguage)).GetRawText());
        return summary;
    }

    private static async Task<JsonElement> ReadLocalizedAsync(ProviderTestHost host, string token, string path, string acceptLanguage)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.AcceptLanguage.ParseAdd(acceptLanguage);
        using var response = await host.Client.SendAsync(request, Cancellation);
        var body = await response.Content.ReadAsStringAsync(Cancellation);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"Expected 200, got {(int)response.StatusCode}: {body}");
        var root = JsonElement.Parse(body);
        Assert.Equal(["data"], root.EnumerateObject().Select(static member => member.Name));
        return root.GetProperty("data");
    }

    private Task SaveLocaleAsync(Guid owner, string locale) =>
        fixture.ExecuteTargetAdminAsync($"UPDATE public.users SET preferred_locale = '{locale}' WHERE id = '{owner}'", Cancellation);

    private Task<string> DigestAsync() =>
        fixture.ScalarTargetAdminAsync<string>(
            "SELECT coalesce(string_agg(c::text, E'\\n' ORDER BY c.id), '') FROM public.cards c",
            Cancellation);

    /// <summary>The summary without its localized members, so the raw members compare byte for byte.</summary>
    private static string WithoutDisplay(string summary)
    {
        var node = JsonNode.Parse(summary)!.AsObject();
        foreach (var member in DisplayMembers)
        {
            Assert.True(node.Remove(member), member);
        }

        return node.ToJsonString();
    }
}
