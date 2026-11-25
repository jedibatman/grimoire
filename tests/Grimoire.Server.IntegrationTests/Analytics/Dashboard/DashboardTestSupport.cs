using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.Features.Accounts.Internal.Mail;
using Grimoire.Server.Features.Analytics.Internal.Capture;
using Grimoire.Server.Features.Analytics.Internal.Http.Dashboard;
using Grimoire.Server.Features.Analytics.Internal.Persistence;
using Grimoire.Server.IntegrationTests.Accounts;
using Grimoire.Server.IntegrationTests.Accounts.Provider;
using Grimoire.Server.IntegrationTests.Diagnostics;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Grimoire.Server.IntegrationTests.Analytics.Dashboards;

/// <summary>The PostgreSQL collection and container the dashboard tests share.</summary>
[CollectionDefinition(Name)]
public sealed class AnalyticsDashboardPostgreSqlTestGroup : ICollectionFixture<PostgreSqlFixture>
{
    public const string Name = "analytics-dashboard-postgresql";
}

/// <summary>
/// The system clock, moved forward past midnight UTC when fewer than fifteen minutes of the
/// day remain, so the current UTC date stays fixed for the length of a test.
/// </summary>
internal sealed class DashboardClock : TimeProvider
{
    private static readonly TimeSpan Margin = TimeSpan.FromMinutes(15);

    private readonly TimeSpan _offset;

    public DashboardClock()
    {
        var now = System.GetUtcNow();
        var untilMidnight = now.UtcDateTime.Date.AddDays(1) - now.UtcDateTime;
        _offset = untilMidnight < Margin ? untilMidnight + Margin : TimeSpan.Zero;
    }

    public DateOnly Today => DateOnly.FromDateTime(GetUtcNow().UtcDateTime);

    /// <summary>Now, truncated to whole seconds as the stored timestamps are.</summary>
    public DateTimeOffset NowSeconds
    {
        get
        {
            var now = GetUtcNow();
            return new DateTimeOffset(now.UtcTicks - (now.UtcTicks % TimeSpan.TicksPerSecond), TimeSpan.Zero);
        }
    }

    public override DateTimeOffset GetUtcNow() => System.GetUtcNow() + _offset;
}

/// <summary>One seeded snapshot position.</summary>
internal sealed record SeedPosition(
    string Name,
    string ValuationStatus,
    decimal? EstimatedValueUsd,
    int CopyCount = 1,
    string? SetCode = "tst",
    string? CollectorNumber = "1",
    string Finish = "nonfoil",
    string Condition = "near_mint",
    string? Notes = null)
{
    /// <summary>A stable key per name, shaped as the real keys are (64 lowercase hex digits).</summary>
    public string PositionKey => KeyFor(Name);

    public static string KeyFor(string name) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(name)));

    public static SeedPosition Priced(string name, string value, int copies = 1) =>
        new(name, "priced", decimal.Parse(value, CultureInfo.InvariantCulture), copies);

    public static SeedPosition MissingPrice(string name, int copies = 1) => new(name, "missing_price", null, copies);
}

