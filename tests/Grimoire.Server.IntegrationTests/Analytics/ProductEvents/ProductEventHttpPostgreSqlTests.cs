using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.Features.Analytics.Internal.Persistence;
using Grimoire.Server.IntegrationTests.Accounts;
using Grimoire.Server.IntegrationTests.Analytics.Entitlement;
using Grimoire.Server.IntegrationTests.Persistence;
using static Grimoire.Server.IntegrationTests.Analytics.AnalyticsVectors;

namespace Grimoire.Server.IntegrationTests.Analytics.ProductEvents;

/// <summary>
/// <c>POST /app-api/analytics/events</c> on the real web host and PostgreSQL 16: every
/// vocabulary row stored with its normalized shape under the caller, every refusal rule
/// answered under its field key with nothing stored, the 4 KiB limit, the closed gate, the
/// session policy and request protection, and the diagnostics, which carry categorical fields
/// or field keys and never a value.
/// </summary>
[Collection(AnalyticsEventsPostgreSqlTestGroup.Name)]
public sealed class ProductEventHttpPostgreSqlTests(PostgreSqlFixture fixture)
{
    private const string CardId = "1a2b3c4d-5e6f-4a7b-8c9d-0e1f2a3b4c5d";
    private const string PrintId = "0b0c8a3e-6f2d-4c47-9a3e-1d2f3a4b5c6d";
    private const string Blank = "can't be blank";
    private const string Invalid = "is invalid";

    private const string StoredRowSql = """
        SELECT coalesce(json_agg(json_build_object(
                   'eventName', event_name,
                   'surface', surface,
                   'deviceClass', device_class,
                   'acquisitionContext', acquisition_context,
                   'valueIntent', value_intent,
                   'metadata', metadata,
                   'userId', user_id))::text, '[]')
        FROM public.product_events
        """;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    /// <summary>
    /// Every case of the event vectors is accepted with <c>204</c> and stored exactly as the
    /// vector's stored shape, under the caller, with one recorded event per post carrying the
    /// normalized categorical fields.
    /// </summary>
    [Fact]
    public async Task EveryVocabularyRowIsStoredWithItsNormalizedShape()
    {
        await using var host = await AnalyticsRoutesHost.StartAsync(fixture);
        var (browser, userId) = await host.SignInAsync("events.vectors@example.test");

        var recordedBefore = 0;
        foreach (var vector in Cases(AnalyticsVectors.Events, EventCases))
        {
            using var response = await AnalyticsRoutesHost.PostEventAsync(browser, vector.GetProperty("body").GetRawText());
            await AnalyticsRoutesHost.AssertNoContentAsync(response);

            var row = Assert.Single(await StoredAsync(host));
            var stored = vector.GetProperty("stored");
            foreach (var member in new[] { "eventName", "surface", "deviceClass", "acquisitionContext", "valueIntent" })
            {
                Assert.True(
                    JsonElement.DeepEquals(stored.GetProperty(member), row.GetProperty(member)),
                    $"{Id(vector)}: {member} stored {row.GetProperty(member)}, expected {stored.GetProperty(member)}");
            }

            Assert.True(
                JsonElement.DeepEquals(ExpectedMetadata(stored.GetProperty("metadata")), row.GetProperty("metadata")),
                $"{Id(vector)}: metadata stored {row.GetProperty("metadata")}, expected {stored.GetProperty("metadata")}");
            Assert.Equal(userId, row.GetProperty("userId").GetGuid());

            var recorded = Assert.Single(host.Events(2040).Skip(recordedBefore));
            recordedBefore++;
            Assert.Equal(Text(stored, "eventName"), recorded.Properties["eventName"]);
            Assert.Equal(Text(stored, "surface"), recorded.Properties["surface"]);
            Assert.Equal(Text(stored, "deviceClass"), recorded.Properties["deviceClass"]);
            Assert.Equal(Text(stored, "acquisitionContext") ?? "none", recorded.Properties["acquisitionContext"]);
            Assert.Equal(Text(stored, "valueIntent") ?? "none", recorded.Properties["valueIntent"]);

            await host.ExecuteAsync("TRUNCATE public.product_events");
        }
    }

