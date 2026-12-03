using System.Net;
using System.Text.Json;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Playtesting.Internal.Glossary;
using Grimoire.Server.Features.Playtesting.Internal.Persistence;
using Grimoire.Server.Http;
using Grimoire.Server.IntegrationTests.OpenApi;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.Extensions.DependencyInjection;
using static Grimoire.Server.IntegrationTests.Playtesting.Persistence.PlaytestingPersistenceTestSupport;

namespace Grimoire.Server.IntegrationTests.Playtesting.Glossary;

/// <summary>
/// The two glossary routes over the whole web host and a real database (add-mechanic-glossary
/// tasks 6.3): every rules state, the session boundary, the refused inputs, the one not-found
/// answer, the read-only statements, and the model cache. Editions are synthetic placeholders.
/// </summary>
[Collection(GlossaryPostgreSqlTestGroup.Name)]
public sealed class GlossaryRoutePostgreSqlTests(PostgreSqlFixture fixture)
{
    private const string List = GlossaryEndpoints.Prefix;
    private const string Detail = GlossaryEndpoints.Prefix + "/{id}";
    private const string Json = "application/json";
    private const string ProblemJson = "application/problem+json";
    private const string RuleTexts = "mtg_rule_texts";

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ListsEveryMechanicOfTheLatestEditionWithItsSupportAndCoverage()
    {
        await using var host = await GlossaryTestHost.CreateAsync(fixture, new ScriptedMechanicSupport());
        await host.IngestFileAsync();

        using var body = await host.GetOkAsync(List);
        AppOpenApiDocument.AssertConformsDeeply(List, 200, Json, body.RootElement);
        var root = body.RootElement;
        Assert.Equal(["brindlecast", "glimmerstride", "moonwake", "quillmark"], Ids(root));
        var meta = root.GetProperty("meta");
        Assert.Equal(4, meta.GetProperty("total_entries").GetInt32());
        AssertRules(meta, "available", GlossaryTestHost.RulesVersion, GlossaryTestHost.EffectiveDate, await ParserVersionAsync());
        Assert.Equal("available", meta.GetProperty("coverage").GetProperty("state").GetString());

        var glimmerstride = Mechanic(root, "glimmerstride");
        Assert.Equal("Glimmerstride", glimmerstride.GetProperty("name").GetString());
        Assert.Equal("keyword_ability", glimmerstride.GetProperty("kind").GetString());
        Assert.Equal("702.2", glimmerstride.GetProperty("rule_number").GetString());
        Assert.Equal("partial", glimmerstride.GetProperty("engine_status").GetString());
        Assert.Equal("catalog_only", glimmerstride.GetProperty("parser_recognition").GetString());
        Assert.Equal(["Glimmerstride"], Strings(glimmerstride.GetProperty("catalog_keywords")));
        Assert.Equal(JsonValueKind.Null, glimmerstride.GetProperty("match").ValueKind);

        var brindlecast = Mechanic(root, "brindlecast");
        Assert.Equal("keyword_action", brindlecast.GetProperty("kind").GetString());
        Assert.Equal("not_implemented", brindlecast.GetProperty("engine_status").GetString());
        Assert.Equal("implemented", Mechanic(root, "quillmark").GetProperty("engine_status").GetString());
        Assert.Equal("not_implemented", Mechanic(root, "moonwake").GetProperty("engine_status").GetString());

        // One coverage call over every mechanic of the model, in source order; each answer
        // lands on its own mechanic.
        var call = Assert.Single(host.Support!.CoverageCalls);
        Assert.Equal(["Brindlecast", "Glimmerstride", "Quillmark", "Moonwake"], call.Select(static set => Assert.Single(set)));
        Assert.Equal((0, 2), Coverage(brindlecast));
        Assert.Equal((1, 4), Coverage(glimmerstride));
        Assert.Equal((2, 6), Coverage(Mechanic(root, "quillmark")));
        Assert.Equal((3, 8), Coverage(Mechanic(root, "moonwake")));
        Assert.Empty(host.Support.CardCalls);
    }

