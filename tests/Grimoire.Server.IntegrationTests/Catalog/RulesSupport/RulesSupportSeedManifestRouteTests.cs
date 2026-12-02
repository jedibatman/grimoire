using System.Net;
using System.Text;
using System.Text.Json;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.DeckSupport;
using Grimoire.Server.Features.Catalog.Internal.Http;
using Grimoire.Server.Features.Catalog.Internal.RulesSupport;
using Grimoire.Server.Features.Catalog.Internal.Seed;
using Grimoire.Server.IntegrationTests.Catalog.Ingestion;
using Grimoire.Server.IntegrationTests.OpenApi;
using Grimoire.Server.IntegrationTests.Persistence;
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

    public void Dispose()
    {
        _seed.Dispose();
    }

    /// <summary>No file, an unreadable file, or the walk manifest under another parser version.</summary>
    private void WriteManifest(string reason)
    {
        var walk = File.ReadAllLines(PostgreSqlFixture.FixturePath("playtest", "walks", CatalogSupportManifestLoader.FileName));
        string[]? lines = reason switch
        {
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
}