    /// <summary>The spec's recording scenarios: a pack set selection, a group-sized creation, a creation in the manual context, and an unknown device class.</summary>
    [Fact]
    public async Task RecordsTheSpecifiedScenarios()
    {
        await using var host = await AnalyticsRoutesHost.StartAsync(fixture);
        var (browser, _) = await host.SignInAsync("events.scenarios@example.test");

        var row = await PostAndReadAsync(host, browser, """
            {"eventName":"pack_set_selected","surface":"catalog_index","deviceClass":"desktop","metadata":{"setCode":" mh3 "}}
            """);
        Assert.Equal("pack", row.GetProperty("acquisitionContext").GetString());
        AssertMetadata("""{"set_code":"MH3"}""", row);

        row = await PostAndReadAsync(host, browser, $$"""
            {"eventName":"collection_card_created","surface":"card_form","deviceClass":"mobile",
             "metadata":{"cardId":"{{CardId}}","quantity":4,"saveMode":"save_and_add_another"} }
            """);
        AssertMetadata($$"""{"card_id":"{{CardId}}","catalog_print_id":null,"quantity":4,"save_mode":"save_and_add_another"}""", row);

        row = await PostAndReadAsync(host, browser, $$"""
            {"eventName":"collection_card_created","surface":"card_form","acquisitionContext":"manual",
             "metadata":{"cardId":"{{CardId}}","catalogPrintId":"{{PrintId}}","quantity":1} }
            """);
        Assert.Equal("manual", row.GetProperty("acquisitionContext").GetString());
        AssertMetadata($$"""{"card_id":"{{CardId}}","catalog_print_id":"{{PrintId}}","quantity":1,"save_mode":"save"}""", row);

        row = await PostAndReadAsync(host, browser, """
            {"eventName":"value_surface_engaged","surface":"collection_index","deviceClass":"watch","valueIntent":"collection_overview"}
            """);
        Assert.Equal("unknown", row.GetProperty("deviceClass").GetString());
    }

    /// <summary>
    /// The spec's quick add scenario: an Add One on Quick Add stores its save mode and the
    /// group's count, and its undo stores no metadata; an Add One on the catalog page and its
    /// undo keep the page's acquisition context.
    /// </summary>
    [Fact]
    public async Task RecordsAQuickAddAndItsUndo()
    {
        await using var host = await AnalyticsRoutesHost.StartAsync(fixture);
        var (browser, userId) = await host.SignInAsync("events.quickadd@example.test");

        var row = await PostAndReadAsync(host, browser, $$"""
            {"eventName":"collection_card_created","surface":"quick_add","deviceClass":"desktop",
             "metadata":{"cardId":"{{CardId}}","catalogPrintId":"{{PrintId}}","quantity":2,"saveMode":"add_one"} }
            """);
        Assert.Equal("quick_add", row.GetProperty("surface").GetString());
        Assert.Equal(JsonValueKind.Null, row.GetProperty("acquisitionContext").ValueKind);
        AssertMetadata($$"""{"card_id":"{{CardId}}","catalog_print_id":"{{PrintId}}","quantity":2,"save_mode":"add_one"}""", row);

        row = await PostAndReadAsync(host, browser, $$"""
            {"eventName":"collection_add_undone","surface":"quick_add","deviceClass":"desktop",
             "metadata":{"cardId":"{{CardId}}","quantity":2,"saveMode":"add_one"} }
            """);
        Assert.Equal("collection_add_undone", row.GetProperty("eventName").GetString());
        Assert.Equal("quick_add", row.GetProperty("surface").GetString());
        Assert.Equal(JsonValueKind.Null, row.GetProperty("valueIntent").ValueKind);
        Assert.Equal(userId, row.GetProperty("userId").GetGuid());
        AssertMetadata("{}", row);

        row = await PostAndReadAsync(host, browser, $$"""
            {"eventName":"collection_card_created","surface":"catalog_show","acquisitionContext":"single_card",
             "metadata":{"cardId":"{{CardId}}","catalogPrintId":"{{PrintId}}","quantity":5,"saveMode":"add_one"} }
            """);
        Assert.Equal("single_card", row.GetProperty("acquisitionContext").GetString());
        AssertMetadata($$"""{"card_id":"{{CardId}}","catalog_print_id":"{{PrintId}}","quantity":5,"save_mode":"add_one"}""", row);

        row = await PostAndReadAsync(host, browser, """
            {"eventName":"collection_add_undone","surface":"catalog_show","acquisitionContext":"single_card"}
            """);
        Assert.Equal("catalog_show", row.GetProperty("surface").GetString());
        Assert.Equal("single_card", row.GetProperty("acquisitionContext").GetString());
        AssertMetadata("{}", row);

        Assert.Equal(
            [
                ("collection_card_created", "quick_add"),
                ("collection_add_undone", "quick_add"),
                ("collection_card_created", "catalog_show"),
                ("collection_add_undone", "catalog_show")
            ],
            host.Events(2040).Select(static entry => (entry.Properties["eventName"], entry.Properties["surface"])));
    }

