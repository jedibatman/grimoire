using System.Net;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Grimoire.Server.Http;
using Grimoire.Server.Infrastructure.Diagnostics;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Console;
using Microsoft.Extensions.Options;

namespace Grimoire.Server.IntegrationTests.Diagnostics;

public sealed class RequestDiagnosticsTests
{
    private const string ValidConnectionIdentity =
        "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
    private const string InvalidConnectionIdentity =
        "Host=secret-host;Database=secret-db;Username=secret-user;Password=secret-password";
    private const string BodySecret = "body-secret-2fab59";
    private const string CookieSecret = "cookie-secret-8f3462";
    private const string AuthorizationSecret = "authorization-secret-7c12c4";
    private const string QuerySecret = "query-secret-cbf807";
    private const string PathSecret = "path-secret-a63e8d";
    private const string PasswordSecret = "password-secret-62ddd1";
    private const string ConnectionSecret = "Host=db;Password=connection-secret-588439";
    private const string CatalogSecret = "catalog-payload-secret-b82e88";
    private const string ExceptionSecret = "exception-secret-699aa4";
    private const string InspectionTestCategory = "inspection-test";

    [Fact]
    public void JsonConsoleIsCompactAndUsesUtcTimestamps()
    {
        var services = new ServiceCollection();
        services.AddLogging(static logging => logging.AddTargetJsonConsole());

        using var provider = services.BuildServiceProvider();
        var options = provider
            .GetRequiredService<IOptionsMonitor<JsonConsoleFormatterOptions>>()
            .CurrentValue;

        Assert.True(options.UseUtcTimestamp);
        Assert.Equal("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", options.TimestampFormat);
        Assert.False(options.IncludeScopes);
        Assert.False(options.JsonWriterOptions.Indented);
    }

