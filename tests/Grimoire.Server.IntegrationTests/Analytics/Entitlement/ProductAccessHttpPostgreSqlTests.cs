using System.Globalization;
using System.Net;
using System.Text.Json;
using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.Features.Accounts.Internal.Access;
using Grimoire.Server.Features.Analytics.Internal.Http.Admin;
using Grimoire.Server.IntegrationTests.Accounts;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Grimoire.Server.IntegrationTests.Analytics.Entitlement;

/// <summary>
/// The console's product-access routes against the real web host on PostgreSQL 16:
/// the policy matrix, lookup, update, the final-administrator refusal (alone and under two
/// concurrent demotions), self-demotion, request protection, and the outcome events, which
/// carry internal identifiers and never an email. The analytics-capability probe stands in
/// for the dashboard route to show a tier change taking effect on the next request.
/// </summary>
[Collection(AnalyticsEntitlementPostgreSqlTestGroup.Name)]
public sealed class ProductAccessHttpPostgreSqlTests(PostgreSqlFixture fixture)
{
    private const string Json = EntitlementHost.Json;
    private const string Problem = EntitlementHost.Problem;
    private const string AccountNotFound = "urn:grimoire:problem:account-not-found";
    private const string FinalAdministratorMessage = "must leave at least one internal admin in the system";

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    /// <summary>
    /// Only an internal administrator reaches either route, whatever its tier; a free or
    /// premium non-administrator gets <c>403</c> and changes nothing, an anonymous caller and a
    /// bearer token get <c>401</c>. The capability follows the tier alone: a premium
    /// non-administrator holds it and a free administrator does not.
    /// </summary>
    [Fact]
    public async Task PolicyMatrixAdmitsOnlyInternalAdministrators()
    {
        await using var host = await EntitlementHost.StartAsync(fixture);
        var (free, _) = await host.SignInAsync("free.member@example.test");
        var (premium, _) = await host.SignInAsync("premium.member@example.test", tier: ProductTiers.Premium);
        var (freeAdministrator, freeAdministratorId) = await host.SignInAsync("free.admin@example.test", administrator: true);
        var (premiumAdministrator, _) = await host.SignInAsync(
            "premium.admin@example.test",
            administrator: true,
            tier: ProductTiers.Premium);
        var anonymous = new AccountBrowser(host.Client);
        await anonymous.FetchAntiforgeryAsync(Cancellation);
        var token = await host.BearerTokenAsync(freeAdministratorId);
        var subjectId = await host.CreateUserAsync("subject@example.test");
        var before = await host.AccessAsync();

        foreach (var (browser, expected) in new[]
                 {
                     (anonymous, HttpStatusCode.Unauthorized),
                     (free, HttpStatusCode.Forbidden),
                     (premium, HttpStatusCode.Forbidden)
                 })
        {
            var type = expected == HttpStatusCode.Unauthorized
                ? "urn:grimoire:problem:unauthenticated"
                : "urn:grimoire:problem:forbidden";
            using var lookup = await EntitlementHost.LookupAsync(browser, EntitlementHost.LookupBody("subject@example.test"));
            Assert.Equal(type, await EntitlementHost.ReadProblemTypeAsync(lookup, expected));
            using var update = await EntitlementHost.UpdateAsync(browser, subjectId, ProductTiers.Premium, administrator: true);
            Assert.Equal(type, await EntitlementHost.ReadProblemTypeAsync(update, expected));
        }

        foreach (var (method, path) in new[]
                 {
                     (HttpMethod.Post, EntitlementHost.LookupPath),
                     (HttpMethod.Patch, $"/app-api/admin/product-access/users/{subjectId:D}")
                 })
        {
            using var request = new HttpRequestMessage(method, path)
            {
                Content = new StringContent(EntitlementHost.UpdateBody(ProductTiers.Premium, true), System.Text.Encoding.UTF8, Json)
            };
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
            using var bearer = await host.Client.SendAsync(request, Cancellation);
            Assert.Equal(HttpStatusCode.Unauthorized, bearer.StatusCode);
        }

        Assert.Equal(before, await host.AccessAsync());

        foreach (var administrator in new[] { freeAdministrator, premiumAdministrator })
        {
            using var lookup = await EntitlementHost.LookupAsync(administrator, EntitlementHost.LookupBody("subject@example.test"));
            using var found = await EntitlementHost.ReadJsonAsync(lookup, HttpStatusCode.OK, Json);
            Assert.Equal(subjectId, found.RootElement.GetProperty("userId").GetGuid());
            using var update = await EntitlementHost.UpdateAsync(administrator, subjectId, ProductTiers.Free, administrator: false);
            using var updated = await EntitlementHost.ReadJsonAsync(update, HttpStatusCode.OK, Json);
            Assert.Equal(subjectId, updated.RootElement.GetProperty("userId").GetGuid());
        }

        Assert.Equal(HttpStatusCode.Unauthorized, await EntitlementHost.ProbeAsync(anonymous));
        Assert.Equal(HttpStatusCode.Forbidden, await EntitlementHost.ProbeAsync(free));
        Assert.Equal(HttpStatusCode.OK, await EntitlementHost.ProbeAsync(premium));
        Assert.Equal(HttpStatusCode.Forbidden, await EntitlementHost.ProbeAsync(freeAdministrator));
        Assert.Equal(HttpStatusCode.OK, await EntitlementHost.ProbeAsync(premiumAdministrator));
    }