    /// <summary>
    /// An owner named anywhere in the body is ignored: the event is stored under the caller and
    /// no <c>userId</c> member reaches the stored metadata.
    /// </summary>
    [Fact]
    public async Task StoresTheEventUnderTheCallerWhateverTheBodySays()
    {
        await using var host = await AnalyticsRoutesHost.StartAsync(fixture);
        var (browser, userId) = await host.SignInAsync("events.owner@example.test");
        var other = await host.CreateUserAsync("events.other@example.test");

        var row = await PostAndReadAsync(host, browser, $$"""
            {"eventName":"value_surface_engaged","surface":"card_show","valueIntent":"card_detail",
             "userId":"{{other}}","ownerId":"{{other}}",
             "metadata":{"cardId":"{{CardId}}","userId":"{{other}}","user_id":"{{other}}"} }
            """);

        Assert.Equal(userId, row.GetProperty("userId").GetGuid());
        AssertMetadata($$"""{"card_id":"{{CardId}}"}""", row);
        Assert.Equal(0L, await host.ScalarAsync<long>($"SELECT count(*) FROM public.product_events WHERE user_id = '{other}'"));
    }

    /// <summary>
    /// A non-string device class is stored as <c>unknown</c>, and a non-string optional
    /// context or intent as none; none of them refuses the event.
    /// </summary>
    [Fact]
    public async Task StoresNonStringOptionalMembersAsNone()
    {
        await using var host = await AnalyticsRoutesHost.StartAsync(fixture);
        var (browser, _) = await host.SignInAsync("events.nonstring@example.test");

        var row = await PostAndReadAsync(host, browser, """
            {"eventName":"value_surface_engaged","surface":"collection_index","deviceClass":7,"valueIntent":"collection_overview",
             "acquisitionContext":["pack"]}
            """);
        Assert.Equal("unknown", row.GetProperty("deviceClass").GetString());
        Assert.Equal(JsonValueKind.Null, row.GetProperty("acquisitionContext").ValueKind);

        row = await PostAndReadAsync(host, browser, $$"""
            {"eventName":"collection_card_created","surface":"card_form","deviceClass":{"kind":"phone"},"acquisitionContext":true,
             "metadata":{"cardId":"{{CardId}}","quantity":1} }
            """);
        Assert.Equal("unknown", row.GetProperty("deviceClass").GetString());
        Assert.Equal(JsonValueKind.Null, row.GetProperty("acquisitionContext").ValueKind);

        row = await PostAndReadAsync(host, browser, """
            {"eventName":"repeat_maintenance_saved","surface":"card_form","valueIntent":[],"deviceClass":false}
            """);
        Assert.Equal("unknown", row.GetProperty("deviceClass").GetString());
        Assert.Equal(JsonValueKind.Null, row.GetProperty("valueIntent").ValueKind);
        AssertMetadata("""{"catalog_print_id":null}""", row);
        Assert.Empty(host.Events(2041));
    }

