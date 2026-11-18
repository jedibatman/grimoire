using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Grimoire.Server.Http;
using Grimoire.Server.IntegrationTests.Diagnostics;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Grimoire.Server.IntegrationTests.Http;

/// <summary>
/// The documentation page, its callback, and its guard script (design Decision 8;
/// public-api <c>Target Interactive API Documentation</c>), through the real composition
/// root with no platform database: the identity gate is closed, and every documentation
/// route is still served anonymously with the documentation CSP and no opener policy.
/// A temporary web root holds a shell, so "not the shell" is a real check.
/// </summary>
public sealed partial class ApiDocumentationTests : IDisposable
{
    private const string ShellMarker = "api-docs-shell-3c9e52";
    private const string ProblemJson = "application/problem+json";
    private const string Issuer = "https://grimoire.example.test";
    private const string DocsCsp =
        "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; " +
        "connect-src 'self'; frame-ancestors 'none'; base-uri 'none'; form-action 'self'";

    private readonly TestLogCollectorProvider logs = new();
    private readonly DirectoryInfo webRoot = Directory.CreateTempSubdirectory("grimoire-api-docs-");
    private readonly TargetWebApplicationFactory factory;

    public ApiDocumentationTests()
    {
        File.WriteAllText(
            Path.Combine(webRoot.FullName, "index.html"),
            $"<!doctype html><title>{ShellMarker}</title><div id=\"app\"></div>");
        factory = TargetWebApplicationFactory.Unreachable(
            new Dictionary<string, string?> { ["Identity:Issuer"] = Issuer },
            builder =>
            {
                builder.UseEnvironment(Environments.Development);
                builder.UseWebRoot(webRoot.FullName);
                builder.ConfigureLogging(logging => logging.AddProvider(logs));
            });
    }

    public void Dispose()
    {
        factory.Dispose();
        logs.Dispose();
        webRoot.Delete(recursive: true);
    }

    [Theory]
    [InlineData("/api/docs", "docs/index.html")]
    [InlineData("/api/docs/", "index.html")]
    public async Task ThePageRedirectsToItsIndex(string path, string location)
    {
        using var client = NoRedirectClient();

        using var response = await client.GetAsync(path, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.MovedPermanently, response.StatusCode);
        Assert.Equal(location, response.Headers.Location?.OriginalString);
        Assert.Equal(TargetApiDocumentation.IndexPath, new Uri(new Uri("http://localhost" + path), location).AbsolutePath);
        AssertDocumentationHeaders(response);
    }

