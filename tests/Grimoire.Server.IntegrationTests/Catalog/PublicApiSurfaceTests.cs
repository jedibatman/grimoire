using System.Net;
using System.Text.Json;
using Grimoire.Server.IntegrationTests.OpenApi;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Hosting;

namespace Grimoire.Server.IntegrationTests.Catalog;

/// <summary>
/// The anonymous <c>/api</c> surface beside <c>/api/v1</c>: the health check, the public
/// document, and the boundary fallback. None needs the identity gate or a database.
/// </summary>
public sealed class PublicApiSurfaceTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("Bearer not-a-token")]
    public async Task HealthAnswersTheFixedBody(string? authorization)
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/health");
        if (authorization is not null)
        {
            request.Headers.TryAddWithoutValidation("Authorization", authorization);
        }

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("""{"status":"ok","service":"grimoire"}""", text);
        using var body = JsonDocument.Parse(text);
        PublicOpenApiDocument.AssertConformsDeeply("/api/health", 200, "application/json", body.RootElement);
    }

    [Theory]
    [InlineData("GET", "/api")]
    [InlineData("GET", "/api/")]
    [InlineData("GET", "/api/v2/cards")]
    [InlineData("POST", "/api/health/extra")]
    [InlineData("DELETE", "/api/openapi/extra")]
    [InlineData("GET", "/API/unknown")]
    public async Task OtherApiPathsAreAProblemDetails404(string method, string path)
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(new HttpMethod(method), path);

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using var problem = JsonDocument.Parse(text);
        Assert.Equal("API endpoint not found", problem.RootElement.GetProperty("title").GetString());
        Assert.Equal("urn:grimoire:problem:app-api", problem.RootElement.GetProperty("instance").GetString());
        Assert.DoesNotContain("<html", text, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>A non-GET on the health or document path is not that operation.</summary>
    [Theory]
    [InlineData("/api/health")]
    [InlineData("/api/openapi")]
    public async Task OtherMethodsOnLiteralApiPathsAreNotServed(string path)
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();

        using var response = await client.PostAsync(path, content: null, TestContext.Current.CancellationToken);

        Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
        Assert.NotEqual("text/html", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task PublicDocumentIsServedAnonymouslyWhileTheGateIsClosed()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/api/openapi", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(
            PublicOpenApiDocument.ReadBytes(),
            await response.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken));
    }

    /// <summary>The host starts not-ready with the identity gate closed.</summary>
    private static GrimoireWebApplicationFactory CreateFactory()
    {
        return GrimoireWebApplicationFactory.Unreachable(configure: static builder =>
            builder.UseEnvironment(Environments.Development));
    }
}