    [Fact]
    public async Task SearchesNamesRuleNumbersAndRuleTextAndFiltersByKindAndEngineStatus()
    {
        await using var host = await GlossaryTestHost.CreateAsync(fixture, new ScriptedMechanicSupport());
        await host.IngestFileAsync();

        // A name match first, then a mechanic whose rule text names the query.
        using (var body = await host.GetOkAsync(List + "?q=%20QuillMark%20"))
        {
            Assert.Equal([("quillmark", "name"), ("moonwake", "rule_text")], Matches(body.RootElement));
            Assert.Equal(2, body.RootElement.GetProperty("meta").GetProperty("total_entries").GetInt32());
        }

        using (var body = await host.GetOkAsync(List + "?q=702.2b"))
        {
            Assert.Equal([("glimmerstride", "rule_number")], Matches(body.RootElement));
        }

        using (var body = await host.GetOkAsync(List + "?q=702"))
        {
            Assert.Equal(
                [("glimmerstride", "rule_number"), ("moonwake", "rule_number"), ("quillmark", "rule_number")],
                Matches(body.RootElement));
        }

        using (var body = await host.GetOkAsync(List + "?q=continuation"))
        {
            Assert.Equal([("glimmerstride", "rule_text")], Matches(body.RootElement));
        }

        using (var body = await host.GetOkAsync(List + "?q=absent-from-every-rule"))
        {
            Assert.Empty(Ids(body.RootElement));
            Assert.Equal(0, body.RootElement.GetProperty("meta").GetProperty("total_entries").GetInt32());
        }

        using (var body = await host.GetOkAsync(List + "?kind=keyword_action"))
        {
            Assert.Equal(["brindlecast"], Ids(body.RootElement));
        }

        using (var body = await host.GetOkAsync(List + "?engine_status=partial&kind=keyword_ability"))
        {
            Assert.Equal(["glimmerstride"], Ids(body.RootElement));
        }

        using (var body = await host.GetOkAsync(List + "?q=placeholder&engine_status=not_implemented"))
        {
            Assert.Equal([("brindlecast", "rule_text"), ("moonwake", "rule_text")], Matches(body.RootElement));
        }

        // A blank query and empty filter values are no filter; other keys are ignored.
        using (var body = await host.GetOkAsync(List + "?q=%20%20&kind=&engine_status=&page=2"))
        {
            Assert.Equal(["brindlecast", "glimmerstride", "moonwake", "quillmark"], Ids(body.RootElement));
            Assert.All(Data(body.RootElement), static mechanic => Assert.Equal(JsonValueKind.Null, mechanic.GetProperty("match").ValueKind));
        }

        // A query of exactly 100 code points, each two UTF-16 units, is accepted.
        using (var body = await host.GetOkAsync(List + "?q=" + Uri.EscapeDataString(" " + string.Concat(Enumerable.Repeat("\U0001F701", 100)) + " ")))
        {
            Assert.Empty(Ids(body.RootElement));
        }

        // Every response counted coverage over the whole model, never the filtered page.
        Assert.All(host.Support!.CoverageCalls, static call => Assert.Equal(4, call.Count));
    }

