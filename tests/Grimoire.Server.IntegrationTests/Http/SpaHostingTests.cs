using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Hosting;

namespace Grimoire.Server.IntegrationTests.Http;

/// <summary>
/// Exercises same-origin release hosting through the real composition root against a
/// temporary web root laid out the way <c>src/frontend/scripts/release.mjs</c> stages a Vite
/// build. The content root stays the project default: minimal hosting rejects a content-root
/// change from the test factory.
/// </summary>
public sealed class SpaHostingTests : IDisposable
{
    private const string ShellMarker = "spa-hosting-shell-7d1f42";
    private const string AssetMarker = "fingerprinted-asset-5a90bc";
    private const string PathSecret = "path-secret-e4c18b";
    private const string FingerprintedAsset = "/app-assets/assets/index-Bx7Qa1c9.js";
    private const string PublicAsset = "/app-assets/favicon.svg";
    private const string Immutable = "public, max-age=31536000, immutable";
    private const string Revalidate = "no-cache";
    private const string ProblemJson = "application/problem+json";

    private readonly TemporaryContentRoot root = new(ShellMarker, AssetMarker);
    private readonly TargetWebApplicationFactory factory;

    public SpaHostingTests()
    {
        // The platform database is unreachable: web starts not-ready and keeps the
        // identity surface closed, while the shell and assets are still served.
        factory = TargetWebApplicationFactory.Unreachable(configure: builder =>
        {
            builder.UseEnvironment(Environments.Development);
            builder.UseWebRoot(root.WebRoot);
        });
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/index.html")]
    [InlineData("/catalog")]
    [InlineData("/catalog?q=alpha&page=2")]
    [InlineData("/catalog/cards/20000000-0000-0000-0000-000000000001")]
    [InlineData("/not/a/client/route")]
    public async Task ShellIsServedWithRevalidationForDefaultFileAndFallback(string path)
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(path, TestContext.Current.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
        Assert.Contains(ShellMarker, body, StringComparison.Ordinal);
        Assert.Equal(Revalidate, response.Headers.CacheControl?.ToString());
        Assert.NotNull(response.Headers.ETag);
    }

    [Fact]
    public async Task FingerprintedAssetIsImmutable()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(
            FingerprintedAsset,
            TestContext.Current.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/javascript", response.Content.Headers.ContentType?.MediaType);
        Assert.Contains(AssetMarker, body, StringComparison.Ordinal);
        Assert.Equal(Immutable, response.Headers.CacheControl?.ToString());
    }

    [Fact]
    public async Task AllLowerCaseHashIsStillImmutable()
    {
        // Release staging admits only manifest-emitted files to assets/, so a hash made only of
        // lower-case letters is still a hash and must not lose long-lived caching.
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(
            "/app-assets/assets/icon-abcdefgh.svg",
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(Immutable, response.Headers.CacheControl?.ToString());
    }

    [Theory]
    [InlineData(PublicAsset)]
    // A public/assets file keeps its own name, so sharing the hashed folder is not enough.
    [InlineData("/app-assets/assets/logo.svg")]
    // Vite emits hashed files flat; a hash-shaped name in a subfolder is not one of them.
    [InlineData("/app-assets/assets/nested/sprite-Qz81mXc2.svg")]
    public async Task UnhashedAssetRevalidates(string path)
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(path, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("image/svg+xml", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(Revalidate, response.Headers.CacheControl?.ToString());
    }

    [Theory]
    [InlineData("/app-assets/assets/index-" + PathSecret + ".js")]
    [InlineData("/app-assets/assets/" + PathSecret)]
    [InlineData("/app-assets/" + PathSecret)]
    [InlineData("/app-assets")]
    [InlineData("/APP-ASSETS/assets/" + PathSecret + ".css")]
    public async Task MissingAssetIsNotFoundAndNeverTheShell(string path)
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(path, TestContext.Current.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(ProblemJson, response.Content.Headers.ContentType?.MediaType);
        Assert.DoesNotContain(ShellMarker, body, StringComparison.Ordinal);
        Assert.NotEqual(Immutable, response.Headers.CacheControl?.ToString());
        AssertRedactedNotFoundProblem(body, "urn:grimoire:problem:request");
    }

    [Theory]
    [InlineData("/app-api/" + PathSecret, "urn:grimoire:problem:target-api")]
    [InlineData("/app-api/nope?token=" + PathSecret, "urn:grimoire:problem:target-api")]
    [InlineData("/app-api/" + PathSecret + ".js", "urn:grimoire:problem:target-api")]
    [InlineData("/health/" + PathSecret, "urn:grimoire:problem:health")]
    [InlineData("/health/nope.html", "urn:grimoire:problem:health")]
    public async Task UnknownApiAndHealthRoutesAreRedactedProblemsNotTheShell(
        string path,
        string instance)
    {
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Accept.ParseAdd("text/html");

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(ProblemJson, response.Content.Headers.ContentType?.MediaType);
        Assert.DoesNotContain(ShellMarker, body, StringComparison.Ordinal);
        Assert.Null(response.Headers.CacheControl);
        AssertRedactedNotFoundProblem(body, instance);
    }

    [Fact]
    public async Task HealthRoutesKeepPrecedenceOverTheShell()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/health/live", TestContext.Current.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        Assert.DoesNotContain(ShellMarker, body, StringComparison.Ordinal);
    }

    /// <summary>
    /// With the platform database unreachable, every identity path family gets its gate
    /// 503, never the shell, while the shell itself is still served.
    /// </summary>
    [Theory]
    [InlineData("/api/v1/me", "application/json", "errors")]
    [InlineData("/oauth/token", "application/json", "error")]
    [InlineData("/.well-known/openid-configuration", "application/json", "error")]
    [InlineData("/openid/authorize?client_id=any&redirect_uri=https%3A%2F%2Fclient.example.test%2Fcb", ProblemJson, "type")]
    [InlineData("/auth/callback/upstream", ProblemJson, "type")]
    public async Task IdentityPathsAreUnavailableWhileTheDatabaseIsUnreachable(
        string path,
        string mediaType,
        string bodyProperty)
    {
        using var client = factory.CreateClient(
            new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Accept.ParseAdd("text/html");

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal(mediaType, response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        Assert.Null(response.Headers.Location);
        Assert.DoesNotContain(ShellMarker, body, StringComparison.Ordinal);
        using var document = JsonDocument.Parse(body);
        Assert.True(document.RootElement.TryGetProperty(bodyProperty, out _), body);

        using var shell = await client.GetAsync("/", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, shell.StatusCode);
    }

    public void Dispose()
    {
        factory.Dispose();
        root.Dispose();
    }

    private static void AssertRedactedNotFoundProblem(string body, string instance)
    {
        Assert.DoesNotContain(PathSecret, body, StringComparison.OrdinalIgnoreCase);

        using var problem = JsonDocument.Parse(body);
        var members = problem.RootElement
            .EnumerateObject()
            .Select(static member => member.Name)
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(["instance", "status", "title", "traceId", "type"], members);
        Assert.Equal(404, problem.RootElement.GetProperty("status").GetInt32());
        Assert.Equal(instance, problem.RootElement.GetProperty("instance").GetString());
    }

    private sealed class TemporaryContentRoot : IDisposable
    {
        private const string Svg = "<svg xmlns=\"http://www.w3.org/2000/svg\"/>";

        public TemporaryContentRoot(string shellMarker, string assetMarker)
        {
            Path = Directory.CreateTempSubdirectory("grimoire-spa-hosting-").FullName;
            WebRoot = System.IO.Path.Combine(Path, "wwwroot");
            var assets = Directory.CreateDirectory(
                System.IO.Path.Combine(WebRoot, "app-assets", "assets")).FullName;

            File.WriteAllText(
                System.IO.Path.Combine(WebRoot, "index.html"),
                $"<!doctype html><title>{shellMarker}</title><div id=\"app\"></div>" +
                $"<script type=\"module\" src=\"{FingerprintedAsset}\"></script>");
            File.WriteAllText(
                System.IO.Path.Combine(assets, "index-Bx7Qa1c9.js"),
                $"console.log('{assetMarker}')");
            File.WriteAllText(
                System.IO.Path.Combine(WebRoot, "app-assets", "favicon.svg"),
                Svg);
            File.WriteAllText(System.IO.Path.Combine(assets, "logo.svg"), Svg);
            File.WriteAllText(System.IO.Path.Combine(assets, "icon-abcdefgh.svg"), Svg);
            var nested = Directory.CreateDirectory(System.IO.Path.Combine(assets, "nested")).FullName;
            File.WriteAllText(System.IO.Path.Combine(nested, "sprite-Qz81mXc2.svg"), Svg);
        }

        public string Path { get; }

        public string WebRoot { get; }

        public void Dispose()
        {
            Directory.Delete(Path, recursive: true);
        }
    }
}