    [Fact]
    public async Task CompletionLogUsesRouteTemplateAndRequiredStructuredFields()
    {
        using var logs = new TestLogCollectorProvider();
        await using var application = await StartApplicationAsync(
            logs,
            static endpoints => endpoints.MapGet(
                "/diagnostics/{id}",
                static () => Results.Ok(new { status = "ok" })));
        using var client = application.GetTestClient();

        using var response = await client.GetAsync(
            $"/diagnostics/{PathSecret}?secret={QuerySecret}",
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var entry = Assert.Single(logs.Entries, TargetLogEvents.IsRequestCompleted);
        Assert.Equal("RequestCompleted", entry.EventId.Name);
        Assert.Equal(LogLevel.Information, entry.Level);
        Assert.Equal("/diagnostics/{id}", entry.Properties["route"]);
        Assert.Equal("success", entry.Properties["outcome"]);
        Assert.NotEmpty(Assert.IsType<string>(entry.Properties["traceId"]));
        Assert.True(Assert.IsType<double>(entry.Properties["elapsedMs"]) >= 0);
        Assert.True(entry.Properties.ContainsKey("catalogState"));
        Assert.DoesNotContain(PathSecret, entry.SearchableText, StringComparison.Ordinal);
        Assert.DoesNotContain(QuerySecret, entry.SearchableText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FailureResponseAndCompletionLogCorrelateWithoutSensitiveData()
    {
        using var logs = new TestLogCollectorProvider();
        await using var application = await StartApplicationAsync(
            logs,
            static endpoints => endpoints.MapPost(
                "/diagnostics/{id}",
                (Delegate)ThrowSensitiveExceptionAsync));
        using var client = application.GetTestClient();
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"/diagnostics/{PathSecret}?secret={QuerySecret}")
        {
            Content = new StringContent(BodySecret, Encoding.UTF8, "text/plain")
        };
        request.Headers.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            AuthorizationSecret);
        request.Headers.Add("Cookie", $"session={CookieSecret}");

        using var response = await client.SendAsync(
            request,
            TestContext.Current.CancellationToken);
        var responseBody = await response.Content.ReadAsStringAsync(
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.False(response.Headers.Contains("X-Trace-Id"));

        using var problem = JsonDocument.Parse(responseBody);
        var traceId = problem.RootElement.GetProperty("traceId").GetString();
        var completion = Assert.Single(
            logs.Entries,
            TargetLogEvents.IsRequestFailed);

        Assert.False(string.IsNullOrWhiteSpace(traceId));
        Assert.Equal(traceId, completion.Properties["traceId"]);
        Assert.Equal("/diagnostics/{id}", completion.Properties["route"]);
        Assert.Equal("server_error", completion.Properties["outcome"]);
        Assert.Equal("RequestFailed", completion.EventId.Name);

        var emitted = string.Join('\n', logs.Entries.Select(static entry => entry.SearchableText));
        var responseAndLogs = $"{responseBody}\n{emitted}";
        foreach (var secret in SensitiveSentinels())
        {
            Assert.DoesNotContain(secret, responseAndLogs, StringComparison.Ordinal);
        }

        Assert.DoesNotContain(
            logs.Entries,
            static entry => entry.Exception is not null);
        Assert.DoesNotContain(
            logs.Entries,
            static entry => entry.Category.Contains(
                "ExceptionHandlerMiddleware",
                StringComparison.Ordinal));
    }

    /// <summary>
    /// An unhandled exception on <c>/api/v1/**</c> is Phoenix's <c>500</c> <c>errors</c>
    /// envelope, never Problem Details, and the response's <c>X-Trace-Id</c> header is the
    /// trace identifier of the single failure event. Nothing prohibited reaches either.
    /// </summary>
    [Fact]
    public async Task PublicApiFailureIsTheEnvelopeAndCorrelatesThroughTheTraceHeader()
    {
        using var logs = new TestLogCollectorProvider();
        await using var application = await StartApplicationAsync(
            logs,
            static endpoints => endpoints.MapPost(
                "/api/v1/diagnostics/{id}",
                (Delegate)ThrowSensitiveExceptionAsync));
        using var client = application.GetTestClient();
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"/api/v1/diagnostics/{PathSecret}?secret={QuerySecret}")
        {
            Content = new StringContent(BodySecret, Encoding.UTF8, "text/plain")
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", AuthorizationSecret);
        request.Headers.Add("Cookie", $"session={CookieSecret}");

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        var responseBody = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("""{"errors":{"detail":"Internal Server Error"}}""", responseBody);

        var completion = Assert.Single(logs.Entries, TargetLogEvents.IsRequestFailed);
        var traceId = Assert.Single(response.Headers.GetValues("X-Trace-Id"));
        Assert.False(string.IsNullOrWhiteSpace(traceId));
        Assert.Equal(traceId, completion.Properties["traceId"]);
        Assert.Equal("/api/v1/diagnostics/{id}", completion.Properties["route"]);
        Assert.Equal("server_error", completion.Properties["outcome"]);

        var emitted = string.Join('\n', logs.Entries.Select(static entry => entry.SearchableText));
        var responseAndLogs = $"{responseBody}\n{emitted}";
        foreach (var secret in SensitiveSentinels())
        {
            Assert.DoesNotContain(secret, responseAndLogs, StringComparison.Ordinal);
        }

        Assert.DoesNotContain(logs.Entries, static entry => entry.Exception is not null);
    }

    /// <summary>Only <c>/api/v1/**</c> and <c>/api/health</c> carry the trace header; Problem Details carry <c>traceId</c> instead.</summary>
    [Theory]
    [InlineData("/api/v1/x", true)]
    [InlineData("/API/V1/x", true)]
    [InlineData("/api/health", true)]
    [InlineData("/api/v1x", false)]
    [InlineData("/api/healthz", false)]
    [InlineData("/app-api/x", false)]
    [InlineData("/health/live", false)]
    public async Task TheTraceHeaderIsScopedToThePublicSurface(string path, bool carries)
    {
        using var logs = new TestLogCollectorProvider();
        await using var application = await StartApplicationAsync(
            logs,
            static endpoints => endpoints.MapGet("/{**path}", static () => Results.Ok()));
        using var client = application.GetTestClient();

        using var response = await client.GetAsync(path, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(carries, response.Headers.Contains("X-Trace-Id"));
        if (carries)
        {
            var completion = Assert.Single(logs.Entries, TargetLogEvents.IsRequestCompleted);
            Assert.Equal(Assert.Single(response.Headers.GetValues("X-Trace-Id")), completion.Properties["traceId"]);
        }
    }

    [Fact]
    public async Task HandledExceptionSuppressesFrameworkExceptionDiagnostics()
    {
        using var logs = new TestLogCollectorProvider();
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = Environments.Production
        });
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Logging.SetMinimumLevel(LogLevel.Trace);
        builder.Logging.AddProvider(logs);
        builder.Services.AddTargetProblemDetails();
        builder.Services.AddTargetDiagnostics();

        await using var application = builder.Build();
        application.UseTargetRequestDiagnostics();
        application.UseExceptionHandler();
        application.MapGet("/throws", static () => ThrowFrameworkDiagnosticSentinel());

        await application.StartAsync(TestContext.Current.CancellationToken);
        using var client = application.GetTestClient();
        using var response = await client.GetAsync(
            "/throws",
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.DoesNotContain(
            logs.Entries,
            static entry => entry.Exception is not null ||
                entry.Message.Contains(ExceptionSecret, StringComparison.Ordinal));
    }

    [Fact]
    public void InspectionEventsExposeOnlyOpaqueConnectionIdentityHashes()
    {
        using var logs = new TestLogCollectorProvider();
        using var loggerFactory = LoggerFactory.Create(logging => logging.AddProvider(logs));
        var logger = loggerFactory.CreateLogger(InspectionTestCategory);

        InvokeInspectionEvent(
            "LegacyInspectionRecorded",
            logger,
            "v1",
            "available",
            ValidConnectionIdentity);
        InvokeInspectionEvent(
            "LegacyInspectionRefused",
            logger,
            "v1",
            "incompatible",
            InvalidConnectionIdentity,
            "column",
            "required_shape_mismatch");

        var recorded = Assert.Single(logs.Entries, static entry =>
            entry.Category == InspectionTestCategory && entry.EventId.Id == 1300);
        var refused = Assert.Single(logs.Entries, static entry =>
            entry.Category == InspectionTestCategory && entry.EventId.Id == 1301);
        Assert.Equal(ValidConnectionIdentity, recorded.Properties["connectionIdentity"]);
        Assert.Equal("none", refused.Properties["connectionIdentity"]);

        var emitted = string.Join('\n', logs.Entries.Select(static entry => entry.SearchableText));
        Assert.DoesNotContain(InvalidConnectionIdentity, emitted, StringComparison.Ordinal);
        Assert.DoesNotContain("secret-host", emitted, StringComparison.Ordinal);
        Assert.DoesNotContain("secret-password", emitted, StringComparison.Ordinal);
    }

    private static async Task<WebApplication> StartApplicationAsync(
        TestLogCollectorProvider logs,
        Action<WebApplication> mapEndpoints)
    {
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

        var application = builder.Build();
        application.UseTargetRequestDiagnostics();
        application.UseExceptionHandler();
        mapEndpoints(application);

        await application.StartAsync(TestContext.Current.CancellationToken);
        return application;
    }

    private static async Task<IResult> ThrowSensitiveExceptionAsync(HttpContext context)
    {
        using var reader = new StreamReader(context.Request.Body, leaveOpen: true);
        _ = await reader.ReadToEndAsync(context.RequestAborted);

        throw new InvalidOperationException(
            $"{ExceptionSecret} {PasswordSecret} {ConnectionSecret} {CatalogSecret}");
    }

    private static IResult ThrowFrameworkDiagnosticSentinel()
    {
        throw new InvalidOperationException(ExceptionSecret);
    }

    private static string[] SensitiveSentinels()
    {
        return
        [
            BodySecret,
            CookieSecret,
            AuthorizationSecret,
            QuerySecret,
            PathSecret,
            PasswordSecret,
            ConnectionSecret,
            CatalogSecret,
            ExceptionSecret
        ];
    }

    private static void InvokeInspectionEvent(
        string methodName,
        ILogger logger,
        params object?[] arguments)
    {
        var diagnosticEvents = typeof(TargetDiagnosticsExtensions).Assembly.GetType(
            "Grimoire.Server.Infrastructure.Diagnostics.TargetDiagnosticEvents",
            throwOnError: true)!;
        var method = diagnosticEvents.GetMethod(
            methodName,
            BindingFlags.Public | BindingFlags.Static)
            ?? throw new InvalidOperationException($"Missing diagnostic event method {methodName}.");

        method.Invoke(null, [logger, .. arguments]);
    }
}