    [Fact]
    public async Task ReadsOneMechanicWithItsRulesCapabilitiesCoverageAndExampleCards()
    {
        await using var host = await GlossaryTestHost.CreateAsync(fixture, new ScriptedMechanicSupport());
        await host.IngestFileAsync();

        using var body = await host.GetOkAsync(List + "/glimmerstride");
        AppOpenApiDocument.AssertConformsDeeply(Detail, 200, Json, body.RootElement);
        var data = body.RootElement.GetProperty("data");
        Assert.Equal("glimmerstride", data.GetProperty("id").GetString());
        Assert.Equal("partial", data.GetProperty("engine_status").GetString());
        Assert.False(data.TryGetProperty("match", out _));

        var rules = data.GetProperty("rules").EnumerateArray().ToArray();
        Assert.Equal(["702.2", "702.2a", "702.2b"], rules.Select(static rule => rule.GetProperty("number").GetString()));
        Assert.Equal([0, 1, 1], rules.Select(static rule => rule.GetProperty("depth").GetInt32()));
        Assert.Equal("Glimmerstride", rules[0].GetProperty("text").GetString());
        Assert.Equal(
            "Placeholder text for a Glimmerstride subrule.\nPlaceholder continuation text for Glimmerstride.",
            rules[1].GetProperty("text").GetString());
        Assert.Equal(
            ["Example: Placeholder first example text for Glimmerstride.", "Example: Placeholder second example text for Glimmerstride."],
            Strings(rules[1].GetProperty("examples")));
        Assert.Empty(Strings(rules[2].GetProperty("examples")));

        Assert.Equal(
            [("cap.test-glimmer", true), ("cap.test-glimmer-second", false)],
            data.GetProperty("capabilities").EnumerateArray()
                .Select(static capability => (capability.GetProperty("id").GetString(), capability.GetProperty("present").GetBoolean())));

        // Coverage is asked for this mechanic's keyword set alone.
        Assert.Equal((0, 2), Coverage(data));
        Assert.Equal(["Glimmerstride"], Assert.Single(Assert.Single(host.Support!.CoverageCalls)));
        Assert.Equal("available", body.RootElement.GetProperty("meta").GetProperty("coverage").GetProperty("state").GetString());
        AssertRules(body.RootElement.GetProperty("meta"), "available", GlossaryTestHost.RulesVersion, GlossaryTestHost.EffectiveDate, await ParserVersionAsync());

        var (keywords, limit) = Assert.Single(host.Support.CardCalls);
        Assert.Equal(["Glimmerstride"], keywords);
        Assert.Equal(GlossaryReadService.ExampleCardLimit, limit);
        var examples = data.GetProperty("examples");
        Assert.Equal("available", examples.GetProperty("catalog_state").GetString());
        Assert.Equal(30, examples.GetProperty("total").GetInt32());
        var cards = examples.GetProperty("cards").EnumerateArray().ToArray();
        Assert.Equal(2, cards.Length);
        Assert.Equal("00000000-0000-4000-8000-000000000001", cards[0].GetProperty("id").GetString());
        Assert.Equal("Placeholder Card One", cards[0].GetProperty("name").GetString());
        Assert.Equal("Creature", cards[0].GetProperty("type_line").GetString());
        Assert.Equal("{1}{W}", cards[0].GetProperty("mana_cost").GetString());
        Assert.Equal(JsonValueKind.Null, cards[0].GetProperty("thumbnail_uri").ValueKind);
        Assert.Equal("https://cards.example.test/two.jpg", cards[1].GetProperty("thumbnail_uri").GetString());
    }

    [Fact]
    public async Task ReportsTheCatalogStateInTheBodyWhileTheCatalogIsNotReady()
    {
        // The production contract over a database with no catalog import.
        await using var host = await GlossaryTestHost.CreateAsync(fixture);
        await host.IngestFileAsync();
        var catalog = (await host.Factory.Services.GetRequiredService<ICatalogReadiness>().GetAsync(Cancellation)).State;
        Assert.Equal(CatalogState.NotReady, catalog);

        using (var body = await host.GetOkAsync(List))
        {
            AppOpenApiDocument.AssertConformsDeeply(List, 200, Json, body.RootElement);
            Assert.Equal(["brindlecast", "glimmerstride", "moonwake", "quillmark"], Ids(body.RootElement));
            Assert.Equal("available", body.RootElement.GetProperty("meta").GetProperty("rules").GetProperty("state").GetString());
            Assert.Equal("unavailable", body.RootElement.GetProperty("meta").GetProperty("coverage").GetProperty("state").GetString());
            Assert.All(Data(body.RootElement), static mechanic => Assert.Equal(JsonValueKind.Null, mechanic.GetProperty("coverage").ValueKind));
        }

        using (var body = await host.GetOkAsync(List + "/glimmerstride"))
        {
            AppOpenApiDocument.AssertConformsDeeply(Detail, 200, Json, body.RootElement);
            var data = body.RootElement.GetProperty("data");
            Assert.Equal(JsonValueKind.Null, data.GetProperty("coverage").ValueKind);
            Assert.Equal("unavailable", body.RootElement.GetProperty("meta").GetProperty("coverage").GetProperty("state").GetString());
            var examples = data.GetProperty("examples");
            Assert.Equal(TokenOf(GlossaryRepresentations.Token(catalog)), examples.GetProperty("catalog_state").GetString());
            Assert.Equal(JsonValueKind.Null, examples.GetProperty("total").ValueKind);
            Assert.Empty(examples.GetProperty("cards").EnumerateArray());
            Assert.Equal(3, data.GetProperty("rules").GetArrayLength());
        }
    }

