using System.Net;
using System.Text.Json;
using Grimoire.Server.Http;
using Grimoire.Server.Infrastructure.Diagnostics;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.Infrastructure.Persistence.LegacyCatalog;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Grimoire.Server.IntegrationTests.Diagnostics;

public sealed class TargetHealthEndpointTests
{
    private const string CatalogMetadataSentinel = "catalog-payload-secret-ef91cf";
    private const string ArbitraryReasonSentinel = "password=reason-secret-8b2a3f";

    [Fact]
    public async Task LivenessNeverInvokesPersistence()
    {
        var platform = new RecordingPlatformProbe(PlatformReadinessResult.Ready);
        var catalog = new RecordingCatalogProbe(CatalogResult(CatalogState.Available));
        using var logs = new TestLogCollectorProvider();
        await using var application = await StartHealthApplicationAsync(platform, catalog, logs);
        using var client = application.GetTestClient();

        using var response = await client.GetAsync(
            "/health/live",
            TestContext.Current.CancellationToken);
        var responseBody = await response.Content.ReadAsStringAsync(
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("{\"status\":\"live\"}", responseBody);
        Assert.Equal(0, platform.CallCount);
        Assert.Equal(0, catalog.CallCount);
    }

    [Theory]
    [InlineData(CatalogState.Available, "available")]
    [InlineData(CatalogState.Absent, "absent")]
    [InlineData(CatalogState.Incompatible, "incompatible")]
    [InlineData(CatalogState.NotReady, "not_ready")]
    public async Task CatalogStateIsOrthogonalToPlatformReadiness(
        CatalogState state,
        string expectedState)
    {
        var platform = new RecordingPlatformProbe(PlatformReadinessResult.Ready);
        var catalog = new RecordingCatalogProbe(CatalogResult(state));
        using var logs = new TestLogCollectorProvider();
        await using var application = await StartHealthApplicationAsync(platform, catalog, logs);
        using var client = application.GetTestClient();

        using var response = await client.GetAsync(
            "/health/ready",
            TestContext.Current.CancellationToken);
        var responseBody = await response.Content.ReadAsStringAsync(
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        Assert.DoesNotContain(CatalogMetadataSentinel, responseBody, StringComparison.Ordinal);

        using var document = JsonDocument.Parse(responseBody);
        var root = document.RootElement;
        AssertFixedReadinessShape(root);
        Assert.Equal("ready", root.GetProperty("status").GetString());
        Assert.Equal("reachable", root.GetProperty("platform").GetProperty("database").GetString());
        Assert.Equal("applied", root.GetProperty("platform").GetProperty("migrations").GetString());
        Assert.Equal(expectedState, root.GetProperty("catalog").GetProperty("state").GetString());
        Assert.Equal(JsonValueKind.Null, root.GetProperty("reasonCode").ValueKind);
        Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("traceId").GetString()));
        Assert.Equal(1, platform.CallCount);
        Assert.Equal(1, catalog.CallCount);

        var completion = Assert.Single(
            logs.Entries,
            static entry => entry.EventId.Id == 1000);
        Assert.Equal("/health/ready", completion.Properties["route"]);
        Assert.Equal(expectedState, completion.Properties["catalogState"]);
        Assert.DoesNotContain(CatalogMetadataSentinel, completion.SearchableText, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(
        PlatformReadinessResult.DatabaseUnreachableReason,
        "unreachable",
        "unknown")]
    [InlineData(
        PlatformReadinessResult.MigrationsOutOfDateReason,
        "reachable",
        "out_of_date")]
    public async Task PlatformFailureIsTheOnlyReadinessGate(
        string reason,
        string expectedDatabase,
        string expectedMigrations)
    {
        var platform = new RecordingPlatformProbe(new PlatformReadinessResult(false, reason));
        var catalog = new RecordingCatalogProbe(CatalogResult(CatalogState.Available));
        using var logs = new TestLogCollectorProvider();
        await using var application = await StartHealthApplicationAsync(platform, catalog, logs);
        using var client = application.GetTestClient();

        using var response = await client.GetAsync(
            "/health/ready",
            TestContext.Current.CancellationToken);
        var responseBody = await response.Content.ReadAsStringAsync(
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        using var document = JsonDocument.Parse(responseBody);
        var root = document.RootElement;
        AssertFixedReadinessShape(root);
        Assert.Equal("not_ready", root.GetProperty("status").GetString());
        Assert.Equal(expectedDatabase, root.GetProperty("platform").GetProperty("database").GetString());
        Assert.Equal(expectedMigrations, root.GetProperty("platform").GetProperty("migrations").GetString());
        Assert.Equal("available", root.GetProperty("catalog").GetProperty("state").GetString());
        Assert.Equal(reason, root.GetProperty("reasonCode").GetString());

        var completion = Assert.Single(
            logs.Entries,
            static entry => entry.EventId.Id == 1001);
        Assert.Equal("server_error", completion.Properties["outcome"]);
    }

    [Fact]
    public async Task UnknownPlatformReasonIsMappedToAllowlistedFailure()
    {
        var platform = new RecordingPlatformProbe(
            new PlatformReadinessResult(false, ArbitraryReasonSentinel));
        var catalog = new RecordingCatalogProbe(CatalogResult(CatalogState.Absent));
        using var logs = new TestLogCollectorProvider();
        await using var application = await StartHealthApplicationAsync(platform, catalog, logs);
        using var client = application.GetTestClient();

        using var response = await client.GetAsync(
            "/health/ready",
            TestContext.Current.CancellationToken);
        var responseBody = await response.Content.ReadAsStringAsync(
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.DoesNotContain(ArbitraryReasonSentinel, responseBody, StringComparison.Ordinal);
        using var document = JsonDocument.Parse(responseBody);
        Assert.Equal(
            PlatformReadinessResult.ProbeFailedReason,
            document.RootElement.GetProperty("reasonCode").GetString());

        var emitted = string.Join('\n', logs.Entries.Select(static entry => entry.SearchableText));
        Assert.DoesNotContain(ArbitraryReasonSentinel, emitted, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReadinessPropagatesRequestCancellation()
    {
        var platform = new CancellationAwarePlatformProbe();
        var catalog = new RecordingCatalogProbe(CatalogResult(CatalogState.Absent));
        using var logs = new TestLogCollectorProvider();
        await using var application = await StartHealthApplicationAsync(platform, catalog, logs);
        using var client = application.GetTestClient();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(
            TestContext.Current.CancellationToken);

        var request = client.GetAsync("/health/ready", cancellation.Token);
        await platform.Entered.Task.WaitAsync(TestContext.Current.CancellationToken);
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await request);
        await platform.CancellationObserved.Task.WaitAsync(TestContext.Current.CancellationToken);

        Assert.True(platform.ObservedToken.CanBeCanceled);
        Assert.True(platform.ObservedToken.IsCancellationRequested);
        var completion = Assert.Single(
            logs.Entries,
            static entry => entry.EventId.Id == 1001);
        Assert.Equal("cancelled", completion.Properties["outcome"]);
    }

    private static async Task<WebApplication> StartHealthApplicationAsync(
        IPlatformReadinessProbe platform,
        ICatalogStateProbe catalog,
        TestLogCollectorProvider logs)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = Environments.Production
        });
        builder.WebHost.UseTestServer();
        builder.Logging.AddTargetJsonConsole();
        builder.Logging.ClearProviders();
        builder.Logging.AddProvider(logs);
        builder.Services.AddSingleton(platform);
        builder.Services.AddSingleton(catalog);
        builder.Services.AddTargetProblemDetails();
        builder.Services.AddTargetDiagnostics();

        var application = builder.Build();
        application.UseTargetRequestDiagnostics();
        application.UseExceptionHandler();
        application.MapTargetHealthEndpoints();

        await application.StartAsync(TestContext.Current.CancellationToken);
        return application;
    }

    private static CatalogStateResult CatalogResult(CatalogState state)
    {
        return new CatalogStateResult(
            state,
            CatalogMetadataSentinel,
            CatalogMetadataSentinel,
            CatalogMetadataSentinel,
            CatalogMetadataSentinel,
            CatalogMetadataSentinel,
            CatalogMetadataSentinel);
    }

    private static void AssertFixedReadinessShape(JsonElement root)
    {
        Assert.Equal(
            ["status", "platform", "catalog", "reasonCode", "traceId"],
            root.EnumerateObject().Select(static property => property.Name).ToArray());
        Assert.Equal(
            ["database", "migrations"],
            root.GetProperty("platform")
                .EnumerateObject()
                .Select(static property => property.Name)
                .ToArray());
        Assert.Equal(
            ["state"],
            root.GetProperty("catalog")
                .EnumerateObject()
                .Select(static property => property.Name)
                .ToArray());
    }

    private sealed class RecordingPlatformProbe(PlatformReadinessResult result)
        : IPlatformReadinessProbe
    {
        private int callCount;

        public int CallCount => Volatile.Read(ref callCount);

        public Task<PlatformReadinessResult> CheckAsync(CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref callCount);
            return Task.FromResult(result);
        }
    }

    private sealed class RecordingCatalogProbe(CatalogStateResult result) : ICatalogStateProbe
    {
        private int callCount;

        public int CallCount => Volatile.Read(ref callCount);

        public Task<CatalogStateResult> ObserveAsync(CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref callCount);
            return Task.FromResult(result);
        }
    }

    private sealed class CancellationAwarePlatformProbe : IPlatformReadinessProbe
    {
        public TaskCompletionSource Entered { get; } = new(
            TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource CancellationObserved { get; } = new(
            TaskCreationOptions.RunContinuationsAsynchronously);

        public CancellationToken ObservedToken { get; private set; }

        public async Task<PlatformReadinessResult> CheckAsync(
            CancellationToken cancellationToken)
        {
            ObservedToken = cancellationToken;
            Entered.TrySetResult();

            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            }
            finally
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    CancellationObserved.TrySetResult();
                }
            }

            return PlatformReadinessResult.Ready;
        }
    }
}
