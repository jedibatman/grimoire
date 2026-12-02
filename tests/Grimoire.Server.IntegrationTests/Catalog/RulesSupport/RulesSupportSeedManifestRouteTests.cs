using System.Net;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.DeckSupport;
using Grimoire.Server.Features.Catalog.Internal.Http;
using Grimoire.Server.Features.Catalog.Internal.RulesSupport;
using Grimoire.Server.Features.Catalog.Internal.Seed;
using Grimoire.Server.Features.Decks.Contracts;
using Grimoire.Server.Features.Playtesting.Internal.Adapter;
using Grimoire.Server.IntegrationTests.Catalog.Ingestion;
using Grimoire.Server.IntegrationTests.OpenApi;
using Grimoire.Server.IntegrationTests.Persistence;
using Grimoire.Server.IntegrationTests.Playtesting.Adapter;
using Microsoft.Extensions.DependencyInjection;
using static Grimoire.Server.IntegrationTests.Catalog.RulesSupport.RulesSupportRoutes;

namespace Grimoire.Server.IntegrationTests.Catalog.RulesSupport;

/// <summary>
/// Each manifest reason through a misconfigured seed directory (report-engine-coverage design
/// Decision 11): the host keeps the real <c>Catalog</c> loader, which reads
/// <c>Catalog:SeedDirectory</c>'s manifest as it starts, and every rules support read answers the
/// reason on both transports while the other catalog reads still answer.
/// </summary>
public sealed class RulesSupportSeedManifestRouteTests : IDisposable
{
    private static readonly Guid CardId = Guid.Parse("d1000000-0000-4000-8000-000000000001");

    private readonly ScratchDirectory _seed = new();

    public static TheoryData<string, CatalogSupportManifestAvailability> Reasons() => new()
    {
        { "manifest_missing", CatalogSupportManifestAvailability.ManifestMissing },
        { "manifest_malformed", CatalogSupportManifestAvailability.ManifestMalformed },
        { "manifest_version_mismatch", CatalogSupportManifestAvailability.ManifestVersionMismatch },
    };

