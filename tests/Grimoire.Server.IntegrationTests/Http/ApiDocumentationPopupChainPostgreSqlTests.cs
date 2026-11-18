using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Grimoire.Server.Features.Accounts.Internal.Provider;
using Grimoire.Server.Features.Accounts.Internal.Provider.Authorization;
using Grimoire.Server.Features.Catalog.Internal.Http;
using Grimoire.Server.Http;
using Grimoire.Server.IntegrationTests.Accounts;
using Grimoire.Server.IntegrationTests.Accounts.Provider;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.AspNetCore.WebUtilities;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Grimoire.Server.IntegrationTests.Http;

/// <summary>
/// The documentation page's popup chain through the real composition root on PostgreSQL
/// 16 (design Decision 8): the page, the anonymous authorization request, the sign-in
/// shell, the resume path, the redirect to the target-owned callback, and the callback
/// itself. None of them sends <c>Cross-Origin-Opener-Policy</c>, so the popup keeps its
/// opener. The code is then redeemed with the S256 verifier and no secret, and the token
/// reaches a catalog read (absent here, so the readiness envelope).
/// </summary>
[Collection(PersistencePostgreSqlTestGroup.Name)]
public sealed class ApiDocumentationPopupChainPostgreSqlTests(PostgreSqlFixture fixture) : IDisposable
{
    private const string ShellMarker = "api-docs-chain-shell-61b0d8";

    /// <summary>The scope a reader ticks on the documentation page before a catalog read.</summary>
    private const string ApiScopesUnderTest = "catalog:read";

    private readonly DirectoryInfo webRoot = Directory.CreateTempSubdirectory("grimoire-api-docs-chain-");

    public void Dispose()
    {
        webRoot.Delete(recursive: true);
    }

    [Fact]
    public async Task NoResponseInThePopupChainSendsAnOpenerPolicy()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await File.WriteAllTextAsync(
            Path.Combine(webRoot.FullName, "index.html"),
            $"<!doctype html><title>{ShellMarker}</title><div id=\"app\"></div>",
            cancellationToken);
        await using var host = await ProviderTestHost.StartAsync(
            fixture,
            cancellationToken,
            settings: new Dictionary<string, string?> { ["webroot"] = webRoot.FullName },
            stubAuthorization: false);
        var browser = new AccountBrowser(host.Client);
        var request = ProviderAuthorizationRequest.ForDocumentationClient(ApiScopesUnderTest);
        Assert.Equal(ProviderFlowTestSupport.Issuer + TargetApiDocumentation.CallbackPath, request.RedirectUri);

        // 1. The documentation page.
        using (var page = await GetAsync(browser, TargetApiDocumentation.IndexPath, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, page.StatusCode);
            AssertNoOpenerPolicy(page);
        }

        // 2. The popup's anonymous authorization request is kept and sent to sign in.
        string signIn;
        using (var anonymous = await GetAsync(browser, request.ToUri(), cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Redirect, anonymous.StatusCode);
            signIn = anonymous.Headers.Location!.OriginalString;
            Assert.Equal(AuthorizationEndpoints.SignInLocation, signIn);
            AssertNoOpenerPolicy(anonymous);
        }

        // 3. The sign-in shell.
        using (var shell = await GetAsync(browser, signIn, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, shell.StatusCode);
            Assert.Contains(ShellMarker, await shell.Content.ReadAsStringAsync(cancellationToken), StringComparison.Ordinal);
            AssertNoOpenerPolicy(shell);
        }

        await browser.FetchAntiforgeryAsync(cancellationToken);
        using (var access = await browser.RequestAccessAsync("docs-reader@example.test", cancellationToken, ProviderDefaults.AuthorizationContinuePath))
        {
            Assert.Equal(HttpStatusCode.Accepted, access.StatusCode);
        }

        using (var consumed = await browser.ConsumeAsync(host.Mailer.LatestToken("docs-reader@example.test"), cancellationToken))
        {
            var body = await consumed.Content.ReadAsStringAsync(cancellationToken);
            Assert.True(consumed.StatusCode == HttpStatusCode.OK, $"consume returned {(int)consumed.StatusCode}: {body}");
        }

        // 4. The resume path re-sends the kept request.
        string resumed;
        using (var resume = await GetAsync(browser, ProviderDefaults.AuthorizationContinuePath, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.SeeOther, resume.StatusCode);
            resumed = resume.Headers.Location!.OriginalString;
            AssertNoOpenerPolicy(resume);
        }

        // 5. The authorization redirects to the issuer's documentation callback.
        string callback;
        string code;
        using (var authorized = await GetAsync(browser, resumed, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Redirect, authorized.StatusCode);
            callback = authorized.Headers.Location!.ToString();
            Assert.StartsWith(request.RedirectUri + "?", callback, StringComparison.Ordinal);
            var query = QueryHelpers.ParseQuery(new Uri(callback).Query);
            Assert.Equal(request.State, query[Parameters.State].ToString());
            code = query[Parameters.Code].ToString();
            AssertNoOpenerPolicy(authorized);
        }

        // 6. The callback is the target-owned page, never the shell.
        using (var page = await GetAsync(browser, new Uri(callback).PathAndQuery, cancellationToken))
        {
            var body = await page.Content.ReadAsStringAsync(cancellationToken);
            Assert.Equal(HttpStatusCode.OK, page.StatusCode);
            Assert.DoesNotContain(ShellMarker, body, StringComparison.Ordinal);
            Assert.Contains(TargetApiDocumentation.GuardScriptPath, body, StringComparison.Ordinal);
            Assert.DoesNotContain(code, body, StringComparison.Ordinal);
            AssertNoOpenerPolicy(page);
        }

        // The page redeems the code with its verifier and no secret, then calls a catalog read.
        using var redeemed = await ProviderFlowTestSupport.RedeemCodeAsync(host.Client, request, code, cancellationToken);
        var tokens = await ProviderFlowTestSupport.ReadTokensAsync(redeemed, cancellationToken);
        using var read = new HttpRequestMessage(HttpMethod.Get, CatalogEndpoints.PublicPrefix + "/cards");
        read.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokens.AccessToken);
        using var catalog = await host.Client.SendAsync(read, cancellationToken);
        using var envelope = JsonDocument.Parse(await catalog.Content.ReadAsStringAsync(cancellationToken));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, catalog.StatusCode);
        Assert.Equal(
            CatalogFailureText.UnavailableDetail,
            envelope.RootElement.GetProperty("errors").GetProperty("detail").GetString());
    }

    private static async Task<HttpResponseMessage> GetAsync(AccountBrowser browser, string path, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        return await browser.SendAsync(request, cancellationToken);
    }

    private static void AssertNoOpenerPolicy(HttpResponseMessage response)
    {
        Assert.False(response.Headers.Contains("Cross-Origin-Opener-Policy"), response.RequestMessage?.RequestUri?.AbsolutePath);
    }
}
