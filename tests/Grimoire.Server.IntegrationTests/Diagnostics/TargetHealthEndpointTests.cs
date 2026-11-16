using System.Diagnostics;
using System.Net;
using System.Text.Json;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Contracts;
using Grimoire.Server.Http;
using Grimoire.Server.Infrastructure.Diagnostics;
using Grimoire.Server.Infrastructure.Persistence;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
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

    /// <summary>
    /// The real composition with an unreachable platform database: readiness reports it,
    /// liveness stays up, and the identity gate stays closed.
    /// </summary>
    [Fact]
    public async Task UnreachablePlatformIsNotReadyAndKeepsTheIdentityGateClosed()
    {
        await using var factory = TargetWebApplicationFactory.Unreachable(
            configure: static builder => builder.UseEnvironment(Environments.Development));
        using var client = factory.CreateClient();

        using var ready = await client.GetAsync("/health/ready", TestContext.Current.CancellationToken);
        using var readyBody = JsonDocument.Parse(
            await ready.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        using var live = await client.GetAsync("/health/live", TestContext.Current.CancellationToken);
        using var token = await client.PostAsync(
            "/oauth/token",
            new FormUrlEncodedContent([]),
            TestContext.Current.CancellationToken);
        using var tokenBody = JsonDocument.Parse(
            await token.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, ready.StatusCode);
        Assert.Equal("not_ready", readyBody.RootElement.GetProperty("status").GetString());
        Assert.Equal(
            PlatformReadinessResult.DatabaseUnreachableReason,
            readyBody.RootElement.GetProperty("reasonCode").GetString());
        Assert.Equal(HttpStatusCode.OK, live.StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, token.StatusCode);
        Assert.Equal("temporarily_unavailable", tokenBody.RootElement.GetProperty("error").GetString());
        Assert.False(factory.Services.GetRequiredService<ITargetReadinessGate>().IsOpen);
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
            TargetLogEvents.IsRequestCompleted);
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
            TargetLogEvents.IsRequestFailed);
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
        await platform.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await request);
        await platform.CancellationObserved.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        Assert.True(platform.ObservedToken.CanBeCanceled);
        Assert.True(platform.ObservedToken.IsCancellationRequested);
        var completion = Assert.Single(
            logs.Entries,
            TargetLogEvents.IsRequestFailed);
        Assert.Equal("cancelled", completion.Properties["outcome"]);
    }

    [Fact]
    public async Task ReadinessCapsACatalogProbeThatNeverAnswers()
    {
        var platform = new RecordingPlatformProbe(PlatformReadinessResult.Ready);
        var catalog = new NeverAnsweringCatalogProbe();
        using var logs = new TestLogCollectorProvider();
        await using var application = await StartHealthApplicationAsync(platform, catalog, logs);
        using var client = application.GetTestClient();
        var stopwatch = Stopwatch.StartNew();

        using var response = await client.GetAsync(
            "/health/ready",
            TestContext.Current.CancellationToken);
        stopwatch.Stop();

        await AssertReadyWithIncompatibleCatalogAsync(response);
        Assert.True(catalog.ObservedToken.IsCancellationRequested);
        Assert.InRange(
            stopwatch.Elapsed,
            TargetHealthEndpoints.CatalogObservationTimeout - TimeSpan.FromMilliseconds(250),
            ReadinessDeadline);
    }

    [Fact]
    public async Task ReadinessAnswersWithinTheCapForAnUnroutableLegacyHost()
    {
        var platform = new RecordingPlatformProbe(PlatformReadinessResult.Ready);
        using var logs = new TestLogCollectorProvider();
        await using var application = await StartHealthApplicationAsync(
            platform,
            catalog: null,
            logs,
            new Dictionary<string, string?>
            {
                ["ConnectionStrings:Platform"] =
                    "Host=127.0.0.1;Port=1;Database=unused;Username=unused;Password=unused",
                // 10.255.255.1 is unroutable: the connection attempt hangs or fails, and
                // its own timeout is far longer than the readiness cap.
                ["ConnectionStrings:LegacyCatalog"] =
                    "Host=10.255.255.1;Port=5432;Database=legacy;Username=reader;Password=unused;Timeout=60"
            });
        using var client = application.GetTestClient();
        var stopwatch = Stopwatch.StartNew();

        using var response = await client.GetAsync(
            "/health/ready",
            TestContext.Current.CancellationToken);
        stopwatch.Stop();

        await AssertReadyWithIncompatibleCatalogAsync(response);
        Assert.True(
            stopwatch.Elapsed < ReadinessDeadline,
            $"Readiness took {stopwatch.Elapsed}.");
    }

    // Comfortably inside Compose's 5 s healthcheck timeout.
    private static readonly TimeSpan ReadinessDeadline = TimeSpan.FromSeconds(4);

    private static async Task AssertReadyWithIncompatibleCatalogAsync(HttpResponseMessage response)
    {
        var responseBody = await response.Content.ReadAsStringAsync(
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(responseBody);
        var root = document.RootElement;
        AssertFixedReadinessShape(root);
        Assert.Equal("ready", root.GetProperty("status").GetString());
        Assert.Equal("incompatible", root.GetProperty("catalog").GetProperty("state").GetString());
        Assert.Equal(JsonValueKind.Null, root.GetProperty("reasonCode").ValueKind);
    }

    private static async Task<WebApplication> StartHealthApplicationAsync(
        IPlatformReadinessProbe platform,
        ICatalogStateProbe? catalog,
        TestLogCollectorProvider logs,
        IReadOnlyDictionary<string, string?>? persistenceSettings = null)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = Environments.Production
        });
        builder.WebHost.UseTestServer();
        builder.Logging.AddTargetJsonConsole();
        builder.Logging.ClearProviders();
        builder.Logging.AddProvider(logs);
        if (persistenceSettings is not null)
        {
            // The real catalog probe over the real persistence registrations.
            builder.Configuration.AddInMemoryCollection(persistenceSettings);
            builder.Services.AddTargetPersistence(builder.Configuration, TargetRuntimeMode.Web);
            builder.Services.AddFeatureModules();

            // This host skips the gate pipeline, so WebApplication adds an ungated
            // UseAuthentication and OpenIddict builds its options on the first request.
            // Production gates authentication; here test keys stand in for the audit.
            Accounts.Provider.ProviderTestCredentials.Publish(builder.Services, new EphemeralDataProtectionProvider());
        }

        builder.Services.AddSingleton(platform);
        if (catalog is not null)
        {
            builder.Services.AddSingleton(catalog);
        }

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

    private sealed class NeverAnsweringCatalogProbe : ICatalogStateProbe
    {
        public CancellationToken ObservedToken { get; private set; }

        public Task<CatalogStateResult> ObserveAsync(CancellationToken cancellationToken)
        {
            // Ignores its token, like a connection attempt that cannot be interrupted.
            ObservedToken = cancellationToken;
            return new TaskCompletionSource<CatalogStateResult>().Task;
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