    public static TheoryData<string, string> Refusals => new()
    {
        // Event name.
        { """{"surface":"catalog_index"}""", $"eventName={Blank}" },
        { """{"eventName":null,"surface":"catalog_index"}""", $"eventName={Blank}" },
        { """{"eventName":"collection_card_deleted","surface":"catalog_index"}""", $"eventName={Invalid}" },
        { """{"eventName":"Pack_Set_Selected","surface":"catalog_index"}""", $"eventName={Invalid}" },

        // Surface.
        { """{"eventName":"pack_set_selected","surface":"card_show"}""", $"surface={Invalid}" },
        { """{"eventName":"pack_set_selected"}""", $"surface={Blank}" },
        { """{"eventName":"repeat_maintenance_saved","surface":"catalog_show"}""", $"surface={Invalid}" },
        { """{"eventName":"collection_add_undone","surface":"card_form"}""", $"surface={Invalid}" },
        { """{"eventName":"collection_add_undone"}""", $"surface={Blank}" },
        { """{"eventName":"repeat_maintenance_saved","surface":"quick_add"}""", $"surface={Invalid}" },

        // Required context and intent.
        { """{"eventName":"collection_add_context_selected","surface":"collection_index"}""", $"acquisitionContext={Blank}" },
        { """{"eventName":"collection_add_context_selected","surface":"catalog_index","acquisitionContext":"bulk"}""", $"acquisitionContext={Invalid}" },
        { """{"eventName":"value_surface_engaged","surface":"collection_index"}""", $"valueIntent={Blank}" },
        { """{"eventName":"value_surface_engaged","surface":"card_show","valueIntent":"portfolio"}""", $"valueIntent={Invalid}" },

        // Known metadata values.
        { """{"eventName":"collection_add_context_selected","surface":"catalog_index","acquisitionContext":"pack","metadata":{"from":"collection_index"}}""", $"from={Invalid}" },
        { """{"eventName":"pack_set_selected","surface":"catalog_index","metadata":{"setCode":"   "}}""", $"setCode={Invalid}" },
        { """{"eventName":"pack_set_selected","surface":"catalog_index","metadata":{"setCode":"ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456"}}""", $"setCode={Invalid}" },
        { """{"eventName":"collection_card_created","surface":"card_form","metadata":{"cardId":"card-1"}}""", $"cardId={Invalid}" },
        { """{"eventName":"collection_card_created","surface":"card_form","metadata":{"cardId":"1a2b3c4d5e6f4a7b8c9d0e1f2a3b4c5d"}}""", $"cardId={Invalid}" },
        { """{"eventName":"collection_card_created","surface":"catalog_show","metadata":{"catalogPrintId":"not-a-print"}}""", $"catalogPrintId={Invalid}" },
        { """{"eventName":"collection_card_created","surface":"card_form","metadata":{"quantity":0}}""", $"quantity={Invalid}" },
        { """{"eventName":"collection_card_created","surface":"card_form","metadata":{"quantity":2147483648}}""", $"quantity={Invalid}" },
        { """{"eventName":"collection_card_created","surface":"card_form","metadata":{"quantity":"4"}}""", $"quantity={Invalid}" },
        { """{"eventName":"collection_card_created","surface":"card_form","metadata":{"saveMode":"later"}}""", $"saveMode={Invalid}" },
        { """{"eventName":"collection_card_created","surface":"quick_add","metadata":{"saveMode":"Add_One"}}""", $"saveMode={Invalid}" },
        { """{"eventName":"repeat_maintenance_saved","surface":"card_form","metadata":{"cardId":"card-1"}}""", $"cardId={Invalid}" },
        { """{"eventName":"value_surface_engaged","surface":"collection_index","valueIntent":"highest_value_sort","metadata":{"sort":"name"}}""", $"sort={Invalid}" },
        { """{"eventName":"value_surface_engaged","surface":"card_show","valueIntent":"card_detail","metadata":{"cardId":null}}""", $"cardId={Invalid}" },

        // Members of the wrong JSON type.
        { """{"eventName":7,"surface":"catalog_index"}""", $"eventName={Invalid}" },
        { """{"eventName":"pack_set_selected","surface":["catalog_index"]}""", $"surface={Invalid}" },
        { """{"eventName":"collection_add_context_selected","surface":"collection_index","acquisitionContext":7}""", $"acquisitionContext={Invalid}" },
        { """{"eventName":"value_surface_engaged","surface":"card_show","valueIntent":{}}""", $"valueIntent={Invalid}" },
        { """{"eventName":"pack_set_selected","surface":"catalog_index","metadata":"setCode=MH3"}""", $"metadata={Invalid}" },
        { """{"eventName":"pack_set_selected","surface":"catalog_index","metadata":[{"setCode":"MH3"}]}""", $"metadata={Invalid}" },

        // Several fields, in wire order.
        { """{"eventName":"pack_set_selected","surface":"card_show","deviceClass":false,"metadata":{"setCode":""}}""", $"surface={Invalid};setCode={Invalid}" },
        { """{"eventName":"collection_card_created","surface":"card_form","metadata":{"saveMode":"x","quantity":0,"catalogPrintId":1,"cardId":"x"}}""", $"cardId={Invalid};catalogPrintId={Invalid};quantity={Invalid};saveMode={Invalid}" },
        { """{"eventName":"collection_add_context_selected","metadata":{"from":"elsewhere"}}""", $"surface={Blank};acquisitionContext={Blank}" }
    };

    /// <summary>
    /// Each refusal rule answers <c>400</c> validation naming exactly its wire members with
    /// their messages, in wire order, stores nothing, and logs one rejection with its field keys.
    /// </summary>
    [Theory]
    [MemberData(nameof(Refusals))]
    public async Task RefusesEachRuleUnderItsFieldKeyAndStoresNothing(string body, string expected)
    {
        await using var host = await AnalyticsRoutesHost.StartAsync(fixture);
        var (browser, _) = await host.SignInAsync("events.refusals@example.test");
        var expectedErrors = expected.Split(';').Select(static pair => pair.Split('=')).ToArray();

        using var response = await AnalyticsRoutesHost.PostEventAsync(browser, body);
        var errors = await AnalyticsRoutesHost.ReadValidationAsync(response);

        Assert.Equal(expectedErrors.Select(static pair => pair[0]), errors.Select(static error => error.Key));
        Assert.Equal(expectedErrors.Select(static pair => pair[1]), errors.Select(static error => Assert.Single(error.Value)));
        Assert.Equal(0L, await host.ProductEventCountAsync());
        Assert.Empty(host.Events(2040));
        var rejected = Assert.Single(host.Events(2041));
        Assert.Equal("validation", rejected.Properties["reason"]);
        Assert.Equal(
            string.Join(',', expectedErrors.Select(static pair => pair[0]).Order(StringComparer.Ordinal)),
            rejected.Properties["fieldKeys"]);
    }