/// <summary>
/// Seeds snapshot headers and positions as the cluster administrator, with the header's
/// aggregates computed from its positions as a capture computes them.
/// </summary>
internal static class DashboardSeed
{
    /// <summary>
    /// Upserts the owner's header for <paramref name="date"/> and replaces its positions.
    /// Returns the header identifier and whether the row was inserted.
    /// </summary>
    public static async Task<(Guid Id, bool Inserted)> SnapshotAsync(
        PostgreSqlFixture fixture,
        Guid owner,
        DateOnly date,
        DateTimeOffset updatedAt,
        IReadOnlyList<SeedPosition> positions,
        CancellationToken cancellationToken,
        string source = "collection_update")
    {
        var total = positions.Aggregate(0m, static (sum, position) => position.EstimatedValueUsd is { } value ? sum + value : sum);
        await using var connection = new NpgsqlConnection(fixture.AdminConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        Guid id;
        bool inserted;
        await using (var header = new NpgsqlCommand(
            """
            INSERT INTO public.collection_value_snapshots (
                id, snapshot_date, capture_source, total_value_usd, total_copies, unique_cards, priced_groups,
                missing_finish_groups, missing_price_groups, user_id, inserted_at, updated_at)
            VALUES (@id, @date, @source, @total, @copies, @unique, @priced, @missingFinish, @missingPrice, @owner, @at, @at)
            ON CONFLICT (user_id, snapshot_date) DO UPDATE SET
                capture_source = excluded.capture_source,
                total_value_usd = excluded.total_value_usd,
                total_copies = excluded.total_copies,
                unique_cards = excluded.unique_cards,
                priced_groups = excluded.priced_groups,
                missing_finish_groups = excluded.missing_finish_groups,
                missing_price_groups = excluded.missing_price_groups,
                updated_at = excluded.updated_at
            RETURNING id, (xmax = 0) AS inserted
            """,
            connection,
            transaction))
        {
            header.Parameters.AddWithValue("id", Guid.NewGuid());
            header.Parameters.AddWithValue("date", date);
            header.Parameters.AddWithValue("source", source);
            header.Parameters.AddWithValue("total", total);
            header.Parameters.AddWithValue("copies", positions.Sum(static position => position.CopyCount));
            header.Parameters.AddWithValue("unique", positions.Count);
            header.Parameters.AddWithValue("priced", positions.Count(static position => position.ValuationStatus == "priced"));
            header.Parameters.AddWithValue("missingFinish", positions.Count(static position => position.ValuationStatus == "missing_finish"));
            header.Parameters.AddWithValue("missingPrice", positions.Count(static position => position.ValuationStatus == "missing_price"));
            header.Parameters.AddWithValue("owner", owner);
            header.Parameters.AddWithValue("at", Stored(updatedAt));
            await using var reader = await header.ExecuteReaderAsync(cancellationToken);
            Assert.True(await reader.ReadAsync(cancellationToken));
            id = reader.GetGuid(0);
            inserted = reader.GetBoolean(1);
        }

        await using (var clear = new NpgsqlCommand(
            "DELETE FROM public.collection_value_snapshot_positions WHERE snapshot_id = @id",
            connection,
            transaction))
        {
            clear.Parameters.AddWithValue("id", id);
            await clear.ExecuteNonQueryAsync(cancellationToken);
        }

        foreach (var position in positions)
        {
            await using var insert = new NpgsqlCommand(
                """
                INSERT INTO public.collection_value_snapshot_positions (
                    id, position_key, game, name, set_code, collector_number, catalog_print_id, finish, condition, notes,
                    copy_count, valuation_status, unit_price_usd, estimated_value_usd, snapshot_id, inserted_at)
                VALUES (@id, @key, 'mtg', @name, @setCode, @collectorNumber, @printId, @finish, @condition, @notes,
                        @copies, @status, @unit, @estimate, @snapshot, @at)
                """,
                connection,
                transaction);
            insert.Parameters.AddWithValue("id", Guid.NewGuid());
            insert.Parameters.AddWithValue("key", position.PositionKey);
            insert.Parameters.AddWithValue("name", position.Name);
            insert.Parameters.AddWithValue("setCode", (object?)position.SetCode ?? DBNull.Value);
            insert.Parameters.AddWithValue("collectorNumber", (object?)position.CollectorNumber ?? DBNull.Value);
            insert.Parameters.AddWithValue("printId", Guid.NewGuid());
            insert.Parameters.AddWithValue("finish", position.Finish);
            insert.Parameters.AddWithValue("condition", position.Condition);
            insert.Parameters.AddWithValue("notes", (object?)position.Notes ?? DBNull.Value);
            insert.Parameters.AddWithValue("copies", position.CopyCount);
            insert.Parameters.AddWithValue("status", position.ValuationStatus);
            insert.Parameters.AddWithValue("unit", (object?)position.EstimatedValueUsd ?? DBNull.Value);
            insert.Parameters.AddWithValue("estimate", (object?)position.EstimatedValueUsd ?? DBNull.Value);
            insert.Parameters.AddWithValue("snapshot", id);
            insert.Parameters.AddWithValue("at", Stored(updatedAt));
            await insert.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return (id, inserted);
    }

    /// <summary>A UTC instant as a <c>timestamp without time zone</c> value.</summary>
    private static DateTime Stored(DateTimeOffset instant) =>
        DateTime.SpecifyKind(instant.UtcDateTime, DateTimeKind.Unspecified);

    /// <summary>A pricing refresh with <paramref name="status"/> that finished at <paramref name="finishedAt"/>.</summary>
    public static Task PricingRefreshAsync(
        PostgreSqlFixture fixture,
        DateTimeOffset finishedAt,
        CancellationToken cancellationToken,
        string status = "completed")
    {
        var finished = finishedAt.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        var started = finishedAt.AddMinutes(-1).UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        return fixture.ExecuteAdminAsync(
            $"""
            INSERT INTO public.catalog_pricing_refreshes
                (id, game, provider, dataset_type, status, started_at, finished_at, inserted_at, updated_at)
            VALUES ('{Guid.NewGuid()}', 'mtg', 'scryfall', 'default_cards', '{status}',
                    '{started}', '{finished}', '{started}', '{finished}')
            """,
            cancellationToken);
    }

    /// <summary>A digest of every snapshot header and position, read as the cluster administrator.</summary>
    public static Task<string> DigestAsync(PostgreSqlFixture fixture, CancellationToken cancellationToken) =>
        fixture.ScalarAdminAsync<string>(
            """
            SELECT md5(concat_ws('|',
                (SELECT coalesce(string_agg(t::text, ',' ORDER BY t.id), '') FROM public.collection_value_snapshots AS t),
                (SELECT coalesce(string_agg(t::text, ',' ORDER BY t.id), '') FROM public.collection_value_snapshot_positions AS t)))
            """,
            cancellationToken);

    /// <summary>A digest of one owner's snapshot headers and positions.</summary>
    public static Task<string> OwnerDigestAsync(PostgreSqlFixture fixture, Guid owner, CancellationToken cancellationToken) =>
        fixture.ScalarAdminAsync<string>(
            $"""
            SELECT md5(concat_ws('|',
                (SELECT coalesce(string_agg(t::text, ',' ORDER BY t.id), '') FROM public.collection_value_snapshots AS t WHERE t.user_id = '{owner}'),
                (SELECT coalesce(string_agg(p::text, ',' ORDER BY p.id), '')
                 FROM public.collection_value_snapshot_positions AS p
                 JOIN public.collection_value_snapshots AS s ON s.id = p.snapshot_id
                 WHERE s.user_id = '{owner}')))
            """,
            cancellationToken);

    public static Task<long> SnapshotCountAsync(PostgreSqlFixture fixture, Guid owner, CancellationToken cancellationToken) =>
        fixture.ScalarAdminAsync<long>(
            $"SELECT count(*) FROM public.collection_value_snapshots WHERE user_id = '{owner}'",
            cancellationToken);
}

/// <summary>
/// Stands in for the capture service behind the frozen <see cref="IAnalyticsSnapshotCapture"/>
/// contract. By default it writes the owner's snapshot for the clock's current UTC date from
/// <see cref="Positions"/>, reporting <c>captured</c> only when it inserted the header.
/// <see cref="Answer"/> makes it answer that outcome and write nothing, and
/// <see cref="RefreshExisting"/> makes another capture insert the same header first, so this
/// one refreshes it. <see cref="WaitForCancellation"/> makes it wait for the caller's token and
/// then answer the <c>cancelled</c> stage, as the capture service does.
/// </summary>
internal sealed class DashboardCaptureDouble(PostgreSqlFixture fixture, DashboardClock clock) : IAnalyticsSnapshotCapture
{
    private readonly ConcurrentQueue<(Guid Owner, string Source, bool HasCompletion)> _calls = new();

    public IReadOnlyList<SeedPosition> Positions { get; set; } = [];

    public AnalyticsSnapshotCaptureOutcome? Answer { get; set; }

    public bool RefreshExisting { get; set; }

    public bool WaitForCancellation { get; set; }

    /// <summary>Completes when a capture starts.</summary>
    public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public IReadOnlyList<(Guid Owner, string Source, bool HasCompletion)> Calls => [.. _calls];

    public static AnalyticsSnapshotCaptureOutcome Failed(string stage, DateOnly date) =>
        new(AnalyticsSnapshotCaptureStatus.Failed, date, 0, stage, null);

    public static AnalyticsSnapshotCaptureOutcome Unavailable(AnalyticsState state, DateOnly date) =>
        new(AnalyticsSnapshotCaptureStatus.Unavailable, date, 0, AnalyticsCaptureStages.AnalyticsUnavailable, state);

    public async Task<AnalyticsSnapshotCaptureOutcome> CaptureAsync(
        Guid ownerId,
        string source,
        Func<System.Data.Common.DbTransaction, CancellationToken, Task>? completeJob,
        CancellationToken cancellationToken)
    {
        _calls.Enqueue((ownerId, source, completeJob is not null));
        Entered.TrySetResult();
        if (WaitForCancellation)
        {
            try
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }
            catch (OperationCanceledException)
            {
            }

            return Failed(AnalyticsCaptureStages.Cancelled, clock.Today);
        }

        if (Answer is { } answer)
        {
            return answer;
        }

        var date = clock.Today;
        if (RefreshExisting)
        {
            await DashboardSeed.SnapshotAsync(fixture, ownerId, date, clock.NowSeconds.AddMinutes(-1), Positions, cancellationToken, source);
        }

        var (_, inserted) = await DashboardSeed.SnapshotAsync(fixture, ownerId, date, clock.NowSeconds, Positions, cancellationToken, source);
        return new AnalyticsSnapshotCaptureOutcome(
            inserted ? AnalyticsSnapshotCaptureStatus.Captured : AnalyticsSnapshotCaptureStatus.Deduplicated,
            date,
            Positions.Count,
            null,
            null);
    }
}

/// <summary>
/// The real web host on a migrated fixture database, with the dashboard's load capture through
/// the application's own capture service when <c>realCapture</c> is set and otherwise through
/// <see cref="DashboardCaptureDouble"/>, a clock that keeps the UTC date fixed, a capturing
/// mailer for magic-link sign-in, the stub authorization for bearer tokens, and a log capture.
/// </summary>
internal sealed class DashboardHost : IAsyncDisposable
{
    public const string Json = "application/json";
    public const string Problem = "application/problem+json";
    public const string Path = AnalyticsDashboardEndpoints.Path;

