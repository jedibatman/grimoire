using System.Net;
using System.Net.Http.Headers;
using Grimoire.Server.IntegrationTests.Accounts.Provider;
using Grimoire.Server.IntegrationTests.Persistence;

namespace Grimoire.Server.IntegrationTests.Http;

/// <summary>
/// A secret-bearing response stays plain (modern-dotnet-platform <c>Listed Response
/// Compression</c>): through the real host on PostgreSQL 16, with a client that asks for
/// <c>br, gzip</c> on every request, the antiforgery token and the <c>/oauth/token</c>
/// exchange are both sent without a content coding.
/// </summary>
[Collection(AccountsProviderPostgreSqlTestGroup.Name)]
public sealed class ResponseCompressionPostgreSqlTests(PostgreSqlFixture fixture)
{
    [Fact]
    public async Task AntiforgeryTokenAndTokenExchangeStayPlain()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ProviderTestHost.StartAsync(fixture, cancellationToken);
        host.Client.DefaultRequestHeaders.AcceptEncoding.Add(new StringWithQualityHeaderValue("br"));
        host.Client.DefaultRequestHeaders.AcceptEncoding.Add(new StringWithQualityHeaderValue("gzip"));

        using (var antiforgery = await host.Client.GetAsync("/app-api/account/antiforgery", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, antiforgery.StatusCode);
            Assert.Equal("application/json", antiforgery.Content.Headers.ContentType?.MediaType);
            Assert.Empty(antiforgery.Content.Headers.ContentEncoding);
        }

        host.Session.UserId = await ProviderFlowTestSupport.CreateUserAsync(fixture, "compression@example.test", cancellationToken);
        var request = ProviderAuthorizationRequest.ForDocumentationClient();
        var code = await ProviderFlowTestSupport.AuthorizeAsync(host.Client, request, cancellationToken);
        using var exchange = await ProviderFlowTestSupport.RedeemCodeAsync(host.Client, request, code, cancellationToken);

        Assert.Equal(HttpStatusCode.OK, exchange.StatusCode);
        Assert.Equal("application/json", exchange.Content.Headers.ContentType?.MediaType);
        Assert.Empty(exchange.Content.Headers.ContentEncoding);

        // The body is the readable token response, not a compressed stream.
        var tokens = await ProviderFlowTestSupport.ReadTokensAsync(exchange, cancellationToken);
        Assert.False(string.IsNullOrEmpty(tokens.AccessToken));
    }
}