    /// <summary>
    /// A missing, empty, malformed, or non-object body, or one sent as another media type, is a
    /// <c>400</c> under <c>body</c> alone, stores nothing, and logs a malformed rejection.
    /// </summary>
    [Fact]
    public async Task RefusesAnUnreadableBodyUnderBody()
    {
        await using var host = await AnalyticsRoutesHost.StartAsync(fixture);
        var (browser, _) = await host.SignInAsync("events.unreadable@example.test");
        const string Valid = """{"eventName":"pack_set_selected","surface":"catalog_index"}""";

        var cases = new (string? Body, string MediaType)[]
        {
            (null, AnalyticsRoutesHost.Json),
            (string.Empty, AnalyticsRoutesHost.Json),
            ("not json", AnalyticsRoutesHost.Json),
            ("""{"eventName":"pack_set_selected",""", AnalyticsRoutesHost.Json),
            ("[]", AnalyticsRoutesHost.Json),
            ("\"pack_set_selected\"", AnalyticsRoutesHost.Json),
            ("null", AnalyticsRoutesHost.Json),
            (Valid, "text/plain"),
            ("""{"eventName":"\ud800","surface":"catalog_index"}""", AnalyticsRoutesHost.Json),
            ("""{"eventName":"pack_set_selected","surface":"catalog_index","metadata":{"\udc00":1}}""", AnalyticsRoutesHost.Json),
            ("""{"eventName":"pack_set_selected","surface":"catalog_index","padding":["ok","\ud83d"]}""", AnalyticsRoutesHost.Json)
        };
        foreach (var (body, mediaType) in cases)
        {
            using var response = await AnalyticsRoutesHost.PostEventAsync(browser, body, mediaType: mediaType);
            var errors = await AnalyticsRoutesHost.ReadValidationAsync(response);
            var error = Assert.Single(errors);
            Assert.Equal("body", error.Key);
            Assert.Equal([Invalid], error.Value);
        }

        // Raw bytes that are not UTF-8, in a value and in a member name.
        byte[][] invalidUtf8 =
        [
            [.. "{\"eventName\":\""u8, 0xFF, .. "\",\"surface\":\"catalog_index\"}"u8],
            [.. "{\"eventName\":\"pack_set_selected\",\"surface\":\"catalog_index\",\""u8, 0xC3, 0x28, .. "\":1}"u8]
        ];
        foreach (var bytes in invalidUtf8)
        {
            var content = new ByteArrayContent(bytes);
            content.Headers.ContentType = new MediaTypeHeaderValue(AnalyticsRoutesHost.Json);
            using var response = await AnalyticsRoutesHost.SendAsync(browser, HttpMethod.Post, AnalyticsRoutesHost.EventsPath, content);
            var error = Assert.Single(await AnalyticsRoutesHost.ReadValidationAsync(response));
            Assert.Equal("body", error.Key);
            Assert.Equal([Invalid], error.Value);
        }

        Assert.Equal(0L, await host.ProductEventCountAsync());
        var rejections = host.Events(2041);
        Assert.Equal(cases.Length + invalidUtf8.Length, rejections.Length);
        Assert.All(rejections, static entry =>
        {
            Assert.Equal("malformed", entry.Properties["reason"]);
            Assert.Equal("body", entry.Properties["fieldKeys"]);
        });
    }