    private readonly StubAuthorizationSession _session;

    private DashboardHost(
        PostgreSqlFixture fixture,
        GrimoireWebApplicationFactory factory,
        HttpClient client,
        CapturingAccountMailer mailer,
        StubAuthorizationSession session,
        TestLogCollectorProvider logs,
        DashboardClock clock,
        DashboardCaptureDouble capture)
    {
        Fixture = fixture;
        _session = session;
        Factory = factory;
        Client = client;
        Mailer = mailer;
        Logs = logs;
        Clock = clock;
        Capture = capture;
    }

    public PostgreSqlFixture Fixture { get; }

    public GrimoireWebApplicationFactory Factory { get; }

    public HttpClient Client { get; }

    public CapturingAccountMailer Mailer { get; }

    public TestLogCollectorProvider Logs { get; }

    public DashboardClock Clock { get; }

    public DashboardCaptureDouble Capture { get; }

    public DateOnly Today => Clock.Today;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public static async Task<DashboardHost> StartAsync(PostgreSqlFixture fixture, bool realCapture = false)
    {
        await fixture.ResetAsync(Cancellation);
        await fixture.MigrateAsync(Cancellation);

        var clock = new DashboardClock();
        var capture = new DashboardCaptureDouble(fixture, clock);
        var mailer = new CapturingAccountMailer();
        var session = new StubAuthorizationSession();
        var logs = new TestLogCollectorProvider();
        var factory = new GrimoireWebApplicationFactory(
            fixture.WebConnectionString,
            new Dictionary<string, string?> { ["Platform:ReadinessPollInterval"] = "00:00:00.100" },
            builder =>
            {
                builder.UseEnvironment(Environments.Development);
                builder.ConfigureLogging(logging => logging.AddProvider(logs));
                builder.ConfigureTestServices(services =>
                {
                    services.AddSingleton<TimeProvider>(clock);
                    services.AddSingleton<IAccountMailer>(mailer);
                    ProviderFlowTestSupport.UseStubAuthorization(services, session);
                    if (!realCapture)
                    {
                        services.RemoveAll<IAnalyticsSnapshotCapture>();
                        services.AddSingleton<IAnalyticsSnapshotCapture>(capture);
                    }
                });
            });
        var client = factory.CreateRawClient();
        await AccountTestHosts.WaitUntilReadyAsync(client, Cancellation);
        return new DashboardHost(fixture, factory, client, mailer, session, logs, clock, capture);
    }