    /// <summary>
    /// A detail starts its coverage read and its example-cards read together
    /// (speed-up-mechanic-glossary design Decision 3): coverage holds until the cards read has
    /// started, which a detail that read them one after the other would never reach.
    /// </summary>
    [Fact]
    public async Task ADetailReadsCoverageAndExampleCardsAtTheSameTime()
    {
        var support = new ScriptedMechanicSupport();
        support.BeforeCoverage = async () =>
        {
            var deadline = DateTime.UtcNow.AddSeconds(10);
            while (support.CardCalls.IsEmpty)
            {
                Assert.True(DateTime.UtcNow < deadline, "The example-cards read did not start while coverage was read.");
                await Task.Delay(10, Cancellation);
            }
        };
        await using var host = await GlossaryTestHost.CreateAsync(fixture, support);
        await host.IngestFileAsync();

        using var body = await host.GetOkAsync(List + "/glimmerstride");

        Assert.Single(support.CoverageCalls);
        Assert.Single(support.CardCalls);
        Assert.Equal(2, body.RootElement.GetProperty("data").GetProperty("examples").GetProperty("cards").GetArrayLength());
    }

    /// <summary>When either of the detail's two catalog reads fails, both were made and observed, and the request fails as before.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ADetailWhoseCoverageOrExampleReadFailsMakesBothReadsAndFails(bool coverageFails)
    {
        var support = new ScriptedMechanicSupport();
        if (coverageFails)
        {
            support.CoverageFailure = new InvalidOperationException("injected coverage failure");
        }
        else
        {
            support.CardsFailure = new InvalidOperationException("injected example-cards failure");
        }

        await using var host = await GlossaryTestHost.CreateAsync(fixture, support);
        await host.IngestFileAsync();

        var (status, body) = await host.GetAsync(List + "/glimmerstride");
        body.Dispose();

        Assert.Equal(HttpStatusCode.InternalServerError, status);
        Assert.Single(support.CoverageCalls);
        Assert.Single(support.CardCalls);
    }

    [Fact]
    public async Task KeepsEngineStatusFromCapabilityPresenceWhileCoverageIsUnavailable()
    {
        var support = new ScriptedMechanicSupport
        {
            Coverage = static _ => new CatalogKeywordCoverageResult.Unavailable("snapshot_failed"),
        };
        await using var host = await GlossaryTestHost.CreateAsync(fixture, support);
        await host.IngestFileAsync();

        using (var body = await host.GetOkAsync(List))
        {
            AppOpenApiDocument.AssertConformsDeeply(List, 200, Json, body.RootElement);
            var root = body.RootElement;
            Assert.Equal(["brindlecast", "glimmerstride", "moonwake", "quillmark"], Ids(root));
            Assert.Equal("available", root.GetProperty("meta").GetProperty("rules").GetProperty("state").GetString());
            Assert.Equal("unavailable", root.GetProperty("meta").GetProperty("coverage").GetProperty("state").GetString());
            Assert.All(Data(root), static mechanic => Assert.Equal(JsonValueKind.Null, mechanic.GetProperty("coverage").ValueKind));

            // Engine status still comes from capability presence, as with coverage available.
            Assert.Equal("partial", Mechanic(root, "glimmerstride").GetProperty("engine_status").GetString());
            Assert.Equal("implemented", Mechanic(root, "quillmark").GetProperty("engine_status").GetString());
            Assert.Equal("not_implemented", Mechanic(root, "brindlecast").GetProperty("engine_status").GetString());
            Assert.Equal("not_implemented", Mechanic(root, "moonwake").GetProperty("engine_status").GetString());
        }

        using (var body = await host.GetOkAsync(List + "/glimmerstride"))
        {
            AppOpenApiDocument.AssertConformsDeeply(Detail, 200, Json, body.RootElement);
            var data = body.RootElement.GetProperty("data");
            Assert.Equal(JsonValueKind.Null, data.GetProperty("coverage").ValueKind);
            Assert.Equal("partial", data.GetProperty("engine_status").GetString());
            Assert.Equal("unavailable", body.RootElement.GetProperty("meta").GetProperty("coverage").GetProperty("state").GetString());
            Assert.Equal(3, data.GetProperty("rules").GetArrayLength());
        }
    }