    /// <summary>
    /// A lookup trims and lowercases the email and finds the account whatever its
    /// confirmation state, answering exactly the five members, with <c>analytics</c> among the
    /// capabilities only for premium.
    /// </summary>
    [Fact]
    public async Task LookupFindsTheAccountInAnyConfirmationState()
    {
        await using var host = await EntitlementHost.StartAsync(fixture);
        var (administrator, _) = await host.SignInAsync("lookup.admin@example.test", administrator: true);
        var free = await host.CreateUserAsync("free.lookup@example.test");
        var unconfirmed = await host.CreateUserAsync("unconfirmed.lookup@example.test", confirmed: false);
        await host.ExecuteAsync($"UPDATE public.users SET product_tier = 'premium' WHERE id = '{unconfirmed}'");

        using (var response = await EntitlementHost.LookupAsync(administrator, EntitlementHost.LookupBody("  Free.Lookup@EXAMPLE.test ")))
        using (var body = await EntitlementHost.ReadJsonAsync(response, HttpStatusCode.OK, Json))
        {
            Assert.Equal(
                ["userId", "email", "productTier", "capabilities", "isAdministrator"],
                body.RootElement.EnumerateObject().Select(static member => member.Name));
            Assert.Equal(free, body.RootElement.GetProperty("userId").GetGuid());
            Assert.Equal("free.lookup@example.test", body.RootElement.GetProperty("email").GetString());
            Assert.Equal("free", body.RootElement.GetProperty("productTier").GetString());
            Assert.Empty(body.RootElement.GetProperty("capabilities").EnumerateArray());
            Assert.False(body.RootElement.GetProperty("isAdministrator").GetBoolean());
        }

        using (var response = await EntitlementHost.LookupAsync(administrator, EntitlementHost.LookupBody("unconfirmed.lookup@example.test")))
        using (var body = await EntitlementHost.ReadJsonAsync(response, HttpStatusCode.OK, Json))
        {
            Assert.Equal(unconfirmed, body.RootElement.GetProperty("userId").GetGuid());
            Assert.Equal("premium", body.RootElement.GetProperty("productTier").GetString());
            Assert.Equal(["analytics"], body.RootElement.GetProperty("capabilities").EnumerateArray().Select(static c => c.GetString()));
        }

        var lookups = host.Logs.Entries.Where(static entry => entry.EventId.Id == 2050).ToArray();
        Assert.Equal(2, lookups.Length);
        Assert.All(lookups, static entry => Assert.Equal("found", entry.Properties["outcome"]));
        host.AssertNoEmailLogged("free.lookup@example.test", "unconfirmed.lookup@example.test");
    }

