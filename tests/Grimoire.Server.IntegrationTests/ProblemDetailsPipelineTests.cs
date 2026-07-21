using System.Net;
using System.Text.Json;
using Grimoire.Server.Http;
using Grimoire.Server.Infrastructure.Diagnostics;
using Grimoire.Server.IntegrationTests.Diagnostics;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Grimoire.Server.IntegrationTests;

public sealed class ProblemDetailsPipelineTests
{
    private const string RawPathSecret = "generic-path-secret-20da91";
    private const string RawQuerySecret = "generic-query-secret-0f437c";
    private const string SecretExceptionMessage =
        "test-only failure containing password=do-not-leak and a fake stack marker";

    [Fact]
    public async Task UnhandledExceptionReturnsRedactedRfc9457ProblemDetails()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = Environments.Production
        });
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Services.AddTargetProblemDetails();
        builder.Services.AddTargetDiagnostics();

        await using var application = builder.Build();
        application.UseExceptionHandler();
        application.MapGet("/throws", ThrowTestOnlyException);

        await application.StartAsync(TestContext.Current.CancellationToken);
        using var client = application.GetTestClient();
        using var response = await client.GetAsync(
            "/throws",
            TestContext.Current.CancellationToken);
        var responseBody = await response.Content.ReadAsStringAsync(
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.DoesNotContain(SecretExceptionMessage, responseBody, StringComparison.Ordinal);
        Assert.DoesNotContain("InvalidOperationException", responseBody, StringComparison.Ordinal);

        using var problem = JsonDocument.Parse(responseBody);
        var root = problem.RootElement;
        var propertyNames = root
            .EnumerateObject()
            .Select(static property => property.Name)
            .ToArray();

        Assert.Equal(500, root.GetProperty("status").GetInt32());
        Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("type").GetString()));
        Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("title").GetString()));
        Assert.Equal(
            "urn:grimoire:problem:request",
            root.GetProperty("instance").GetString());
        Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("traceId").GetString()));
        Assert.DoesNotContain(propertyNames, static name =>
            name.Contains("exception", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("stack", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task GenericProblemDetailsRedactsRawPathAndQuery()
    {
        using var logs = new TestLogCollectorProvider();
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = Environments.Production
        });
        builder.WebHost.UseTestServer();
        builder.Logging.AddTargetJsonConsole();
        builder.Logging.ClearProviders();
        builder.Logging.AddProvider(logs);
        builder.Services.AddTargetProblemDetails();
        builder.Services.AddTargetDiagnostics();

        await using var application = builder.Build();
        application.UseTargetRequestDiagnostics();
        application.UseExceptionHandler();
        application.MapGet(
            "/generic/{id}",
            static () => Results.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "Generic request failure"));

        await application.StartAsync(TestContext.Current.CancellationToken);
        using var client = application.GetTestClient();
        using var response = await client.GetAsync(
            $"/generic/{RawPathSecret}?secret={RawQuerySecret}",
            TestContext.Current.CancellationToken);
        var responseBody = await response.Content.ReadAsStringAsync(
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.DoesNotContain(RawPathSecret, responseBody, StringComparison.Ordinal);
        Assert.DoesNotContain(RawQuerySecret, responseBody, StringComparison.Ordinal);

        using var problem = JsonDocument.Parse(responseBody);
        Assert.Equal(
            "urn:grimoire:problem:request",
            problem.RootElement.GetProperty("instance").GetString());

        var completion = Assert.Single(
            logs.Entries,
            static entry => entry.EventId.Id == 1000);
        Assert.Equal("/generic/{id}", completion.Properties["route"]);

        var emitted = string.Join('\n', logs.Entries.Select(static entry => entry.SearchableText));
        Assert.DoesNotContain(RawPathSecret, emitted, StringComparison.Ordinal);
        Assert.DoesNotContain(RawQuerySecret, emitted, StringComparison.Ordinal);
    }

    private static IResult ThrowTestOnlyException()
    {
        throw new InvalidOperationException(SecretExceptionMessage);
    }
}