    /// <summary>A browser signed in by magic link as a new user with the given access.</summary>
    public async Task<(AccountBrowser Browser, Guid UserId)> SignInAsync(
        string email,
        string tier = ProductTiers.Premium,
        bool administrator = false,
        string? preferredLocale = null)
    {
        var browser = new AccountBrowser(Client);
        var userId = await browser.SignInAsync(Mailer, email, Cancellation);
        await SetAccessAsync(userId, tier, administrator);
        if (preferredLocale is not null)
        {
            await Fixture.ExecuteAdminAsync(
                $"UPDATE public.users SET preferred_locale = '{preferredLocale}' WHERE id = '{userId}'",
                Cancellation);
        }

        return (browser, userId);
    }

    public Task SetAccessAsync(Guid userId, string tier, bool administrator = false) =>
        Fixture.ExecuteAdminAsync(
            $"UPDATE public.users SET is_admin = {(administrator ? "true" : "false")}, product_tier = '{tier}' WHERE id = '{userId}'",
            Cancellation);

    /// <summary>A user that never signed in.</summary>
    public Task<Guid> CreateUserAsync(string email) =>
        ProviderFlowTestSupport.CreateUserAsync(Fixture, email, Cancellation);

    /// <summary>A bearer access token for <paramref name="userId"/> through the documentation client.</summary>
    public async Task<string> BearerTokenAsync(Guid userId)
    {
        _session.UserId = userId;
        var tokens = await ProviderFlowTestSupport.RunAuthorizationCodeFlowAsync(
            Client,
            ProviderAuthorizationRequest.ForDocumentationClient("openid profile email"),
            Cancellation);
        return tokens.AccessToken;
    }