    /// <summary>
    /// The index is the pinned Swagger UI page with a sign-in notice, same-origin scripts
    /// only, and no inline script; a direct request or refresh gets it, never the shell.
    /// </summary>
    [Fact]
    public async Task TheIndexIsServedWithSameOriginScriptsAndASignInNotice()
    {
        using var client = NoRedirectClient();

        using var response = await client.GetAsync(TargetApiDocumentation.IndexPath, TestContext.Current.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
        Assert.DoesNotContain(ShellMarker, body, StringComparison.Ordinal);
        Assert.Contains("<title>Grimoire API documentation</title>", body, StringComparison.Ordinal);
        Assert.Contains("<a href=\"/users/log-in\"", body, StringComparison.Ordinal);
        Assert.Contains("Sign in to Grimoire</a> in this browser first", body, StringComparison.Ordinal);
        Assert.DoesNotContain("%(", body, StringComparison.Ordinal);
        Assert.Equal(
            ["./swagger-ui-bundle.js", "./swagger-ui-standalone-preset.js", "index.js"],
            ScriptSources(body));
        Assert.Empty(InlineScripts().Matches(body));
        AssertDocumentationHeaders(response);
    }

    /// <summary>
    /// The configuration reads the public document and authorizes through the registered
    /// client with PKCE and no secret, returning to the issuer's callback; nothing persists
    /// the authorization or writes the URL hash.
    /// </summary>
    [Fact]
    public async Task TheConfigurationAuthorizesWithPkceThroughTheIssuerCallback()
    {
        using var client = NoRedirectClient();

        using var response = await client.GetAsync("/api/docs/index.js", TestContext.Current.CancellationToken);
        var script = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/javascript", response.Content.Headers.ContentType?.MediaType);
        AssertDocumentationHeaders(response);

        using var config = JsonDocument.Parse(ConfigObject().Match(script).Groups["json"].Value);
        using var oauth = JsonDocument.Parse(OAuthConfigObject().Match(script).Groups["json"].Value);
        var root = config.RootElement;
        var url = Assert.Single(root.GetProperty("urls").EnumerateArray());
        Assert.Equal("/api/openapi", url.GetProperty("url").GetString());
        Assert.Equal($"{Issuer}/api/docs/oauth2-redirect", root.GetProperty("oauth2RedirectUrl").GetString());
        Assert.True(root.GetProperty("displayOperationId").GetBoolean());
        Assert.Equal(-1, root.GetProperty("defaultModelsExpandDepth").GetInt32());
        Assert.False(root.GetProperty("persistAuthorization").GetBoolean());
        Assert.False(root.GetProperty("deepLinking").GetBoolean());
        Assert.False(root.TryGetProperty("plugins", out _));

        var settings = oauth.RootElement;
        Assert.Equal(TargetApiDocumentation.ClientId, settings.GetProperty("clientId").GetString());
        Assert.True(settings.GetProperty("usePkceWithAuthorizationCodeGrant").GetBoolean());
        Assert.False(settings.GetProperty("useBasicAuthenticationWithAccessCodeGrant").GetBoolean());
        Assert.False(settings.TryGetProperty("clientSecret", out _));
        Assert.Equal(0, settings.GetProperty("scopes").GetArrayLength());

        // No interceptor reaches the parseFunction path, which would need eval.
        Assert.Contains("var interceptors = {};", script, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/api/docs/swagger-ui-bundle.js", "javascript")]
    [InlineData("/api/docs/swagger-ui-standalone-preset.js", "javascript")]
    [InlineData("/api/docs/swagger-ui.css", "text/css")]
    [InlineData("/api/docs/index.css", "text/css")]
    [InlineData("/api/docs/oauth2-redirect.js", "javascript")]
    [InlineData("/api/docs/favicon-32x32.png", "image/png")]
    [InlineData("/api/docs/favicon-16x16.png", "image/png")]
    [InlineData("/api/docs/index.js", "javascript")]
    public async Task ThePinnedStaticFilesAreServed(string path, string mediaType)
    {
        using var client = NoRedirectClient();

        using var response = await client.GetAsync(path, TestContext.Current.CancellationToken);
        var body = await response.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(mediaType, response.Content.Headers.ContentType?.MediaType ?? string.Empty, StringComparison.Ordinal);
        Assert.NotEmpty(body);
        AssertDocumentationHeaders(response);
    }

    /// <summary>
    /// The registered, extensionless callback: a static page whose first script is the
    /// same-origin guard. Nothing from the authorization response is reflected.
    /// </summary>
    [Fact]
    public async Task TheCallbackIsATargetOwnedPageThatLoadsOnlyTheGuard()
    {
        const string code = "callback-code-8f1d27";
        const string state = "callback-state-0b6e94";
        using var client = NoRedirectClient();

        using var response = await client.GetAsync(
            $"{TargetApiDocumentation.CallbackPath}?code={code}&state={state}",
            TestContext.Current.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("utf-8", response.Content.Headers.ContentType?.CharSet);
        AssertDocumentationHeaders(response);
        Assert.DoesNotContain(ShellMarker, body, StringComparison.Ordinal);
        Assert.DoesNotContain(code, body, StringComparison.Ordinal);
        Assert.DoesNotContain(state, body, StringComparison.Ordinal);
        Assert.Equal([TargetApiDocumentation.GuardScriptPath], ScriptSources(body));
        Assert.Empty(InlineScripts().Matches(body));
        Assert.True(
            body.IndexOf("<script", StringComparison.Ordinal) < body.IndexOf("</head>", StringComparison.Ordinal),
            "The guard must run from the head, before the body.");
        Assert.Contains(TargetApiDocumentation.CallbackInstruction, body, StringComparison.Ordinal);
        Assert.Contains($"<a href=\"{TargetApiDocumentation.IndexPath}\">API documentation page</a>", body, StringComparison.Ordinal);

        var completion = Assert.Single(logs.Entries, static entry =>
            TargetLogEvents.IsRequestCompleted(entry) &&
            Equals(entry.Properties["route"], TargetApiDocumentation.CallbackPath));
        Assert.Equal("success", completion.Properties["outcome"]);
        var emitted = string.Join('\n', logs.Entries.Select(static entry => entry.SearchableText));
        Assert.DoesNotContain(code, emitted, StringComparison.Ordinal);
        Assert.DoesNotContain(state, emitted, StringComparison.Ordinal);
    }

    /// <summary>
    /// The guard is same-origin JavaScript under the documentation CSP. It delegates to the
    /// pinned <c>oauth2-redirect.js</c> only when, inside a <c>try</c>, it finds a
    /// same-origin opener carrying <c>swaggerUIRedirectOauth2</c>.
    /// </summary>
    [Fact]
    public async Task TheGuardScriptDelegatesOnlyToASameOriginSwaggerOpener()
    {
        using var client = NoRedirectClient();

        using var response = await client.GetAsync(TargetApiDocumentation.GuardScriptPath, TestContext.Current.CancellationToken);
        var script = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/javascript", response.Content.Headers.ContentType?.MediaType);
        AssertDocumentationHeaders(response);
        Assert.DoesNotContain(ShellMarker, script, StringComparison.Ordinal);

        var tryAt = script.IndexOf("try {", StringComparison.Ordinal);
        var catchAt = script.IndexOf("} catch (error) {", StringComparison.Ordinal);
        Assert.InRange(tryAt, 0, catchAt);
        var guarded = script[tryAt..catchAt];
        Assert.Contains("window.opener", guarded, StringComparison.Ordinal);
        Assert.Contains("opener.location.origin === window.location.origin", guarded, StringComparison.Ordinal);
        Assert.Contains("opener.swaggerUIRedirectOauth2", guarded, StringComparison.Ordinal);
        Assert.True(
            script.IndexOf("if (!waiting)", StringComparison.Ordinal) < script.IndexOf("'/api/docs/oauth2-redirect.js'", StringComparison.Ordinal),
            "The pinned callback script loads only after the opener check.");
        Assert.DoesNotContain("postMessage", script, StringComparison.Ordinal);
        Assert.DoesNotContain("eval", script, StringComparison.Ordinal);
    }

    /// <summary>
    /// Only the exact allowlist and the guarded callback are served. The pinned unguarded
    /// page, its embedded-provider aliases (a slash for the dot), every other embedded
    /// Swagger UI file, and unknown files are 404s.
    /// </summary>
    [Theory]
    [InlineData("/api/docs/oauth2-redirect.html")]
    [InlineData("/api/docs/OAUTH2-REDIRECT.HTML")]
    [InlineData("/api/docs/oauth2-redirect/html")]
    [InlineData("/api/docs/oauth2-redirect%2Fhtml")]
    [InlineData("/api/docs/swagger-initializer.js")]
    [InlineData("/api/docs/swagger-ui.js")]
    [InlineData("/api/docs/swagger-ui/js")]
    [InlineData("/api/docs/index/css")]
    [InlineData("/api/docs/index/html")]
    [InlineData("/api/docs/INDEX.HTML")]
    [InlineData("/api/docs/LICENSE")]
    [InlineData("/api/docs/NOTICE")]
    [InlineData("/api/docs/absolute-path.js")]
    [InlineData("/api/docs/missing.js")]
    [InlineData("/api/docs/v1/swagger.json")]
    [InlineData("/api/docs/documentUrls")]
    public async Task OtherDocumentationPathsAreProblemDetails404s(string path)
    {
        using var client = NoRedirectClient();

        using var response = await client.GetAsync(path, TestContext.Current.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(ProblemJson, response.Content.Headers.ContentType?.MediaType);
        Assert.DoesNotContain(ShellMarker, body, StringComparison.Ordinal);
        using var problem = JsonDocument.Parse(body);
        Assert.Equal("urn:grimoire:problem:target-api", problem.RootElement.GetProperty("instance").GetString());
        AssertDocumentationHeaders(response);
    }

    /// <summary>The documentation routes answer only GET and HEAD; any other method is the <c>/api</c> fallback.</summary>
    [Theory]
    [InlineData("POST", TargetApiDocumentation.IndexPath)]
    [InlineData("PUT", TargetApiDocumentation.CallbackPath)]
    [InlineData("DELETE", TargetApiDocumentation.GuardScriptPath)]
    public async Task OtherMethodsReachTheApiFallback(string method, string path)
    {
        using var client = NoRedirectClient();
        using var request = new HttpRequestMessage(new HttpMethod(method), path);

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("API endpoint not found", problem.RootElement.GetProperty("title").GetString());
    }

    [Theory]
    [InlineData(TargetApiDocumentation.IndexPath)]
    [InlineData(TargetApiDocumentation.CallbackPath)]
    [InlineData(TargetApiDocumentation.GuardScriptPath)]
    public async Task HeadIsAnsweredWithTheSameHeaders(string path)
    {
        using var client = NoRedirectClient();
        using var request = new HttpRequestMessage(HttpMethod.Head, path);

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        AssertDocumentationHeaders(response);
    }

    /// <summary>
    /// Route precedence on one host: target API, documentation, and health routes answer
    /// before the shell fallback; <c>/api/{**path}</c> is a Problem Details <c>404</c> and
    /// <c>/api/v1/{**path}</c> the public envelope; only a client route gets the shell.
    /// </summary>
    [Theory]
    [InlineData("/api/health", 200, "application/json", "/api/health")]
    [InlineData("/api/openapi", 200, "application/json", "/api/openapi")]
    [InlineData("/api/docs", 301, null, "/api/docs/{**path}")]
    [InlineData("/api/docs/index.html", 200, "text/html", "/api/docs/{**path}")]
    [InlineData("/api/docs/oauth2-redirect", 200, "text/html", "/api/docs/oauth2-redirect")]
    [InlineData("/api/docs/oauth2-redirect-guard.js", 200, "text/javascript", "/api/docs/oauth2-redirect-guard.js")]
    [InlineData("/api/v1/catalog/mtg/cards", 503, "application/json", "/api/v1/catalog/mtg/cards")]
    [InlineData("/api/v1/unknown", 503, "application/json", "/api/v1/{**path}")]
    [InlineData("/app-api/catalog/mtg/cards", 503, ProblemJson, "/app-api/catalog/mtg/cards")]
    [InlineData("/api/unknown", 404, ProblemJson, "/api/{**path}")]
    [InlineData("/api/docsx", 404, ProblemJson, "/api/{**path}")]
    [InlineData("/health/live", 200, "application/json", "/health/live")]
    [InlineData("/catalog/mtg/cards", 200, "text/html", "unmatched")]
    public async Task RoutesKeepTheirPrecedenceOverEachOtherAndTheShell(
        string path,
        int status,
        string? mediaType,
        string route)
    {
        using var client = NoRedirectClient();

        using var response = await client.GetAsync(path, TestContext.Current.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.Equal(status, (int)response.StatusCode);
        Assert.Equal(mediaType, response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(route == "unmatched", body.Contains(ShellMarker, StringComparison.Ordinal));
        var entry = Assert.Single(logs.Entries, static entry =>
            TargetLogEvents.IsRequestCompleted(entry) || TargetLogEvents.IsRequestFailed(entry));
        Assert.Equal(route == "unmatched" ? "{*path:nonfile}" : route, entry.Properties["route"]);

        // Only /api/v1/** and /api/health carry the logged trace identifier as a header,
        // the closed identity gate's 503 included.
        var carriesTraceId = path.StartsWith("/api/v1/", StringComparison.Ordinal) || path == "/api/health";
        Assert.Equal(carriesTraceId, response.Headers.Contains("X-Trace-Id"));
        if (carriesTraceId)
        {
            Assert.Equal(Assert.Single(response.Headers.GetValues("X-Trace-Id")), entry.Properties["traceId"]);
        }
    }

    /// <summary>
    /// No documentation response sends <c>Cross-Origin-Opener-Policy</c>, which would sever
    /// the authorization popup from the page that opened it. The PostgreSQL popup-chain
    /// test covers the authorization, sign-in, and resume responses between them.
    /// </summary>
    [Theory]
    [InlineData("/api/docs")]
    [InlineData(TargetApiDocumentation.IndexPath)]
    [InlineData("/api/docs/index.js")]
    [InlineData(TargetApiDocumentation.CallbackPath)]
    [InlineData(TargetApiDocumentation.GuardScriptPath)]
    [InlineData("/api/docs/oauth2-redirect.js")]
    [InlineData("/api/openapi")]
    [InlineData("/users/log-in?continue=authorize")]
    [InlineData("/openid/authorize?client_id=11111111-1111-1111-1111-111111111111&response_type=code")]
    [InlineData("/openid/authorize/continue")]
    public async Task NoDocumentationOrPopupResponseSendsAnOpenerPolicy(string path)
    {
        using var client = NoRedirectClient();

        using var response = await client.GetAsync(path, TestContext.Current.CancellationToken);

        Assert.False(response.Headers.Contains("Cross-Origin-Opener-Policy"), path);
        Assert.False(response.Headers.Contains("Cross-Origin-Embedder-Policy"), path);
    }

    private HttpClient NoRedirectClient()
    {
        return factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    private static void AssertDocumentationHeaders(HttpResponseMessage response)
    {
        Assert.Equal(DocsCsp, Assert.Single(response.Headers.GetValues("Content-Security-Policy")));
        Assert.Equal("no-referrer", Assert.Single(response.Headers.GetValues("Referrer-Policy")));
        Assert.Equal("no-cache", response.Headers.CacheControl?.ToString());
        Assert.Equal("nosniff", Assert.Single(response.Headers.GetValues("X-Content-Type-Options")));
        Assert.False(response.Headers.Contains("Cross-Origin-Opener-Policy"));
    }

    private static string[] ScriptSources(string html)
    {
        return [.. ScriptTags().Matches(html).Select(static match => match.Groups["src"].Value)];
    }

    [GeneratedRegex("<script\\s+src=\"(?<src>[^\"]+)\"", RegexOptions.CultureInvariant)]
    private static partial Regex ScriptTags();

    /// <summary>A script element without a <c>src</c> attribute.</summary>
    [GeneratedRegex("<script(?![^>]*\\bsrc=)[^>]*>", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex InlineScripts();

    [GeneratedRegex("var configObject = (?<json>\\{.*?\\});\\r?\\n", RegexOptions.CultureInvariant | RegexOptions.Singleline)]
    private static partial Regex ConfigObject();

    [GeneratedRegex("var oauthConfigObject = (?<json>\\{.*?\\});\\r?\\n", RegexOptions.CultureInvariant | RegexOptions.Singleline)]
    private static partial Regex OAuthConfigObject();
}