    [Theory]
    [MemberData(nameof(Reasons))]
    public async Task EveryRouteAnswersTheSeedManifestsReason(string reason, CatalogSupportManifestAvailability availability)
    {
        WriteManifest(reason);
        var cards = new FakeRulesSupportCardReads();
        var source = new FixedRulesSupportCardSource();
        using var host = CatalogTransportTestHost.Create(
            signedIn: true,
            settings: new Dictionary<string, string?> { ["Catalog:SeedDirectory"] = _seed.Root },
            readsSeedSupportManifest: true,
            configureServices: services =>
            {
                services.AddSingleton<IRulesSupportCardReads>(cards);
                services.AddSingleton<IRulesSupportCardSource>(source);
            });
        using var client = host.CreateClient();

        var manifest = host.Factory.Services.GetRequiredService<ICatalogSupportManifest>();
        Assert.IsType<CatalogSupportManifestLoader>(manifest);
        Assert.Equal(availability, manifest.Availability);

        foreach (var (template, suffix) in ReadOperations(CardId))
        {
            using var browser = await client.GetAsync(Browser + suffix, TestContext.Current.CancellationToken);
            using var problem = await ReadProblemAsync(browser);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, browser.StatusCode);
            Assert.Equal(CatalogProblemTypes.RulesSupportUnavailable, problem.RootElement.GetProperty("type").GetString());
            Assert.Equal(reason, problem.RootElement.GetProperty("reason").GetString());
            AppOpenApiDocument.AssertConformsDeeply(Browser + template, 503, ProblemJson, problem.RootElement);

            using var bearer = await SendBearerAsync(client, Public + suffix);
            using var envelope = await ReadEnvelopeAsync(bearer);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, bearer.StatusCode);
            Assert.Equal(
                JsonSerializer.Serialize(new { errors = new { detail = CatalogFailureText.RulesSupportUnavailableDetail, reason } }),
                envelope.RootElement.GetRawText());
            PublicOpenApiDocument.AssertConformsDeeply(Public + template, 503, Json, envelope.RootElement);
        }

        using var search = await client.GetAsync("/app-api/catalog/mtg/cards", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, search.StatusCode);
        Assert.Equal((0, 0, 0), (cards.Calls, source.Observations, source.Reads));
    }

    /// <summary>
    /// catalog-management "One loader serves every feature": in one process the card route, the
    /// format snapshot, and a playtest table's capability bundle all hold the one loader
    /// <c>Catalog</c> registers, and that loader reads the seed manifest file once.
    /// </summary>
    [Fact]
    public async Task OneLoaderServesTheRoutesAndAPlaytestBundleAndReadsTheFileOnce()
    {
        WriteManifest("available");
        var card = RulesSupportCards.Card(CardId, "Lightning Bolt", "Instant", "{R}", "Lightning Bolt deals 3 damage to any target.", "commander");
        using var host = CatalogTransportTestHost.Create(
            signedIn: true,
            settings: new Dictionary<string, string?> { ["Catalog:SeedDirectory"] = _seed.Root },
            readsSeedSupportManifest: true,
            configureServices: services =>
            {
                services.AddSingleton<IRulesSupportCardReads>(new FakeRulesSupportCardReads([card]));
                services.AddSingleton<IRulesSupportCardSource>(new FixedRulesSupportCardSource([card]));
            });
        using var client = host.CreateClient();
        var services = host.Factory.Services;

        using var cardRead = await client.GetAsync(Browser + Card(CardId), TestContext.Current.CancellationToken);
        using var formatsRead = await client.GetAsync(Browser + FormatsTemplate, TestContext.Current.CancellationToken);
        var adapter = services.GetRequiredService<IPlaytestAdapter>();
        var table = adapter.Build(PlaytestTableFixture.Input());

        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.OK), (cardRead.StatusCode, formatsRead.StatusCode));
        var loader = Assert.IsType<CatalogSupportManifestLoader>(services.GetRequiredService<ICatalogSupportManifest>());
        Assert.Equal(CatalogSupportManifestAvailability.Available, loader.Availability);
        var capabilitySupport = services.GetRequiredService<ICardCapabilitySupport>();
        Assert.Same(capabilitySupport, Held<ICardCapabilitySupport>(adapter));
        Assert.Same(loader, Held<ICatalogSupportManifest>(capabilitySupport));
        Assert.Same(loader, Held<ICatalogSupportManifest>(services.GetRequiredService<CardRulesSupportReader>()));
        Assert.Same(loader, Held<ICatalogSupportManifest>(services.GetRequiredService<RulesSupportSnapshots>()));
        Assert.Same(loader, Held<ICatalogSupportManifest>(services.GetRequiredService<RulesSupportReadService>()));
        Assert.NotNull(table.Bundle.Capabilities);
        Assert.NotEmpty(table.Bundle.Capabilities.CardsByOracleId);
        Assert.Equal(1, loader.ReadCount);
    }

    public void Dispose()
    {
        _seed.Dispose();
    }

    /// <summary>The walk manifest, no file, an unreadable file, or the walk manifest under another parser version.</summary>
    private void WriteManifest(string reason)
    {
        var walk = File.ReadAllLines(PostgreSqlFixture.FixturePath("playtest", "walks", CatalogSupportManifestLoader.FileName));
        string[]? lines = reason switch
        {
            "available" => walk,
            "manifest_missing" => null,
            "manifest_malformed" => ["not a manifest"],
            "manifest_version_mismatch" =>
            [
                walk[0].Replace("\"parserVersion\":\"", "\"parserVersion\":\"older-", StringComparison.Ordinal),
                .. walk.Skip(1),
            ],
            _ => throw new ArgumentOutOfRangeException(nameof(reason)),
        };
        Assert.Contains("\"parserVersion\":\"", walk[0], StringComparison.Ordinal);
        if (lines is not null)
        {
            _seed.Write(CatalogSupportManifestLoader.FileName, Encoding.UTF8.GetBytes(string.Join('\n', lines) + "\n"));
        }
    }

    /// <summary>The one instance field of type <typeparamref name="T"/> that <paramref name="owner"/> holds.</summary>
    private static T Held<T>(object owner)
        where T : class
    {
        var field = Assert.Single(
            owner.GetType().GetFields(BindingFlags.Instance | BindingFlags.NonPublic),
            static candidate => candidate.FieldType == typeof(T));
        return Assert.IsAssignableFrom<T>(field.GetValue(owner));
    }
}