    public Task<(Guid Id, bool Inserted)> SeedAsync(
        Guid owner,
        DateOnly date,
        IReadOnlyList<SeedPosition> positions,
        DateTimeOffset? updatedAt = null) =>
        DashboardSeed.SnapshotAsync(
            Fixture,
            owner,
            date,
            updatedAt ?? new DateTimeOffset(date.ToDateTime(new TimeOnly(10, 0)), TimeSpan.Zero),
            positions,
            Cancellation);

    public Task<string> DigestAsync() => DashboardSeed.DigestAsync(Fixture, Cancellation);

    /// <summary>
    /// The dashboard load as the SPA sends it: a bodyless <c>POST</c> with the session cookie,
    /// the antiforgery token, and the expected user.
    /// </summary>
    public static async Task<HttpResponseMessage> LoadAsync(
        AccountBrowser browser,
        string? body = null,
        string path = Path,
        bool antiforgery = true,
        bool expectedUser = true)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path);
        if (body is not null)
        {
            request.Content = new StringContent(body, Encoding.UTF8, Json);
        }

        if (antiforgery && browser.AntiforgeryToken is { } token)
        {
            request.Headers.Add("X-XSRF-TOKEN", token);
        }

        if (expectedUser && browser.ExpectedUser is { } expected)
        {
            request.Headers.Add("X-Grimoire-Expected-User", expected.ToString("D"));
        }

        return await browser.SendAsync(request, Cancellation);
    }

    /// <summary>A successful load's body.</summary>
    public static async Task<JsonDocument> LoadJsonAsync(AccountBrowser browser)
    {
        using var response = await LoadAsync(browser);
        return await ReadJsonAsync(response, HttpStatusCode.OK, Json);
    }

    public static async Task<JsonDocument> ReadJsonAsync(HttpResponseMessage response, HttpStatusCode status, string contentType)
    {
        var body = await response.Content.ReadAsStringAsync(Cancellation);
        Assert.True(response.StatusCode == status, $"expected {(int)status}, got {(int)response.StatusCode}: {body}");
        Assert.Equal(contentType, response.Content.Headers.ContentType?.MediaType);
        return JsonDocument.Parse(body);
    }

    /// <summary>The analytics-unavailable answer's <c>analyticsState</c>, after checking its other members.</summary>
    public static async Task<string> ReadUnavailableStateAsync(HttpResponseMessage response)
    {
        using var problem = await ReadJsonAsync(response, HttpStatusCode.ServiceUnavailable, Problem);
        var root = problem.RootElement;
        Assert.Equal("urn:grimoire:problem:analytics-unavailable", root.GetProperty("type").GetString());
        Assert.Equal("Analytics is unavailable.", root.GetProperty("title").GetString());
        Assert.Equal(503, root.GetProperty("status").GetInt32());
        Assert.Equal(
            ["analyticsState", "instance", "status", "title", "traceId", "type"],
            root.EnumerateObject().Select(static member => member.Name).Order(StringComparer.Ordinal));
        return root.GetProperty("analyticsState").GetString()!;
    }

    public static async Task<string> ReadProblemTypeAsync(HttpResponseMessage response, HttpStatusCode status)
    {
        using var problem = await ReadJsonAsync(response, status, Problem);
        return problem.RootElement.GetProperty("type").GetString()!;
    }

    /// <summary>The dashboard events (2030–2039) captured so far.</summary>
    public IReadOnlyList<CapturedLogEntry> DashboardEvents() =>
        [.. Logs.Entries.Where(static entry => entry.EventId.Id is >= 2030 and <= 2039)];

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await Factory.DisposeAsync();
        Logs.Dispose();
    }
}