    [Fact]
    public async Task AnswersNoRulesetWithAnEmptyListAndTheNotFoundForAnyIdentifier()
    {
        await using var host = await GlossaryTestHost.CreateAsync(fixture, new ScriptedMechanicSupport());

        using (var body = await host.GetOkAsync(List + "?q=glimmer"))
        {
            AppOpenApiDocument.AssertConformsDeeply(List, 200, Json, body.RootElement);
            Assert.Empty(Ids(body.RootElement));
            Assert.Equal(0, body.RootElement.GetProperty("meta").GetProperty("total_entries").GetInt32());
            AssertRules(body.RootElement.GetProperty("meta"), "no_ruleset", null, null, null);
            Assert.Equal("unavailable", body.RootElement.GetProperty("meta").GetProperty("coverage").GetProperty("state").GetString());
        }

        await AssertNotFoundAsync(host, "glimmerstride", "no_ruleset");
        Assert.Empty(host.Support!.CoverageCalls);
        Assert.Empty(host.Support.CardCalls);
    }

    [Fact]
    public async Task AnswersNoTextAfterAUrlIngestUntilALocalFileStoresTheText()
    {
        await using var host = await GlossaryTestHost.CreateAsync(fixture, new ScriptedMechanicSupport());
        await host.IngestUrlAsync();
        Assert.Equal(0, await fixture.ScalarAdminAsync<long>("SELECT count(*) FROM public.mtg_rule_texts", Cancellation));

        using (var body = await host.GetOkAsync(List))
        {
            Assert.Empty(Ids(body.RootElement));
            AssertRules(body.RootElement.GetProperty("meta"), "no_text", GlossaryTestHost.RulesVersion, GlossaryTestHost.EffectiveDate, await ParserVersionAsync());
            Assert.Equal("unavailable", body.RootElement.GetProperty("meta").GetProperty("coverage").GetProperty("state").GetString());
        }

        await AssertNotFoundAsync(host, "glimmerstride", "no_text");

        await host.IngestFileAsync();
        using (var body = await host.GetOkAsync(List))
        {
            Assert.Equal(["brindlecast", "glimmerstride", "moonwake", "quillmark"], Ids(body.RootElement));
            Assert.Equal("available", body.RootElement.GetProperty("meta").GetProperty("rules").GetProperty("state").GetString());
        }
    }

    [Fact]
    public async Task AnswersNoTextForAStructuralRulesetThatPredatesRuleText()
    {
        await using var host = await GlossaryTestHost.CreateAsync(fixture, new ScriptedMechanicSupport());
        await InsertRulesetRowsAsync(fixture, Cancellation);

        using var body = await host.GetOkAsync(List);
        Assert.Empty(Ids(body.RootElement));
        AssertRules(body.RootElement.GetProperty("meta"), "no_text", "rules-latest", "2026-11-14", "structural-v1");
        await AssertNotFoundAsync(host, "glimmerstride", "no_text");
    }