    /// <summary>
    /// A body of exactly 4 KiB is accepted; one byte more answers <c>413</c> by its declared
    /// length, and a larger body without a declared length answers <c>413</c> by what is read.
    /// Neither stores anything.
    /// </summary>
    [Fact]
    public async Task RefusesABodyOverFourKibibytes()
    {
        await using var host = await AnalyticsRoutesHost.StartAsync(fixture);
        var (browser, _) = await host.SignInAsync("events.limit@example.test");

        using (var atLimit = await AnalyticsRoutesHost.PostEventAsync(browser, Padded(4096)))
        {
            await AnalyticsRoutesHost.AssertNoContentAsync(atLimit);
        }

        Assert.Equal(1L, await host.ProductEventCountAsync());

        using (var overLimit = await AnalyticsRoutesHost.PostEventAsync(browser, Padded(4097)))
        {
            Assert.Equal(
                "urn:grimoire:problem:payload-too-large",
                await AnalyticsRoutesHost.ReadProblemTypeAsync(overLimit, HttpStatusCode.RequestEntityTooLarge));
        }

        using (var undeclared = await AnalyticsRoutesHost.SendAsync(
                   browser,
                   HttpMethod.Post,
                   AnalyticsRoutesHost.EventsPath,
                   new UndeclaredLengthContent(Encoding.UTF8.GetBytes(Padded(6000)))))
        {
            Assert.Equal(
                "urn:grimoire:problem:payload-too-large",
                await AnalyticsRoutesHost.ReadProblemTypeAsync(undeclared, HttpStatusCode.RequestEntityTooLarge));
        }

        Assert.Equal(1L, await host.ProductEventCountAsync());
        var rejections = host.Events(2041);
        Assert.Equal(2, rejections.Length);
        Assert.All(rejections, static entry =>
        {
            Assert.Equal("too_large", entry.Properties["reason"]);
            Assert.Equal("body", entry.Properties["fieldKeys"]);
        });
    }

    /// <summary>
    /// While the analytics gate is closed, every post, valid or not, answers <c>503</c>
    /// <c>analytics-unavailable</c> with the state token, stores nothing, and logs the
    /// unavailable event by state.
    /// </summary>
    [Theory]
    [InlineData("absent")]
    [InlineData("incompatible")]
    public async Task AnswersUnavailableWhileTheGateIsClosed(string token)
    {
        await using var host = await AnalyticsRoutesHost.StartAsync(fixture, new ClosedAnalyticsStateProbe(token == "absent" ? AnalyticsState.Absent : AnalyticsState.Incompatible));
        var (browser, _) = await host.SignInAsync("events.closed@example.test");

        foreach (var body in new[]
                 {
                     """{"eventName":"pack_set_selected","surface":"catalog_index","metadata":{"setCode":"MH3"}}""",
                     """{"eventName":"collection_card_deleted"}""",
                     Padded(5000)
                 })
        {
            using var response = await AnalyticsRoutesHost.PostEventAsync(browser, body);
            Assert.Equal(token, await AnalyticsRoutesHost.ReadUnavailableStateAsync(response));
        }

        Assert.Equal(0L, await host.ProductEventCountAsync());
        var unavailable = host.Events(2042);
        Assert.Equal(3, unavailable.Length);
        Assert.All(unavailable, entry => Assert.Equal(token, entry.Properties["state"]));
        Assert.Empty(host.Events(2040));
        Assert.Empty(host.Events(2041));
    }

    /// <summary>
    /// With every check failing at once (a closed gate, no antiforgery token, and an expected
    /// user naming someone else), the answers peel in order: <c>409</c>
    /// <c>principal-changed</c>, then <c>400</c> <c>antiforgery</c>, then the <c>503</c>.
    /// </summary>
    [Fact]
    public async Task AnswersPrincipalChangedThenAntiforgeryThenUnavailable()
    {
        await using var host = await AnalyticsRoutesHost.StartAsync(fixture, new ClosedAnalyticsStateProbe(AnalyticsState.Absent));
        var (browser, userId) = await host.SignInAsync("events.order@example.test");
        var other = await host.CreateUserAsync("events.order.other@example.test");
        const string Body = """{"eventName":"pack_set_selected","surface":"catalog_index"}""";

        async Task<HttpResponseMessage> PostAsync(Guid expectedUser, bool antiforgery)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, AnalyticsRoutesHost.EventsPath)
            {
                Content = new StringContent(Body, Encoding.UTF8, AnalyticsRoutesHost.Json)
            };
            request.Headers.Add("X-Grimoire-Expected-User", expectedUser.ToString("D"));
            if (antiforgery)
            {
                request.Headers.Add("X-XSRF-TOKEN", browser.AntiforgeryToken);
            }

