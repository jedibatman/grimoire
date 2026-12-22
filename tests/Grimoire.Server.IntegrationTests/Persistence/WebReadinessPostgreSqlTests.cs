using System.Diagnostics;
using System.Net;
using System.Text.Encodings.Web;
using System.Text.Json;
using Grimoire.Server.Features.Accounts.Internal.External;
using Grimoire.Server.Http;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.Infrastructure.Persistence.Database;
using Grimoire.Server.IntegrationTests.Accounts.Provider;
using Grimoire.Server.IntegrationTests.Diagnostics;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Grimoire.Server.IntegrationTests.Persistence;

/// <summary>
/// The web process's readiness gate against a real database: it starts not-ready and
/// keeps the identity surface closed while the database is pending, opens without a
/// restart once <c>migrate</c> finishes, and refuses a database that fails the guard.
/// </summary>
[Collection(PersistencePostgreSqlTestGroup.Name)]
public sealed class WebReadinessPostgreSqlTests(PostgreSqlFixture fixture)
{
    private const string CountingScheme = "Counting";
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(20);

    [Fact]
    public async Task PendingDatabaseKeepsIdentityClosedAndOpensAfterMigrateWithoutARestart()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(cancellationToken);
        var logs = new TestLogCollectorProvider();
        var authentication = new AuthenticationCounter();
        var handlers = new HandlerResolutionCounter();
        var session = new StubAuthorizationSession();
        await using var factory = CreateFactory(logs, builder =>
        {
            // One upstream provider, so its OpenID Connect scheme exists to be counted.
            builder.UseSetting("Identity:ExternalProviders:probe:Authority", "https://upstream.example.test");
            builder.UseSetting("Identity:ExternalProviders:probe:ClientId", "probe-client");
            builder.UseSetting("Identity:ExternalProviders:probe:ClientSecret", "probe-secret");
            builder.UseSetting("Identity:ExternalProviders:probe:Label", "Probe");
            builder.ConfigureTestServices(services =>
            {
                services.AddSingleton(authentication);
                services
                    .AddAuthentication()
                    .AddScheme<AuthenticationSchemeOptions, CountingAuthenticationHandler>(CountingScheme, null);
                services.PostConfigure<AuthenticationOptions>(static options =>
                    options.DefaultAuthenticateScheme = CountingScheme);

                // Every authenticate, challenge, forbid, and request-handler call resolves
                // its handler here first, so a count of zero proves none reached one.
                services.AddScoped<AuthenticationHandlerProvider>();
                services.Replace(ServiceDescriptor.Scoped<IAuthenticationHandlerProvider>(provider =>
                    new CountingHandlerProvider(provider.GetRequiredService<AuthenticationHandlerProvider>(), handlers)));
                ProviderFlowTestSupport.UseStubAuthorization(services, session);
            });
        });
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var monitor = factory.Services.GetRequiredService<ReadinessMonitor>();

        Assert.Equal(DatabaseGuard.MarkerMissingPendingReason, monitor.Current.Reason);
        using (var ready = await client.GetAsync("/health/ready", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.ServiceUnavailable, ready.StatusCode);
            using var body = await ReadJsonAsync(ready, cancellationToken);
            Assert.Equal("not_ready", body.RootElement.GetProperty("status").GetString());
        }

        var before = await fixture.DumpDatabaseAsync(cancellationToken);
        await AssertIdentitySurfaceClosedAsync(client, cancellationToken);
        using (var shell = await client.GetAsync("/", cancellationToken))
        {
            Assert.True((int)shell.StatusCode < 500, shell.StatusCode.ToString());
        }

        Assert.Equal(before, await fixture.DumpDatabaseAsync(cancellationToken));

        // Every provider and upstream path is closed too, before any handler is resolved.
        await AssertProtocolSurfaceClosedAsync(client, cancellationToken);

        // The authentication middleware never ran while the gate was closed, and no
        // authenticate, challenge, or forbid call reached an OpenIddict or upstream
        // OpenID Connect handler.
        Assert.Equal(0, authentication.Count);
        Assert.Equal(0, handlers.ProtocolResolutions);

        await fixture.MigrateAsync(cancellationToken);
        await WaitUntilAsync(() => factory.Services.GetRequiredService<IReadinessGate>().IsOpen, cancellationToken);