    /// <summary>
    /// A blank, missing, overlong, or malformed email is a <c>400</c> under <c>email</c>
    /// alone, whatever the body's shape, and nothing is looked up.
    /// </summary>
    [Fact]
    public async Task LookupRefusesAnInvalidEmailUnderEmail()
    {
        await using var host = await EntitlementHost.StartAsync(fixture);
        var (administrator, _) = await host.SignInAsync("validating.admin@example.test", administrator: true);
        var tooLong = new string('a', 150) + "@example.test";

        var cases = new (string?, string)[]
        {
                     (null, "can't be blank"),
                     ("{}", "can't be blank"),
                     ("not json", "can't be blank"),
                     ("""{"email": 7}""", "can't be blank"),
                     ("""{"email": "   "}""", "can't be blank"),
                     ("""{"email": "no-at-sign.example.test"}""", "must have the @ sign and no spaces"),
                     ("""{"email": "two words@example.test"}""", "must have the @ sign and no spaces"),
                     ("""{"email": "a,b@example.test"}""", "must have the @ sign and no spaces"),
                     ("""{"email": "a;b@example.test"}""", "must have the @ sign and no spaces"),
                     ("""{"email": "a@b@example.test"}""", "must have the @ sign and no spaces"),
                     (JsonSerializer.Serialize(new { email = tooLong }), "should be at most 160 character(s)")
        };
        foreach (var (body, message) in cases)
        {
            using var response = await EntitlementHost.LookupAsync(administrator, body);
            var errors = await EntitlementHost.ReadValidationAsync(response);
            Assert.Equal(["email"], errors.Keys);
            Assert.Equal([message], errors["email"]);
        }

        var lookups = host.Logs.Entries.Where(static entry => entry.EventId.Id == 2050).ToArray();
        Assert.Equal(cases.Length, lookups.Length);
        Assert.All(lookups, static entry => Assert.Equal("invalid", entry.Properties["outcome"]));
    }