            return await browser.SendAsync(request, Cancellation);
        }

        using (var response = await PostAsync(other, antiforgery: false))
        {
            Assert.Equal(
                "urn:grimoire:problem:principal-changed",
                await AnalyticsRoutesHost.ReadProblemTypeAsync(response, HttpStatusCode.Conflict));
        }

        using (var response = await PostAsync(userId, antiforgery: false))
        {
            Assert.Equal(
                "urn:grimoire:problem:antiforgery",
                await AnalyticsRoutesHost.ReadProblemTypeAsync(response, HttpStatusCode.BadRequest));
        }

        using (var response = await PostAsync(userId, antiforgery: true))
        {
            Assert.Equal("absent", await AnalyticsRoutesHost.ReadUnavailableStateAsync(response));
        }

        Assert.Single(host.Events(2042));
        Assert.Equal(0L, await host.ProductEventCountAsync());
    }

    /// <summary>
    /// Any signed-in user may post, whatever the tier or administrator status. An anonymous
    /// caller and a bearer token get <c>401</c>; a missing expected user gets <c>409</c>
    /// <c>principal-changed</c> and a missing antiforgery token <c>400</c> <c>antiforgery</c>.
    /// None of the refused posts stores anything or reaches the recorder.
    /// </summary>
    [Fact]
    public async Task AdmitsAnySignedInUserBehindRequestProtection()
    {
        await using var host = await AnalyticsRoutesHost.StartAsync(fixture);
        var (free, freeId) = await host.SignInAsync("events.free@example.test");
        var (premium, _) = await host.SignInAsync("events.premium@example.test", tier: ProductTiers.Premium);
        var (administrator, _) = await host.SignInAsync("events.admin@example.test", administrator: true);
        var anonymous = new AccountBrowser(host.Client);
        await anonymous.FetchAntiforgeryAsync(Cancellation);
        var token = await host.BearerTokenAsync(freeId);
        const string Body = """{"eventName":"value_surface_engaged","surface":"collection_index","valueIntent":"collection_overview"}""";

        using (var response = await AnalyticsRoutesHost.PostEventAsync(anonymous, Body))
        {
            Assert.Equal(
                "urn:grimoire:problem:unauthenticated",
                await AnalyticsRoutesHost.ReadProblemTypeAsync(response, HttpStatusCode.Unauthorized));
        }

        using (var request = new HttpRequestMessage(HttpMethod.Post, AnalyticsRoutesHost.EventsPath)
        {
            Content = new StringContent(Body, Encoding.UTF8, AnalyticsRoutesHost.Json)
        })
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var bearer = await host.Client.SendAsync(request, Cancellation);
            Assert.Equal(HttpStatusCode.Unauthorized, bearer.StatusCode);
        }

        using (var response = await AnalyticsRoutesHost.PostEventAsync(free, Body, expectedUser: false))
        {
            Assert.Equal(
                "urn:grimoire:problem:principal-changed",
                await AnalyticsRoutesHost.ReadProblemTypeAsync(response, HttpStatusCode.Conflict));
        }

        using (var response = await AnalyticsRoutesHost.PostEventAsync(free, Body, antiforgery: false))
        {
            Assert.Equal(
                "urn:grimoire:problem:antiforgery",
                await AnalyticsRoutesHost.ReadProblemTypeAsync(response, HttpStatusCode.BadRequest));
        }

        Assert.Equal(0L, await host.ProductEventCountAsync());
        Assert.Empty(host.Events(2040));
        Assert.Empty(host.Events(2041));

        foreach (var browser in new[] { free, premium, administrator })
        {
            using var response = await AnalyticsRoutesHost.PostEventAsync(browser, Body);
            await AnalyticsRoutesHost.AssertNoContentAsync(response);
        }

        Assert.Equal(3L, await host.ProductEventCountAsync());
    }

    /// <summary>
    /// The recorded event carries the categorical fields alone, and a rejection its field keys
    /// alone: no metadata value, rejected value, identifier, or email reaches any log entry.
    /// </summary>
    [Fact]
    public async Task LogsCategoricalFieldsAndFieldKeysOnly()
    {
        await using var host = await AnalyticsRoutesHost.StartAsync(fixture);
        var (browser, userId) = await host.SignInAsync("events.redaction@example.test");
        const string CardSecret = "9f8e7d6c-5b4a-4c3d-8e2f-1a0b9c8d7e6f";
        const string PrintSecret = "8e7d6c5b-4a3c-4d2e-9f1a-0b9c8d7e6f5a";

        using (var response = await AnalyticsRoutesHost.PostEventAsync(browser, $$"""
                   {"eventName":"collection_card_created","surface":"catalog_show","acquisitionContext":"single_card",
                    "metadata":{"cardId":"{{CardSecret}}","catalogPrintId":"{{PrintSecret}}","quantity":7,"note":"QuietNote"} }
                   """))
        {
            await AnalyticsRoutesHost.AssertNoContentAsync(response);
        }

        using (var response = await AnalyticsRoutesHost.PostEventAsync(browser, """
                   {"eventName":"pack_set_selected","surface":"card_show","deviceClass":"SecretDevice",
                    "metadata":{"setCode":"ABCDEFGHIJKLMNOPQRSTUVWXYZSECRET99"}}
                   """))
        {
            await AnalyticsRoutesHost.ReadValidationAsync(response);
        }

        var recorded = Assert.Single(host.Events(2040));
        Assert.Equal(
            ["acquisitionContext", "deviceClass", "elapsedMs", "eventName", "outcome", "route", "surface", "traceId", "valueIntent", "{OriginalFormat}"],
            recorded.Properties.Keys.Order(StringComparer.Ordinal));
        Assert.Equal("collection_card_created", recorded.Properties["eventName"]);
        Assert.Equal("catalog_show", recorded.Properties["surface"]);
        Assert.Equal("unknown", recorded.Properties["deviceClass"]);
        Assert.Equal("single_card", recorded.Properties["acquisitionContext"]);
        Assert.Equal("none", recorded.Properties["valueIntent"]);

        var rejected = Assert.Single(host.Events(2041));
        Assert.Equal(
            ["elapsedMs", "fieldKeys", "outcome", "reason", "route", "traceId", "{OriginalFormat}"],
            rejected.Properties.Keys.Order(StringComparer.Ordinal));
        Assert.Equal("setCode,surface", rejected.Properties["fieldKeys"]);

        host.AssertNotLogged(
            CardSecret,
            PrintSecret,
            "QuietNote",
            "SecretDevice",
            "SECRET99",
            "events.redaction@example.test");
        Assert.All(host.Events(2040).Concat(host.Events(2041)), entry =>
            Assert.DoesNotContain(userId.ToString("D"), entry.SearchableText, StringComparison.OrdinalIgnoreCase));
    }

    private static async Task<JsonElement> PostAndReadAsync(AnalyticsRoutesHost host, AccountBrowser browser, string body)
    {
        using var response = await AnalyticsRoutesHost.PostEventAsync(browser, body);
        await AnalyticsRoutesHost.AssertNoContentAsync(response);
        var row = Assert.Single(await StoredAsync(host));
        await host.ExecuteAsync("TRUNCATE public.product_events");
        return row;
    }

    private static async Task<JsonElement[]> StoredAsync(AnalyticsRoutesHost host)
    {
        using var rows = JsonDocument.Parse(await host.ScalarAsync<string>(StoredRowSql));
        return [.. rows.RootElement.EnumerateArray().Select(static row => row.Clone())];
    }

    private static void AssertMetadata(string expected, JsonElement row)
    {
        using var document = JsonDocument.Parse(expected);
        Assert.True(
            JsonElement.DeepEquals(document.RootElement, row.GetProperty("metadata")),
            $"metadata stored {row.GetProperty("metadata")}, expected {expected}");
    }

    /// <summary>
    /// A vector's stored metadata as JSON. The vectors spell an absent <c>catalog_print_id</c>
    /// as the text <c>"nil"</c>, which the route stores as JSON null.
    /// </summary>
    private static JsonElement ExpectedMetadata(JsonElement metadata)
    {
        var members = metadata.EnumerateObject().ToDictionary(
            static member => member.Name,
            static member => member.Name == "catalog_print_id" && member.Value.ValueKind == JsonValueKind.String && member.Value.GetString() == "nil"
                ? (JsonElement?)null
                : member.Value,
            StringComparer.Ordinal);
        return JsonSerializer.SerializeToElement(members);
    }

    /// <summary>A valid event padded by an unknown top-level member to exactly <paramref name="bytes"/> UTF-8 bytes.</summary>
    private static string Padded(int bytes)
    {
        const string Prefix = "{\"eventName\":\"pack_set_selected\",\"surface\":\"catalog_index\",\"padding\":\"";
        const string Suffix = "\"}";
        var body = Prefix + new string('x', bytes - Prefix.Length - Suffix.Length) + Suffix;
        Assert.Equal(bytes, Encoding.UTF8.GetByteCount(body));
        return body;
    }

    /// <summary>JSON content that declares no length, so the server sees it chunked.</summary>
    private sealed class UndeclaredLengthContent : HttpContent
    {
        private readonly byte[] _bytes;

        public UndeclaredLengthContent(byte[] bytes)
        {
            _bytes = bytes;
            Headers.ContentType = new MediaTypeHeaderValue(AnalyticsRoutesHost.Json);
        }

        protected override Task SerializeToStreamAsync(Stream stream, System.Net.TransportContext? context) =>
            stream.WriteAsync(_bytes).AsTask();

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }
}