    [Fact]
    public async Task AnswersUnavailableWithoutReadingRuleTextWhileEitherShapeIsUnavailable()
    {
        await using var host = await GlossaryTestHost.CreateAsync(fixture, new ScriptedMechanicSupport());
        await host.IngestFileAsync();
        (string Shape, string? Version, string Restore)[] cases =
        [
            (RulesTextShape.ShapeName, null, RulesTextShape.ManifestVersion),
            (RulesTextShape.ShapeName, "v0-placeholder", RulesTextShape.ManifestVersion),
            (RulesShape.ShapeName, null, RulesShape.ManifestVersion),
            (RulesShape.ShapeName, "v0-placeholder", RulesShape.ManifestVersion),
        ];

        foreach (var (shape, version, restore) in cases)
        {
            await SetShapeRowAsync(fixture, shape, version, Cancellation);
            host.Statements.Clear();

            using (var body = await host.GetOkAsync(List))
            {
                AppOpenApiDocument.AssertConformsDeeply(List, 200, Json, body.RootElement);
                Assert.Empty(Ids(body.RootElement));
                AssertRules(body.RootElement.GetProperty("meta"), "unavailable", null, null, null);
                Assert.Equal("unavailable", body.RootElement.GetProperty("meta").GetProperty("coverage").GetProperty("state").GetString());
            }

            await AssertNotFoundAsync(host, "glimmerstride", "unavailable");
            Assert.Empty(host.Statements.Naming(RuleTexts));
            Assert.Empty(host.Statements.Naming("mtg_rulesets"));
            Assert.Empty(host.Statements.Naming("mtg_rule_entries"));

            await SetShapeRowAsync(fixture, shape, restore, Cancellation);
            using var restored = await host.GetOkAsync(List);
            Assert.Equal(4, Ids(restored.RootElement).Count);
        }
    }

    [Fact]
    public async Task AnswersOneNotFoundForUnknownAndMalformedIdentifiers()
    {
        await using var host = await GlossaryTestHost.CreateAsync(fixture, new ScriptedMechanicSupport());
        await host.IngestFileAsync();

        foreach (var id in new[]
                 {
                     "flying", "Glimmerstride", "GLIMMERSTRIDE", "glimmerstride-", "glimmer%20stride", "702.2", "702-2",
                     "%27%3B%20select%201%3B--", "%E2%9C%A8", new string('x', 300),
                 })
        {
            await AssertNotFoundAsync(host, id, "available");
        }

        Assert.Empty(host.Support!.CardCalls);
    }

    [Fact]
    public async Task RefusesEachInvalidListInputBeforeAnyRulesRead()
    {
        await using var host = await GlossaryTestHost.CreateAsync(fixture, new ScriptedMechanicSupport());
        await host.IngestFileAsync();
        var tooLong = string.Concat(Enumerable.Repeat("\U0001F701", 101));
        (string Query, string Key, string Message)[] cases =
        [
            ("?q=" + new string('a', 101), GlossaryEndpoints.QueryKey, GlossaryFailureText.QueryTooLong),
            ("?q=" + Uri.EscapeDataString(tooLong), GlossaryEndpoints.QueryKey, GlossaryFailureText.QueryTooLong),
            ("?q=a&q=b", GlossaryEndpoints.QueryKey, GlossaryFailureText.QueryTooLong),
            ("?kind=flying", GlossaryEndpoints.KindKey, GlossaryFailureText.InvalidKind),
            ("?kind=Keyword_Ability", GlossaryEndpoints.KindKey, GlossaryFailureText.InvalidKind),
            ("?kind=keyword_ability&kind=keyword_action", GlossaryEndpoints.KindKey, GlossaryFailureText.InvalidKind),
            ("?engine_status=done", GlossaryEndpoints.EngineStatusKey, GlossaryFailureText.InvalidEngineStatus),
            ("?engine_status=Partial", GlossaryEndpoints.EngineStatusKey, GlossaryFailureText.InvalidEngineStatus),
            ("?engine_status=partial&engine_status=", GlossaryEndpoints.EngineStatusKey, GlossaryFailureText.InvalidEngineStatus),
        ];

        foreach (var (query, key, message) in cases)
        {
            host.Statements.Clear();
            var (status, body) = await host.GetAsync(List + query);
            using (body)
            {
                Assert.True(status == HttpStatusCode.BadRequest, $"{query} answered {(int)status}");
                AppOpenApiDocument.AssertConformsToResponse(List, 400, ProblemJson, body.RootElement);
                Assert.Equal(ProblemTypes.Validation, body.RootElement.GetProperty("type").GetString());
                Assert.Equal(GlossaryFailureText.InvalidRequestTitle, body.RootElement.GetProperty("title").GetString());
                var errors = body.RootElement.GetProperty("errors");
                Assert.Equal([key], errors.EnumerateObject().Select(static member => member.Name));
                Assert.Equal([message], Strings(errors.GetProperty(key)));
                Assert.Empty(host.Statements.Naming("mtg_"));
            }
        }

        Assert.Empty(host.Support!.CoverageCalls);
    }

