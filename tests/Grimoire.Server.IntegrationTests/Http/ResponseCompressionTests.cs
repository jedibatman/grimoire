using System.IO.Compression;
using System.Net;
using Grimoire.Server.Http;
using Grimoire.Server.IntegrationTests.Accounts;
using Grimoire.Server.IntegrationTests.Catalog;
using Grimoire.Server.IntegrationTests.Collection;
using Grimoire.Server.IntegrationTests.Decks.Http;
using Grimoire.Server.IntegrationTests.Playtesting.Http;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;

namespace Grimoire.Server.IntegrationTests.Http;

/// <summary>
/// The listed responses are compressed when the client asks (modern-dotnet-platform
/// <c>Listed Response Compression</c>): a hashed bundle and each large data read answer
/// Brotli for <c>br, gzip</c>, gzip for <c>gzip</c>, and the plain body with no
/// <c>Accept-Encoding</c>. Every case first checks a <c>200</c> with the expected media type,
/// so a host that answers a <c>503</c> problem cannot pass.
/// </summary>
public sealed class ResponseCompressionTests
{
    private const string Json = "application/json";
    private const string JavaScript = "text/javascript";
    private const string HashedBundle = "/app-assets/assets/index-Bx7Qa1c9.js";

    /// <summary>Sends one request: a raw client's or a signed-in browser's.</summary>
    private delegate Task<HttpResponseMessage> Send(HttpRequestMessage request, CancellationToken cancellationToken);

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("/app-assets/assets/index-Bx7Qa1c9.js", true)]
    [InlineData("/APP-API/DECKS/0b9f2f3c", true)]
    [InlineData("/app-api/collection/cards", true)]
    [InlineData("/app-api/catalog/mtg/cards", true)]
    [InlineData("/app-api/playtests/sessions/7", true)]
    [InlineData("/app-api/decksx", false)]
    [InlineData("/app-api/collection/owned-counts", false)]
    [InlineData("/app-api/catalog/mtg/prints/1", false)]
    [InlineData("/app-api/account/antiforgery", false)]
    [InlineData("/oauth/token", false)]
    [InlineData("/", false)]
    public void ListedPathsMatchByWholeSegmentIgnoringCase(string path, bool listed)
    {
        var context = new DefaultHttpContext();
        context.Request.Path = path;

        Assert.Equal(listed, ResponseCompressionPolicy.IsListed(context));
    }

    [Fact]
    public async Task HashedBundleIsCompressed()
    {
        var root = Directory.CreateTempSubdirectory("grimoire-response-compression-");
        try
        {
            var assets = Directory.CreateDirectory(Path.Combine(root.FullName, "app-assets", "assets"));
            await File.WriteAllTextAsync(
                Path.Combine(assets.FullName, "index-Bx7Qa1c9.js"),
                string.Concat(Enumerable.Repeat("console.log('response-compression-bundle');\n", 64)),
                Cancellation);

            // The platform database is unreachable, as in the SPA hosting tests: the bundle is
            // still served while the identity surface stays closed.
            using var factory = GrimoireWebApplicationFactory.Unreachable(configure: builder =>
            {
                builder.UseEnvironment(Environments.Development);
                builder.UseWebRoot(root.FullName);
            });
            using var client = factory.CreateRawClient();

            await AssertNegotiatedAsync(client.SendAsync, HashedBundle, JavaScript);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task CollectionListIsCompressed()
    {
        var services = new InMemoryCollectionServices();
        using var host = CollectionTransportTestHost.Create(reads: services, mutationService: services);
        services.Seed(CollectionTransportTestHost.SessionUserId, "Llanowar Elves", 4);
        services.Seed(CollectionTransportTestHost.SessionUserId, "Forest", 12);
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, Cancellation);

        await AssertNegotiatedAsync(browser.SendAsync, "/app-api/collection/cards", Json);
    }

    [Fact]
    public async Task DeckWorkspaceIsCompressed()
    {
        using var host = DeckTransportTestHost.Create();
        var seed = DeckRequests.Seed(host);
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client, Cancellation);

        await AssertNegotiatedAsync(browser.SendAsync, $"/app-api/decks/{seed.DeckId:D}", Json);
    }

    [Fact]
    public async Task CatalogSearchPageIsCompressed()
    {
        using var host = CatalogTransportTestHost.Create(
            signedIn: true,
            reads: new RecordingCatalogReadService { ReturnSamples = true });
        using var client = host.CreateClient();

        await AssertNegotiatedAsync(client.SendAsync, "/app-api/catalog/mtg/cards?q=elves", Json);
    }

    [Fact]
    public async Task PlaytestSessionViewIsCompressed()
    {
        using var host = PlaytestHttpTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client);
        var sessionId = PlaytestHttp.SessionId(await PlaytestHttp.StartAsync(browser));

        await AssertNegotiatedAsync(browser.SendAsync, PlaytestHttp.SessionPath(sessionId), Json);
    }

    /// <summary>
    /// Sends with <c>br, gzip</c>, then <c>gzip</c>, then no <c>Accept-Encoding</c>, and checks the
    /// coding of each answer and that each compressed body decodes to the plain bytes.
    /// </summary>
    private static async Task AssertNegotiatedAsync(Send send, string path, string mediaType)
    {
        var plain = await ReadAsync(send, path, null, mediaType, expectedCoding: null);
        Assert.NotEmpty(plain);

        var brotli = await ReadAsync(send, path, "br, gzip", mediaType, expectedCoding: "br");
        Assert.Equal(plain, await DecodeAsync(new BrotliStream(new MemoryStream(brotli), CompressionMode.Decompress)));

        var gzip = await ReadAsync(send, path, "gzip", mediaType, expectedCoding: "gzip");
        Assert.Equal(plain, await DecodeAsync(new GZipStream(new MemoryStream(gzip), CompressionMode.Decompress)));
    }

    private static async Task<byte[]> ReadAsync(
        Send send,
        string path,
        string? acceptEncoding,
        string mediaType,
        string? expectedCoding)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (acceptEncoding is not null)
        {
            request.Headers.TryAddWithoutValidation("Accept-Encoding", acceptEncoding);
        }

        using var response = await send(request, Cancellation);
        var body = await response.Content.ReadAsByteArrayAsync(Cancellation);
        Assert.True(
            response.StatusCode == HttpStatusCode.OK,
            $"Expected 200 for Accept-Encoding '{acceptEncoding}', got {(int)response.StatusCode}");
        Assert.Equal(mediaType, response.Content.Headers.ContentType?.MediaType);
        if (expectedCoding is null)
        {
            Assert.Empty(response.Content.Headers.ContentEncoding);
        }
        else
        {
            Assert.Equal(expectedCoding, Assert.Single(response.Content.Headers.ContentEncoding));
        }

        return body;
    }

    private static async Task<byte[]> DecodeAsync(Stream decoder)
    {
        await using (decoder)
        {
            using var decoded = new MemoryStream();
            await decoder.CopyToAsync(decoded, Cancellation);
            return decoded.ToArray();
        }
    }
}