        using (var ready = await client.GetAsync("/health/ready", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
        }

        // With the gate open the provider answers: discovery, JWKS, and a token flow.
        using (var discovery = await client.GetAsync("/.well-known/openid-configuration", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, discovery.StatusCode);
            using var body = await ReadJsonAsync(discovery, cancellationToken);
            Assert.Equal("http://localhost:4100/", body.RootElement.GetProperty("issuer").GetString());
        }

        using (var jwks = await client.GetAsync("/openid/jwks", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, jwks.StatusCode);
            using var body = await ReadJsonAsync(jwks, cancellationToken);
            Assert.Single(body.RootElement.GetProperty("keys").EnumerateArray());
        }

        session.UserId = await ProviderFlowTestSupport.CreateUserAsync(fixture, "gate@example.test", cancellationToken);
        var tokens = await ProviderFlowTestSupport.RunAuthorizationCodeFlowAsync(
            client,
            ProviderAuthorizationRequest.ForDocumentationClient(),
            cancellationToken);
        Assert.NotNull(tokens.RefreshToken);
        using (var userInfo = new HttpRequestMessage(HttpMethod.Get, "/openid/userinfo"))
        {
            userInfo.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", tokens.AccessToken);
            using var response = await client.SendAsync(userInfo, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        Assert.True(authentication.Count > 0);
        Assert.True(handlers.ProtocolResolutions > 0);

        Assert.Contains(logs.Entries, static entry => entry.EventId.Id == 1206);
        Assert.Contains(logs.Entries, static entry =>
            entry.EventId.Id == 1207 &&
            entry.SearchableText.Contains(DatabaseGuard.MarkerMissingPendingReason, StringComparison.Ordinal));
        AssertNoSecrets(logs);

        // Before migrate, the Data Protection key ring could not load at host start.
        AssertKeyRingFailureRedacted(logs);
    }

    /// <summary>
    /// On an unreachable database EF Core wraps the Npgsql connection failure; the
    /// key-ring log still carries only the redacted reason.
    /// </summary>
    [Fact]
    public async Task UnreachableDatabaseKeyRingFailureIsRedacted()
    {
        var logs = new TestLogCollectorProvider();
        await using var factory = GrimoireWebApplicationFactory.Unreachable(configure: builder =>
        {
            builder.UseEnvironment(Environments.Development);
            builder.ConfigureLogging(logging => logging.AddProvider(logs));
        });
        using var client = factory.CreateClient();

        using var live = await client.GetAsync("/health/live", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, live.StatusCode);
        Assert.False(factory.Services.GetRequiredService<IReadinessGate>().IsOpen);
        AssertKeyRingFailureRedacted(logs);
        Assert.All(logs.Entries, static entry =>
            Assert.DoesNotContain("Failed to connect", entry.SearchableText, StringComparison.Ordinal));
    }

    /// <summary>
    /// The key ring's load failure is logged, and the log keeps only the redacted
    /// reason: no Npgsql text, server address, or SQL.
    /// </summary>
    private static void AssertKeyRingFailureRedacted(TestLogCollectorProvider logs)
    {
        var keyRingFailures = logs.Entries
            .Where(static entry =>
                entry.Category.StartsWith("Microsoft.AspNetCore.DataProtection", StringComparison.Ordinal) &&
                entry.Exception is not null)
            .ToArray();
        Assert.NotEmpty(keyRingFailures);
        Assert.All(keyRingFailures, static entry =>
        {
            Assert.Contains(
                "The platform Data Protection key ring could not be read (sqlState=",
                entry.Exception,
                StringComparison.Ordinal);
            Assert.DoesNotContain("Npgsql", entry.Exception, StringComparison.Ordinal);
            Assert.DoesNotContain("PostgresException", entry.Exception, StringComparison.Ordinal);
            Assert.DoesNotContain("127.0.0.1", entry.Exception, StringComparison.Ordinal);
            Assert.DoesNotContain("Failed to connect", entry.Exception, StringComparison.Ordinal);
            Assert.DoesNotContain("data_protection_keys", entry.Exception, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task HeldMigrationLockKeepsTheGateClosedUntilReleased()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(cancellationToken);
        await fixture.MigrateAsync(cancellationToken);

        // Unpooled: closing a pooled connection would keep its session advisory lock until
        // the connection is next used.
        await using var holder = new NpgsqlConnection(
            new NpgsqlConnectionStringBuilder(fixture.AdminConnectionString) { Pooling = false }.ConnectionString);
        await holder.OpenAsync(cancellationToken);
        await using (var command = new NpgsqlCommand("SELECT pg_advisory_lock(@key)", holder))
        {
            command.Parameters.AddWithValue("key", PlatformMigrationRunner.MigrationLockKey);
            await command.ExecuteScalarAsync(cancellationToken);
        }

        await using var factory = CreateFactory();
        using var client = factory.CreateClient();
        var monitor = factory.Services.GetRequiredService<ReadinessMonitor>();

        Assert.Equal(ReadinessMonitor.MigrationRunningReason, monitor.Current.Reason);
        await AssertIdentitySurfaceClosedAsync(client, cancellationToken);

        await holder.CloseAsync();
        await WaitUntilAsync(() => factory.Services.GetRequiredService<IReadinessGate>().IsOpen, cancellationToken);
    }

    /// <summary>
    /// <c>migrate</c> gives its lock back before it returns, so a readiness pass right after
    /// it opens the gate. Closing the lock connection is not enough: PostgreSQL ends that
    /// session on its own time. The extra step leaves the session temporary tables to drop,
    /// which it does before it would release the lock, so that wait is long enough to see.
    /// </summary>
    [Fact]
    public async Task MigrateReleasesItsLockBeforeItReturns()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(cancellationToken);
        await using var web = ServerServices.Create(RuntimeMode.Web, fixture.ServerSettings());
        var monitor = web.GetRequiredService<ReadinessMonitor>();
        Assert.Equal(ReadinessState.Pending, (await monitor.CheckNowAsync(cancellationToken)).State);

        await using var migrate = ServerServices.Create(
            RuntimeMode.Migrate,
            fixture.ServerSettings(),
            afterProduction: static services => services.AddSingleton<IMigrationStep, SlowSessionEndStep>());
        await migrate
            .GetRequiredService<IPlatformMigrationRunner>()
            .RunAsync(MigrationArguments.None, cancellationToken);

        Assert.Equal(ReadinessSnapshot.Open, await monitor.CheckNowAsync(cancellationToken));
    }

    [Fact]
    public async Task MissingCredentialStartsNotReadyAndOpensOnceMigrateProvisionsIt()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(cancellationToken);
        await fixture.MigrateAsync(cancellationToken);
        await fixture.ExecuteAdminAsync(
            "DELETE FROM grimoire_identity.credentials WHERE purpose = 'signing';",
            cancellationToken);

        await using var factory = CreateFactory();
        using var client = factory.CreateClient();

        Assert.Equal(
            Features.Accounts.Internal.AccountsReadinessCheck.CredentialsMissingReason,
            factory.Services.GetRequiredService<ReadinessMonitor>().Current.Reason);
        await AssertIdentitySurfaceClosedAsync(client, cancellationToken);

        await fixture.MigrateAsync(cancellationToken);
        await WaitUntilAsync(() => factory.Services.GetRequiredService<IReadinessGate>().IsOpen, cancellationToken);
    }

    [Fact]
    public async Task ReachableDatabaseThatFailsTheGuardRefusesStartup()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(cancellationToken);
        await fixture.ExecuteAdminAsync("CREATE TABLE public.users (id uuid PRIMARY KEY);", cancellationToken);
        var logs = new TestLogCollectorProvider();
        await using var factory = CreateFactory(logs);

        // Program reports the refusal and ends without a running host.
        var exception = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        Assert.All(Flatten(exception), static inner =>
            Assert.DoesNotContain("Password", inner.Message, StringComparison.OrdinalIgnoreCase));
        Assert.Contains(logs.Entries, static entry =>
            entry.EventId.Id == 1205 &&
            entry.SearchableText.Contains(DatabaseRefusalReasons.UnmarkedPublicSchema, StringComparison.Ordinal));
        AssertNoSecrets(logs);
    }

    /// <summary>
    /// A refusal found by a later pass stops the application, and the process exits 1
    /// with the redacted boundary event. Only a real process shows the exit code.
    /// </summary>
    [Fact]
    public async Task RefusalFoundAfterStartupExitsTheWebProcessNonZero()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(cancellationToken);
        var output = new System.Collections.Concurrent.ConcurrentQueue<string>();
        var serverAssembly = typeof(Program).Assembly.Location;
        var startInfo = new ProcessStartInfo
        {
            FileName = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet",
            WorkingDirectory = Path.GetDirectoryName(serverAssembly)!,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        startInfo.ArgumentList.Add(serverAssembly);
        startInfo.Environment["DOTNET_ENVIRONMENT"] = "Development";
        startInfo.Environment["ASPNETCORE_ENVIRONMENT"] = "Development";
        startInfo.Environment["ASPNETCORE_URLS"] = "http://127.0.0.1:0";
        startInfo.Environment["ConnectionStrings__Platform"] = fixture.WebConnectionString;
        startInfo.Environment["Platform__ReadinessPollInterval"] = "00:00:00.200";

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Server process could not be started.");
        process.OutputDataReceived += (_, line) => { if (line.Data is not null) { output.Enqueue(line.Data); } };
        process.ErrorDataReceived += (_, line) => { if (line.Data is not null) { output.Enqueue(line.Data); } };
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        try
        {
            // Started not-ready: the database has no marker yet.
            await WaitUntilAsync(
                () => output.Any(static line => line.Contains("\"EventId\":1207", StringComparison.Ordinal)),
                cancellationToken);
            Assert.False(process.HasExited);

            // A public table appears without a marker.
            await fixture.ExecuteAdminAsync("CREATE TABLE public.users (id uuid PRIMARY KEY);", cancellationToken);

            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limit.CancelAfter(WaitLimit);
            await process.WaitForExitAsync(limit.Token);
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }

        Assert.Equal(1, process.ExitCode);
        var lines = output.ToArray();
        Assert.Contains(lines, static line =>
            line.Contains("\"EventId\":1205", StringComparison.Ordinal) &&
            line.Contains(DatabaseRefusalReasons.UnmarkedPublicSchema, StringComparison.Ordinal));
        // Another reason here means the host's own stop threw after the refusal, so the
        // failure message carries every process-failure line in full.
        var processFailures = lines
            .Where(static line => line.Contains("\"EventId\":1900", StringComparison.Ordinal))
            .ToArray();
        Assert.True(
            processFailures.Any(static line => line.Contains("\"reason\":\"database_refused\"", StringComparison.Ordinal)),
            $"Expected a database_refused process failure; got: {string.Join(" | ", processFailures)}");
        Assert.DoesNotContain(lines, static line =>
            line.Contains("test-password", StringComparison.Ordinal) ||
            line.Contains("Password=", StringComparison.OrdinalIgnoreCase));
    }

    private GrimoireWebApplicationFactory CreateFactory(
        TestLogCollectorProvider? logs = null,
        Action<IWebHostBuilder>? configure = null)
    {
        return new GrimoireWebApplicationFactory(
            fixture.WebConnectionString,
            new Dictionary<string, string?>
            {
                ["Platform:ReadinessPollInterval"] = "00:00:00.100"
            },
            builder =>
            {
                builder.UseEnvironment(Environments.Development);
                if (logs is not null)
                {
                    builder.ConfigureLogging(logging => logging.AddProvider(logs));
                }

                configure?.Invoke(builder);
            });
    }

    /// <summary>
    /// Each identity path family gets its own 503 while the gate is closed, a session
    /// cookie is never read, and nothing redirects.
    /// </summary>
    private static async Task AssertIdentitySurfaceClosedAsync(HttpClient client, CancellationToken cancellationToken)
    {
        using (var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/me"))
        {
            request.Headers.Add("Cookie", "session_probe=forged-session-value");
            using var response = await client.SendAsync(request, cancellationToken);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
            Assert.False(response.Headers.Contains("Set-Cookie"));
            using var body = await ReadJsonAsync(response, cancellationToken);
            Assert.Equal(
                IdentityGate.UnavailableDetail,
                body.RootElement.GetProperty("errors").GetProperty("detail").GetString());
        }

        using (var response = await client.PostAsync(
            "/oauth/token",
            new FormUrlEncodedContent([new("grant_type", "client_credentials")]),
            cancellationToken))
        {
            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
            Assert.Contains("no-cache", response.Headers.Pragma.ToString(), StringComparison.Ordinal);
            using var body = await ReadJsonAsync(response, cancellationToken);
            Assert.Equal("temporarily_unavailable", body.RootElement.GetProperty("error").GetString());
        }

        using (var response = await client.GetAsync(
            "/openid/authorize?client_id=any&redirect_uri=https%3A%2F%2Fclient.example.test%2Fcallback&response_type=code",
            cancellationToken))
        {
            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            Assert.Null(response.Headers.Location);
            Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
            using var body = await ReadJsonAsync(response, cancellationToken);
            Assert.Equal(IdentityGate.IdentityUnavailableType, body.RootElement.GetProperty("type").GetString());
        }
    }

    /// <summary>
    /// The provider's endpoints, a bearer-token API call, and the upstream callback that
    /// the OpenID Connect handler would answer all get the gate's 503 while it is closed.
    /// </summary>
    private static async Task AssertProtocolSurfaceClosedAsync(HttpClient client, CancellationToken cancellationToken)
    {
        var requests = new List<HttpRequestMessage>
        {
            new(HttpMethod.Get, "/.well-known/openid-configuration"),
            new(HttpMethod.Get, "/openid/jwks"),
            new(HttpMethod.Get, "/openid/userinfo"),
            new(HttpMethod.Post, "/openid/userinfo"),
            new(HttpMethod.Post, "/oauth/introspect") { Content = new FormUrlEncodedContent([new("token", "probe")]) },
            new(HttpMethod.Post, "/oauth/revoke") { Content = new FormUrlEncodedContent([new("token", "probe")]) },
            new(HttpMethod.Get, "/api/v1/me"),
            new(HttpMethod.Get, "/auth/probe/callback?code=probe&state=probe")
        };
        foreach (var request in requests)
        {
            using (request)
            {
                request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", "probe-token");
                using var response = await client.SendAsync(request, cancellationToken);
                Assert.True(
                    response.StatusCode == HttpStatusCode.ServiceUnavailable,
                    $"{request.Method} {request.RequestUri}: {(int)response.StatusCode}");
                Assert.Null(response.Headers.Location);
            }
        }
    }

    private static async Task<JsonDocument> ReadJsonAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
    }

    private static async Task WaitUntilAsync(Func<bool> condition, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(WaitLimit);
        while (!condition())
        {
            await Task.Delay(TimeSpan.FromMilliseconds(50), limit.Token);
        }
    }

    private static void AssertNoSecrets(TestLogCollectorProvider logs)
    {
        Assert.All(logs.Entries, static entry =>
        {
            Assert.DoesNotContain("Password=", entry.SearchableText, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("test-password", entry.SearchableText, StringComparison.Ordinal);
            Assert.DoesNotContain("PRIVATE KEY", entry.SearchableText, StringComparison.Ordinal);
        });
    }

    private static IEnumerable<Exception> Flatten(Exception exception)
    {
        var pending = new Stack<Exception>([exception]);
        while (pending.Count > 0)
        {
            var current = pending.Pop();
            yield return current;
            if (current is AggregateException aggregate)
            {
                foreach (var inner in aggregate.InnerExceptions)
                {
                    pending.Push(inner);
                }
            }
            else if (current.InnerException is not null)
            {
                pending.Push(current.InnerException);
            }
        }
    }

    private sealed class AuthenticationCounter
    {
        private int _count;

        public int Count => Volatile.Read(ref _count);

        public void Increment() => Interlocked.Increment(ref _count);
    }

    /// <summary>Counts handler resolutions for OpenIddict and upstream OpenID Connect schemes.</summary>
    private sealed class HandlerResolutionCounter
    {
        private int _protocolResolutions;

        public int ProtocolResolutions => Volatile.Read(ref _protocolResolutions);

        public void Record(string scheme)
        {
            if (scheme.StartsWith("OpenIddict.", StringComparison.Ordinal) ||
                scheme.StartsWith(ExternalAuthentication.SchemePrefix, StringComparison.Ordinal))
            {
                Interlocked.Increment(ref _protocolResolutions);
            }
        }
    }

    private sealed class CountingHandlerProvider(
        IAuthenticationHandlerProvider inner,
        HandlerResolutionCounter counter) : IAuthenticationHandlerProvider
    {
        public Task<IAuthenticationHandler?> GetHandlerAsync(HttpContext context, string authenticationScheme)
        {
            counter.Record(authenticationScheme);
            return inner.GetHandlerAsync(context, authenticationScheme);
        }
    }

    /// <summary>Counts every authentication the middleware runs, and authenticates no one.</summary>
    private sealed class CountingAuthenticationHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder,
        AuthenticationCounter counter) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            counter.Increment();
            return Task.FromResult(AuthenticateResult.NoResult());
        }
    }

    /// <summary>A last step that makes the lock connection's session slow to end.</summary>
    private sealed class SlowSessionEndStep : IMigrationStep
    {
        public int Order => int.MaxValue;

        public IReadOnlyList<PrivilegeFact> PrivilegeFacts => [];

        public Task PreflightAsync(MigrationRun run, CancellationToken cancellationToken) => Task.CompletedTask;

        public async Task RunAsync(MigrationRun run, CancellationToken cancellationToken)
        {
            await using var command = new NpgsqlCommand(
                """
                DO $$
                BEGIN
                    FOR number IN 1..1000 LOOP
                        EXECUTE format('CREATE TEMPORARY TABLE slow_session_end_%s (id integer)', number);
                    END LOOP;
                END
                $$;
                """,
                run.LockConnection);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        public IReadOnlyList<string> GrantStatements(string quotedWebRole) => [];
    }
}