    [Fact]
    public async Task RefusesARequestWithoutASessionEvenWithABearerToken()
    {
        await using var host = await GlossaryTestHost.CreateAsync(fixture, new ScriptedMechanicSupport());
        await host.IngestFileAsync();
        host.Statements.Clear();

        foreach (var path in new[] { List, List + "/glimmerstride" })
        {
            var (status, body, contentType) = await host.GetWithBearerAsync(path);
            using (body)
            {
                Assert.Equal(HttpStatusCode.Unauthorized, status);
                Assert.Equal(ProblemJson, contentType);
                Assert.Equal(ProblemTypes.Unauthenticated, body.RootElement.GetProperty("type").GetString());
            }

            using var anonymous = await host.Client.GetAsync(path, Cancellation);
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        }

        Assert.Empty(host.Statements.Naming("mtg_"));
        Assert.Empty(host.Support!.CoverageCalls);
        Assert.Empty(host.Support.CardCalls);
    }

    [Fact]
    public async Task SendsOnlyReadStatementsAndChangesNoRow()
    {
        await using var host = await GlossaryTestHost.CreateAsync(fixture, new ScriptedMechanicSupport());
        await host.IngestFileAsync();
        var rules = await RulesRowDigestAsync(fixture, Cancellation);
        var texts = await RuleTextRowDigestAsync(fixture, Cancellation);
        var catalog = await fixture.CaptureCatalogRowDigestAsync(Cancellation);
        host.Statements.Clear();

        (await host.GetOkAsync(List)).Dispose();
        (await host.GetOkAsync(List + "?q=quillmark&kind=keyword_ability")).Dispose();
        (await host.GetOkAsync(List + "/moonwake")).Dispose();
        (await host.GetAsync(List + "/flying")).Body.Dispose();
        (await host.GetAsync(List + "?kind=flying")).Body.Dispose();

        host.Statements.AssertOnlyReads();
        Assert.Contains(host.Statements.All, static statement =>
            statement.Context == nameof(PlaytestingDbContext) && statement.Sql.Trim() == "SET TRANSACTION READ ONLY");
        Assert.NotEmpty(host.Statements.Naming(RuleTexts));
        Assert.Equal(rules, await RulesRowDigestAsync(fixture, Cancellation));
        Assert.Equal(texts, await RuleTextRowDigestAsync(fixture, Cancellation));
        Assert.Equal(catalog, await fixture.CaptureCatalogRowDigestAsync(Cancellation));
    }