    /// <summary>
    /// An email with no account is <c>404</c> <c>account-not-found</c>, and neither the
    /// answer nor any event echoes the email.
    /// </summary>
    [Fact]
    public async Task LookupOfAnUnknownEmailIsNotFoundWithoutEchoingIt()
    {
        await using var host = await EntitlementHost.StartAsync(fixture);
        var (administrator, _) = await host.SignInAsync("unknown.admin@example.test", administrator: true);
        const string Unknown = "nobody-4f1c@example.test";

        using var response = await EntitlementHost.LookupAsync(administrator, EntitlementHost.LookupBody(Unknown));
        var text = await response.Content.ReadAsStringAsync(Cancellation);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(Problem, response.Content.Headers.ContentType?.MediaType);
        using var problem = JsonDocument.Parse(text);
        Assert.Equal(AccountNotFound, problem.RootElement.GetProperty("type").GetString());
        Assert.DoesNotContain(Unknown, text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("nobody", text, StringComparison.OrdinalIgnoreCase);
        var lookup = Assert.Single(host.Logs.Entries, static entry => entry.EventId.Id == 2050);
        Assert.Equal("not_found", lookup.Properties["outcome"]);
        host.AssertNoEmailLogged(Unknown);
    }

    /// <summary>
    /// "Grant premium from the console": the update answers the subject with the
    /// <c>analytics</c> capability, and the user's next capability request succeeds without a
    /// new sign-in; moving back to free takes it away the same way. A repeat changes nothing
    /// and answers <c>unchanged</c>. Each update logs both internal identifiers, the resulting
    /// access, and the outcome, never an email.
    /// </summary>
    [Fact]
    public async Task ATierChangeTakesEffectOnTheNextRequest()
    {
        await using var host = await EntitlementHost.StartAsync(fixture);
        var (administrator, administratorId) = await host.SignInAsync("granting.admin@example.test", administrator: true);
        var (member, memberId) = await host.SignInAsync("granted.member@example.test");
        Assert.Equal(HttpStatusCode.Forbidden, await EntitlementHost.ProbeAsync(member));

        using (var response = await EntitlementHost.UpdateAsync(administrator, memberId, ProductTiers.Premium, administrator: false))
        using (var body = await EntitlementHost.ReadJsonAsync(response, HttpStatusCode.OK, Json))
        {
            Assert.Equal(
                ["userId", "email", "productTier", "capabilities", "isAdministrator", "actorAdministratorRemoved"],
                body.RootElement.EnumerateObject().Select(static member => member.Name));
            Assert.Equal(memberId, body.RootElement.GetProperty("userId").GetGuid());
            Assert.Equal("granted.member@example.test", body.RootElement.GetProperty("email").GetString());
            Assert.Equal("premium", body.RootElement.GetProperty("productTier").GetString());
            Assert.Equal(["analytics"], body.RootElement.GetProperty("capabilities").EnumerateArray().Select(static c => c.GetString()));
            Assert.False(body.RootElement.GetProperty("isAdministrator").GetBoolean());
            Assert.False(body.RootElement.GetProperty("actorAdministratorRemoved").GetBoolean());
        }

        Assert.Equal(HttpStatusCode.OK, await EntitlementHost.ProbeAsync(member));
        var updated = Assert.Single(host.Logs.Entries, static entry => entry.EventId.Id == 2051);
        Assert.Equal("updated", updated.Properties["outcome"]);
        Assert.Equal(administratorId, updated.Properties["actorUserId"]);
        Assert.Equal(memberId, updated.Properties["userId"]);
        Assert.Equal("premium", updated.Properties["productTier"]);
        Assert.Equal(false, updated.Properties["isAdministrator"]);

        var stamp = await host.ScalarAsync<DateTime>($"SELECT updated_at FROM public.users WHERE id = '{memberId}'");
        using (var repeat = await EntitlementHost.UpdateAsync(administrator, memberId, ProductTiers.Premium, administrator: false))
        using (var body = await EntitlementHost.ReadJsonAsync(repeat, HttpStatusCode.OK, Json))
        {
            Assert.Equal("premium", body.RootElement.GetProperty("productTier").GetString());
        }

        Assert.Equal(stamp, await host.ScalarAsync<DateTime>($"SELECT updated_at FROM public.users WHERE id = '{memberId}'"));
        Assert.Contains(host.Logs.Entries, static entry => entry.EventId.Id == 2051 && Equals(entry.Properties["outcome"], "unchanged"));

        using (var revoke = await EntitlementHost.UpdateAsync(administrator, memberId, ProductTiers.Free, administrator: false))
        using (var body = await EntitlementHost.ReadJsonAsync(revoke, HttpStatusCode.OK, Json))
        {
            Assert.Empty(body.RootElement.GetProperty("capabilities").EnumerateArray());
        }

        Assert.Equal(HttpStatusCode.Forbidden, await EntitlementHost.ProbeAsync(member));
        host.AssertNoEmailLogged("granted.member@example.test", "granting.admin@example.test");
    }

    /// <summary>
    /// Both members are required and typed; an unknown tier is <c>400</c> under
    /// <c>productTier</c> whatever the identifier; a malformed or unknown identifier is
    /// <c>404</c> <c>account-not-found</c>, and the body is checked first. Nothing changes.
    /// </summary>
    [Fact]
    public async Task UpdateRefusesInvalidRequestsWithoutAChange()
    {
        await using var host = await EntitlementHost.StartAsync(fixture);
        var (administrator, _) = await host.SignInAsync("strict.admin@example.test", administrator: true);
        var subjectId = await host.CreateUserAsync("strict.subject@example.test");
        var id = subjectId.ToString("D");
        var before = await host.AccessAsync();

        foreach (var (body, expected) in new (string?, Dictionary<string, string[]>)[]
                 {
                     (null, new() { ["productTier"] = ["can't be blank"], ["isAdministrator"] = ["can't be blank"] }),
                     ("not json", new() { ["productTier"] = ["can't be blank"], ["isAdministrator"] = ["can't be blank"] }),
                     ("""{"productTier": "premium"}""", new() { ["isAdministrator"] = ["can't be blank"] }),
                     ("""{"isAdministrator": false, "productTier": null}""", new() { ["productTier"] = ["can't be blank"] }),
                     ("""{"productTier": 1, "isAdministrator": "yes"}""", new() { ["productTier"] = ["is invalid"], ["isAdministrator"] = ["is invalid"] }),
                     ("""{"productTier": "gold", "isAdministrator": false}""", new() { ["productTier"] = ["is invalid"] }),
                     ("""{"productTier": "Premium", "isAdministrator": false}""", new() { ["productTier"] = ["is invalid"] })
                 })
        {
            using var response = await EntitlementHost.UpdateAsync(administrator, id, body);
            var errors = await EntitlementHost.ReadValidationAsync(response);
            Assert.Equal(expected.Keys.Order(StringComparer.Ordinal), errors.Keys.Order(StringComparer.Ordinal));
            foreach (var (member, messages) in expected)
            {
                Assert.Equal(messages, errors[member]);
            }
        }

        // The body is checked before the identifier.
        using (var both = await EntitlementHost.UpdateAsync(administrator, "not-a-user", "{}"))
        {
            Assert.Equal(["isAdministrator", "productTier"], (await EntitlementHost.ReadValidationAsync(both)).Keys.Order(StringComparer.Ordinal));
        }

        // An unknown tier is a body error, so it answers 400 whatever the identifier names.
        foreach (var unknown in new[] { "not-a-user", Guid.NewGuid().ToString("D") })
        {
            using var response = await EntitlementHost.UpdateAsync(administrator, unknown, """{"productTier": "gold", "isAdministrator": false}""");
            var errors = await EntitlementHost.ReadValidationAsync(response);
            Assert.Equal(["productTier"], errors.Keys);
            Assert.Equal(["is invalid"], errors["productTier"]);
        }

        foreach (var unknown in new[] { "not-a-user", Guid.NewGuid().ToString("D"), Guid.NewGuid().ToString("N"), $"{{{subjectId:D}}}" })
        {
            using var response = await EntitlementHost.UpdateAsync(administrator, unknown, EntitlementHost.UpdateBody(ProductTiers.Premium, false));
            Assert.Equal(AccountNotFound, await EntitlementHost.ReadProblemTypeAsync(response, HttpStatusCode.NotFound));
        }

        Assert.Equal(before, await host.AccessAsync());
        var outcomes = host.Logs.Entries
            .Where(static entry => entry.EventId.Id == 2051)
            .Select(static entry => (string)entry.Properties["outcome"]!)
            .ToArray();
        Assert.Equal(6, outcomes.Count(static outcome => outcome == "invalid"));
        Assert.Equal(4, outcomes.Count(static outcome => outcome == "unknown_product_tier"));
        Assert.Equal(4, outcomes.Count(static outcome => outcome == "user_not_found"));
        var unknownTier = host.Logs.Entries.First(static entry =>
            entry.EventId.Id == 2051 && Equals(entry.Properties["outcome"], "unknown_product_tier"));
        Assert.Equal(subjectId, unknownTier.Properties["userId"]);
        Assert.Equal("none", unknownTier.Properties["productTier"]);
        var missing = host.Logs.Entries.First(static entry =>
            entry.EventId.Id == 2051 && Equals(entry.Properties["outcome"], "invalid"));
        Assert.Equal("none", missing.Properties["productTier"]);
        Assert.Null(missing.Properties["isAdministrator"]);
    }

    /// <summary>
    /// "Refuse removing the final administrator": the only administrator removing their own
    /// status, alone or with a tier change, is <c>400</c> under <c>isAdministrator</c> and
    /// changes nothing.
    /// </summary>
    [Fact]
    public async Task RemovingTheFinalAdministratorIsRefused()
    {
        await using var host = await EntitlementHost.StartAsync(fixture);
        var (administrator, administratorId) = await host.SignInAsync("only.admin@example.test", administrator: true);
        var before = await host.AccessAsync();

        foreach (var tier in new[] { ProductTiers.Free, ProductTiers.Premium })
        {
            using var response = await EntitlementHost.UpdateAsync(administrator, administratorId, tier, administrator: false);
            var errors = await EntitlementHost.ReadValidationAsync(response);
            Assert.Equal(["isAdministrator"], errors.Keys);
            Assert.Equal([FinalAdministratorMessage], errors["isAdministrator"]);
        }

        Assert.Equal(before, await host.AccessAsync());
        var refusals = host.Logs.Entries.Where(static entry => entry.EventId.Id == 2051).ToArray();
        Assert.Equal(2, refusals.Length);
        Assert.All(
            refusals,
            entry =>
            {
                Assert.Equal("final_administrator", entry.Properties["outcome"]);
                Assert.Equal(administratorId, entry.Properties["userId"]);
                Assert.Equal(true, entry.Properties["isAdministrator"]);
                Assert.Equal(false, entry.Properties["actorAdministratorRemoved"]);
            });

        using var lookup = await EntitlementHost.LookupAsync(administrator, EntitlementHost.LookupBody("only.admin@example.test"));
        Assert.Equal(HttpStatusCode.OK, lookup.StatusCode);
    }

    /// <summary>
    /// "Demote two administrators concurrently" on the console route: each of the last two
    /// administrators demotes the other. Both requests pass the administrator policy and are
    /// held at the administrators lock (the test holds it until both wait); when it is
    /// released exactly one succeeds and the other is the final-administrator <c>400</c>.
    /// </summary>
    [Fact]
    public async Task ConcurrentDemotionsOfTheLastTwoAdministratorsLeaveOne()
    {
        await using var host = await EntitlementHost.StartAsync(fixture);
        var (first, firstId) = await host.SignInAsync("first.admin@example.test", administrator: true);
        var (second, secondId) = await host.SignInAsync("second.admin@example.test", administrator: true);

        Task<HttpResponseMessage>[] demotions;
        await using (var holder = new NpgsqlConnection(fixture.AdminConnectionString))
        {
            await holder.OpenAsync(Cancellation);
            await using var transaction = await holder.BeginTransactionAsync(Cancellation);
            await using (var hold = new NpgsqlCommand(
                "SELECT pg_advisory_xact_lock(hashtextextended(@key, 0))",
                holder,
                transaction))
            {
                hold.Parameters.AddWithValue("key", AccountAccessService.AdministratorsLockKey);
                await hold.ExecuteNonQueryAsync(Cancellation);
            }

            demotions =
            [
                EntitlementHost.UpdateAsync(first, secondId, ProductTiers.Free, administrator: false),
                EntitlementHost.UpdateAsync(second, firstId, ProductTiers.Free, administrator: false)
            ];

            await WaitForAdvisoryWaitersAsync(holder, transaction, expected: 2);
            Assert.Equal(2L, await host.ScalarAsync<long>("SELECT count(*) FROM public.users WHERE is_admin"));
            await transaction.CommitAsync(Cancellation);
        }

        var responses = await Task.WhenAll(demotions).WaitAsync(TimeSpan.FromSeconds(20), Cancellation);
        try
        {
            Assert.Equal(
                [HttpStatusCode.OK, HttpStatusCode.BadRequest],
                responses.Select(static response => response.StatusCode).Order());
            var refused = Assert.Single(responses, static response => response.StatusCode == HttpStatusCode.BadRequest);
            var errors = await EntitlementHost.ReadValidationAsync(refused);
            Assert.Equal([FinalAdministratorMessage], errors["isAdministrator"]);
            Assert.Equal(1L, await host.ScalarAsync<long>("SELECT count(*) FROM public.users WHERE is_admin"));
        }
        finally
        {
            foreach (var response in responses)
            {
                response.Dispose();
            }
        }
    }

    /// <summary>
    /// "Remove one's own administrator status": with another administrator present, the
    /// update succeeds and reports it, and the actor's next console requests are <c>403</c>.
    /// </summary>
    [Fact]
    public async Task RemovingOnesOwnAdministratorStatusClosesTheConsole()
    {
        await using var host = await EntitlementHost.StartAsync(fixture);
        var (actor, actorId) = await host.SignInAsync("leaving.admin@example.test", administrator: true);
        await host.SignInAsync("staying.admin@example.test", administrator: true);

        using (var response = await EntitlementHost.UpdateAsync(actor, actorId, ProductTiers.Free, administrator: false))
        using (var body = await EntitlementHost.ReadJsonAsync(response, HttpStatusCode.OK, Json))
        {
            Assert.Equal(actorId, body.RootElement.GetProperty("userId").GetGuid());
            Assert.False(body.RootElement.GetProperty("isAdministrator").GetBoolean());
            Assert.True(body.RootElement.GetProperty("actorAdministratorRemoved").GetBoolean());
        }

        var removed = Assert.Single(host.Logs.Entries, static entry => entry.EventId.Id == 2051);
        Assert.Equal(true, removed.Properties["actorAdministratorRemoved"]);
        Assert.Equal(actorId, removed.Properties["actorUserId"]);
        Assert.Equal(actorId, removed.Properties["userId"]);

        using var lookup = await EntitlementHost.LookupAsync(actor, EntitlementHost.LookupBody("staying.admin@example.test"));
        Assert.Equal("urn:grimoire:problem:forbidden", await EntitlementHost.ReadProblemTypeAsync(lookup, HttpStatusCode.Forbidden));
        using var console = await EntitlementHost.SendAsync(actor, HttpMethod.Post, EntitlementHost.ConsolePath, null);
        Assert.Equal(HttpStatusCode.Forbidden, console.StatusCode);
    }

    /// <summary>
    /// The application maps both routes itself, so every test here runs on the real route
    /// table and pipeline; the test host adds only the analytics-capability probe.
    /// </summary>
    [Fact]
    public async Task TheApplicationMapsBothRoutes()
    {
        await using var host = await EntitlementHost.StartAsync(fixture);

        var routes = host.Factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Where(static endpoint => endpoint.RoutePattern.RawText?.StartsWith(AnalyticsProductAccessEndpoints.Prefix, StringComparison.Ordinal) == true)
            .Select(static endpoint => (
                endpoint.RoutePattern.RawText,
                endpoint.Metadata.GetRequiredMetadata<IHttpMethodMetadata>().HttpMethods.Single(),
                endpoint.Metadata.GetRequiredMetadata<IEndpointNameMetadata>().EndpointName))
            .Order()
            .ToArray();

        Assert.Equal(
            [
                (AnalyticsProductAccessEndpoints.LookupPath, "POST", "LookupAdminProductAccess"),
                (AnalyticsProductAccessEndpoints.UpdatePath, "PATCH", "UpdateAdminProductAccess")
            ],
            routes);
    }

    /// <summary>
    /// Both routes are unsafe: a missing expected-user header is <c>409</c>
    /// <c>principal-changed</c>, even when the antiforgery token is missing too; a missing
    /// antiforgery token alone is <c>400</c> <c>antiforgery</c>;
    /// a body over 16 KiB is <c>413</c>, and none of them changes anything.
    /// </summary>
    [Fact]
    public async Task UnsafeRequestsPassRequestProtectionFirst()
    {
        await using var host = await EntitlementHost.StartAsync(fixture);
        var (administrator, _) = await host.SignInAsync("protected.admin@example.test", administrator: true);
        var subjectId = await host.CreateUserAsync("protected.subject@example.test");
        var path = $"/app-api/admin/product-access/users/{subjectId:D}";
        var body = EntitlementHost.UpdateBody(ProductTiers.Premium, true);
        var before = await host.AccessAsync();

        var lookupBody = EntitlementHost.LookupBody("protected.subject@example.test");
        foreach (var (method, route, content) in new[] { (HttpMethod.Patch, path, body), (HttpMethod.Post, EntitlementHost.LookupPath, lookupBody) })
        {
            // A missing expected user is 409, and it wins when the antiforgery token is missing too.
            foreach (var antiforgery in new[] { true, false })
            {
                using var changed = await EntitlementHost.SendAsync(administrator, method, route, content, antiforgery, expectedUser: false);
                Assert.Equal("urn:grimoire:problem:principal-changed", await EntitlementHost.ReadProblemTypeAsync(changed, HttpStatusCode.Conflict));
            }
        }

        foreach (var (method, route) in new[] { (HttpMethod.Patch, path), (HttpMethod.Post, EntitlementHost.LookupPath) })
        {
            using var forged = await EntitlementHost.SendAsync(administrator, method, route, body, antiforgery: false);
            Assert.Equal("urn:grimoire:problem:antiforgery", await EntitlementHost.ReadProblemTypeAsync(forged, HttpStatusCode.BadRequest));
        }

        var oversized = JsonSerializer.Serialize(new
        {
            productTier = ProductTiers.Premium,
            isAdministrator = true,
            padding = new string('x', 17 * 1024)
        });
        foreach (var (method, route) in new[] { (HttpMethod.Patch, path), (HttpMethod.Post, EntitlementHost.LookupPath) })
        {
            using var large = await EntitlementHost.SendAsync(administrator, method, route, oversized);
            Assert.Equal("urn:grimoire:problem:payload-too-large", await EntitlementHost.ReadProblemTypeAsync(large, HttpStatusCode.RequestEntityTooLarge));
        }

        Assert.Equal(before, await host.AccessAsync());
        Assert.DoesNotContain(host.Logs.Entries, static entry => entry.EventId.Id is 2050 or 2051);
    }

    private static async Task WaitForAdvisoryWaitersAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        int expected)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(Cancellation);
        limit.CancelAfter(TimeSpan.FromSeconds(20));
        while (true)
        {
            await using var command = new NpgsqlCommand(
                "SELECT count(*) FROM pg_locks WHERE locktype = 'advisory' AND NOT granted " +
                "AND database = (SELECT oid FROM pg_database WHERE datname = current_database())",
                connection,
                transaction);
            if (Convert.ToInt64(await command.ExecuteScalarAsync(limit.Token), CultureInfo.InvariantCulture) >= expected)
            {
                return;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(25), limit.Token);
        }
    }
}