    [Fact]
    public async Task BuildsTheModelOncePerRulesetAndRebuildsItForANewerOne()
    {
        await using var host = await GlossaryTestHost.CreateAsync(fixture, new ScriptedMechanicSupport());
        await host.IngestFileAsync();
        host.Statements.Clear();

        (await host.GetOkAsync(List)).Dispose();
        (await host.GetOkAsync(List + "/glimmerstride")).Dispose();
        (await host.GetOkAsync(List + "?q=moon")).Dispose();
        Assert.Single(TextRowReads(host));

        // A newer edition replaces the cached model on the next request.
        await host.IngestFileAsync(GlossaryTestHost.Edition.Replace(
            "702.4b Placeholder text for the last subrule of this edition.",
            "702.4b Placeholder text for a second Moonwake subrule.\n\n702.5. Lanternfall\n\n702.5a Placeholder text for the last subrule of this edition.",
            StringComparison.Ordinal),
            rulesVersion: "synthetic-glossary-2026-11-20");
        host.Statements.Clear();
        using (var body = await host.GetOkAsync(List))
        {
            Assert.Equal(["brindlecast", "glimmerstride", "lanternfall", "moonwake", "quillmark"], Ids(body.RootElement));
            Assert.Equal("synthetic-glossary-2026-11-20", body.RootElement.GetProperty("meta").GetProperty("rules").GetProperty("rules_version").GetString());
        }

        (await host.GetOkAsync(List + "/lanternfall")).Dispose();
        Assert.Single(TextRowReads(host));
    }

    private static IReadOnlyList<string> TextRowReads(GlossaryTestHost host) =>
        [.. host.Statements.Naming(RuleTexts).Where(static sql => sql.Contains("body", StringComparison.Ordinal))];

    private static async Task AssertNotFoundAsync(GlossaryTestHost host, string id, string rulesState)
    {
        var (status, body) = await host.GetAsync(List + "/" + id);
        using (body)
        {
            Assert.True(status == HttpStatusCode.NotFound, $"{id} answered {(int)status}: {body.RootElement}");
            AppOpenApiDocument.AssertConformsDeeply(Detail, 404, ProblemJson, body.RootElement);
            Assert.Equal(GlossaryProblemTypes.MechanicNotFound, body.RootElement.GetProperty("type").GetString());
            Assert.Equal(GlossaryFailureText.MechanicNotFoundTitle, body.RootElement.GetProperty("title").GetString());
            Assert.Equal(rulesState, body.RootElement.GetProperty(GlossaryProblemTypes.RulesStateMember).GetString());
            Assert.DoesNotContain(Uri.UnescapeDataString(id), body.RootElement.GetRawText(), StringComparison.Ordinal);
        }
    }

    private Task<string> ParserVersionAsync() =>
        fixture.ScalarAdminAsync<string>(
            "SELECT parser_version FROM public.mtg_rulesets ORDER BY ingested_at DESC LIMIT 1",
            Cancellation);

    private static void AssertRules(JsonElement meta, string state, string? version, string? effectiveDate, string? parserVersion)
    {
        var rules = meta.GetProperty("rules");
        Assert.Equal(state, rules.GetProperty("state").GetString());
        Assert.Equal(version, rules.GetProperty("rules_version").GetString());
        Assert.Equal(effectiveDate, rules.GetProperty("effective_date").GetString());
        Assert.Equal(parserVersion, rules.GetProperty("parser_version").GetString());
    }

    private static JsonElement.ArrayEnumerator Data(JsonElement root) => root.GetProperty("data").EnumerateArray();

    private static List<string?> Ids(JsonElement root) => [.. Data(root).Select(static mechanic => mechanic.GetProperty("id").GetString())];

    private static List<(string?, string?)> Matches(JsonElement root) =>
        [.. Data(root).Select(static mechanic => (mechanic.GetProperty("id").GetString(), mechanic.GetProperty("match").GetString()))];

    private static JsonElement Mechanic(JsonElement root, string id) =>
        Assert.Single(Data(root), mechanic => mechanic.GetProperty("id").GetString() == id);

    private static (int, int) Coverage(JsonElement mechanic)
    {
        var coverage = mechanic.GetProperty("coverage");
        return (coverage.GetProperty("covered").GetInt32(), coverage.GetProperty("total").GetInt32());
    }

    private static List<string?> Strings(JsonElement array) => [.. array.EnumerateArray().Select(static item => item.GetString())];

    private static string TokenOf<TToken>(TToken token) => JsonSerializer.Deserialize<string>(JsonSerializer.Serialize(token))!;
}
