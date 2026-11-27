using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.Features.Analytics.Internal.Http.Usage;
using Grimoire.Server.Features.Analytics.Internal.Jobs;
using Grimoire.Server.Features.Analytics.Internal.Persistence;
using Grimoire.Server.Features.Analytics.Internal.Usage;
using Grimoire.Server.IntegrationTests.Accounts;
using Grimoire.Server.IntegrationTests.Analytics.Entitlement;
using Grimoire.Server.IntegrationTests.Analytics.ProductEvents;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Grimoire.Server.IntegrationTests.Analytics.Usage;

/// <summary>The usage lane's own PostgreSQL collection and container.</summary>
[CollectionDefinition(Name)]
public sealed class AnalyticsUsagePostgreSqlTestGroup : ICollectionFixture<PostgreSqlFixture>
{
    public const string Name = "analytics-usage-postgresql";
}

/// <summary>
/// <c>GET /app-api/admin/analytics/usage</c> on the real web host and PostgreSQL 16: both
/// sources with their windowed counts and all-time recent rows, the merged feed, the retry
/// counts, a source that fails or runs over 250 ms degrading alone, the policy, and the closed
/// gate. No answer carries a user identity or a metadata value.
/// </summary>
[Collection(AnalyticsUsagePostgreSqlTestGroup.Name)]
public sealed class UsageHttpPostgreSqlTests(PostgreSqlFixture fixture)
{
    private const string Json = AnalyticsRoutesHost.Json;
    private const string SecretCardId = "5d4c3b2a-1f0e-4d9c-8b7a-6e5f4d3c2b1a";

    private static readonly DateTime Now = TruncatedUtcNow();

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    /// <summary>
    /// Events and snapshots this week: each source answers <c>ok</c> with its window count,
    /// distinct users, and latest time, its eight newest rows newest first, and the feed merges
    /// both newest first, taking 8, each row carrying only the shape its source names.
    /// </summary>
    [Fact]
    public async Task ShowsRecentUsageFromBothSources()
    {
        await using var host = await StartWithLongBudgetAsync();
        var (administrator, administratorId) = await host.SignInAsync("usage.admin@example.test", administrator: true);
        var first = await host.CreateUserAsync("usage.first@example.test");
        var second = await host.CreateUserAsync("usage.second@example.test");
        var third = await host.CreateUserAsync("usage.third@example.test");

        for (var index = 1; index <= 10; index++)
        {
            await InsertEventAsync(
                host,
                index <= 6 ? first : second,
                Now.AddMinutes(-10 * index),
                surface: index % 2 == 0 ? "card_show" : "collection_index");
        }

        await InsertEventAsync(host, third, Now.AddDays(-10));
        await InsertSnapshotAsync(host, first, Now.AddMinutes(-5), totalValue: "12.50");
        await InsertSnapshotAsync(host, second, Now.AddMinutes(-25), totalValue: "0");
        await InsertSnapshotAsync(host, third, Now.AddDays(-2), totalValue: "1234.5678");
        await InsertSnapshotAsync(host, first, Now.AddDays(-9), totalValue: "3.00");

        using var response = await AnalyticsRoutesHost.GetUsageAsync(administrator);
        var text = await response.Content.ReadAsStringAsync(Cancellation);
        using var usage = ReadUsage(response, text);
        var root = usage.RootElement;

        Assert.Equal(["productEvents", "analyticsSnapshots", "recentActivity"], root.EnumerateObject().Select(static member => member.Name));

        var events = root.GetProperty("productEvents");
        Assert.Equal(["status", "count", "distinctUsers", "latestAt", "recent"], events.EnumerateObject().Select(static member => member.Name));
        Assert.Equal("ok", events.GetProperty("status").GetString());
        Assert.Equal(10, events.GetProperty("count").GetInt32());
        Assert.Equal(2, events.GetProperty("distinctUsers").GetInt32());
        Assert.Equal(Utc(Now.AddMinutes(-10)), events.GetProperty("latestAt").GetDateTimeOffset());
        var recentEvents = events.GetProperty("recent").EnumerateArray().ToArray();
        Assert.Equal(
            Enumerable.Range(1, 8).Select(static index => Utc(Now.AddMinutes(-10 * index))),
            recentEvents.Select(static row => row.GetProperty("occurredAt").GetDateTimeOffset()));
        Assert.Equal(
            ["eventName", "surface", "deviceClass", "acquisitionContext", "valueIntent", "occurredAt"],
            recentEvents[0].EnumerateObject().Select(static member => member.Name));
        Assert.Equal("value_surface_engaged", recentEvents[0].GetProperty("eventName").GetString());
        Assert.Equal("collection_index", recentEvents[0].GetProperty("surface").GetString());
        Assert.Equal("card_show", recentEvents[1].GetProperty("surface").GetString());
        Assert.Equal("desktop", recentEvents[0].GetProperty("deviceClass").GetString());
        Assert.Equal(JsonValueKind.Null, recentEvents[0].GetProperty("acquisitionContext").ValueKind);
        Assert.Equal("card_detail", recentEvents[0].GetProperty("valueIntent").GetString());

        var snapshots = root.GetProperty("analyticsSnapshots");
        Assert.Equal(
            ["status", "count", "distinctUsers", "latestAt", "recent", "captureRetries"],
            snapshots.EnumerateObject().Select(static member => member.Name));
        Assert.Equal("ok", snapshots.GetProperty("status").GetString());
        Assert.Equal(3, snapshots.GetProperty("count").GetInt32());
        Assert.Equal(3, snapshots.GetProperty("distinctUsers").GetInt32());
        Assert.Equal(Utc(Now.AddMinutes(-5)), snapshots.GetProperty("latestAt").GetDateTimeOffset());
        var recentSnapshots = snapshots.GetProperty("recent").EnumerateArray().ToArray();
        Assert.Equal(
            [Utc(Now.AddMinutes(-5)), Utc(Now.AddMinutes(-25)), Utc(Now.AddDays(-2)), Utc(Now.AddDays(-9))],
            recentSnapshots.Select(static row => row.GetProperty("occurredAt").GetDateTimeOffset()));
        Assert.Equal(
            ["captureSource", "snapshotDate", "uniqueCards", "pricedGroups", "missingPriceGroups", "totalValueUsd", "occurredAt"],
            recentSnapshots[0].EnumerateObject().Select(static member => member.Name));
        Assert.Equal("collection_update", recentSnapshots[0].GetProperty("captureSource").GetString());
        Assert.Equal(DateOnly.FromDateTime(Now.AddMinutes(-5)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), recentSnapshots[0].GetProperty("snapshotDate").GetString());
        Assert.Equal(5, recentSnapshots[0].GetProperty("uniqueCards").GetInt32());
        Assert.Equal(4, recentSnapshots[0].GetProperty("pricedGroups").GetInt32());
        Assert.Equal(1, recentSnapshots[0].GetProperty("missingPriceGroups").GetInt32());
        Assert.Equal(["12.50", "0", "1234.5678", "3.00"], recentSnapshots.Select(static row => row.GetProperty("totalValueUsd").GetString()));
        Assert.Equal(0, snapshots.GetProperty("captureRetries").GetProperty("waiting").GetInt32());
        Assert.Equal(0, snapshots.GetProperty("captureRetries").GetProperty("abandoned").GetInt32());

        var activity = root.GetProperty("recentActivity").EnumerateArray().ToArray();
        Assert.Equal(
            ["analytics_snapshot", "product_event", "product_event", "analytics_snapshot", "product_event", "product_event", "product_event", "product_event"],
            activity.Select(static row => row.GetProperty("source").GetString()));
        Assert.Equal(
            [-5, -10, -20, -25, -30, -40, -50, -60],
            activity.Select(static row => (int)(row.GetProperty("occurredAt").GetDateTimeOffset() - Utc(Now)).TotalMinutes));
        Assert.All(activity, static row =>
        {
            var isEvent = row.GetProperty("source").GetString() == "product_event";
            Assert.Equal(isEvent ? JsonValueKind.Object : JsonValueKind.Null, row.GetProperty("productEvent").ValueKind);
            Assert.Equal(isEvent ? JsonValueKind.Null : JsonValueKind.Object, row.GetProperty("analyticsSnapshot").ValueKind);
            var shape = row.GetProperty(isEvent ? "productEvent" : "analyticsSnapshot");
            Assert.Equal(row.GetProperty("occurredAt").GetDateTimeOffset(), shape.GetProperty("occurredAt").GetDateTimeOffset());
        });

        foreach (var hidden in new[] { first, second, third, administratorId })
        {
            Assert.DoesNotContain(hidden.ToString("D"), text, StringComparison.OrdinalIgnoreCase);
        }

        Assert.DoesNotContain(SecretCardId, text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("userId", text, StringComparison.Ordinal);
        Assert.DoesNotContain("metadata", text, StringComparison.Ordinal);
        Assert.Empty(host.Events(2060));
    }

    /// <summary>
    /// When the newest event and snapshot are ten days old, both window counts are zero with no
    /// latest time, and the recent lists and the feed still show them.
    /// </summary>
    [Fact]
    public async Task ListsActivityOlderThanTheWindow()
    {
        await using var host = await StartWithLongBudgetAsync();
        var (administrator, _) = await host.SignInAsync("usage.old.admin@example.test", administrator: true);
        var owner = await host.CreateUserAsync("usage.old@example.test");
        await InsertEventAsync(host, owner, Now.AddDays(-10));
        await InsertSnapshotAsync(host, owner, Now.AddDays(-10).AddHours(-1), totalValue: "7.25");

        using var response = await AnalyticsRoutesHost.GetUsageAsync(administrator);
        using var usage = ReadUsage(response, await response.Content.ReadAsStringAsync(Cancellation));
        var root = usage.RootElement;

        foreach (var section in new[] { "productEvents", "analyticsSnapshots" })
        {
            var source = root.GetProperty(section);
            Assert.Equal("ok", source.GetProperty("status").GetString());
            Assert.Equal(0, source.GetProperty("count").GetInt32());
            Assert.Equal(0, source.GetProperty("distinctUsers").GetInt32());
            Assert.Equal(JsonValueKind.Null, source.GetProperty("latestAt").ValueKind);
            Assert.Single(source.GetProperty("recent").EnumerateArray());
        }

        Assert.Equal(
            Utc(Now.AddDays(-10)),
            root.GetProperty("productEvents").GetProperty("recent")[0].GetProperty("occurredAt").GetDateTimeOffset());
        Assert.Equal(
            ["product_event", "analytics_snapshot"],
            root.GetProperty("recentActivity").EnumerateArray().Select(static row => row.GetProperty("source").GetString()));
    }

    /// <summary>
    /// Rows with equal times list by identifier descending within each source, and in the feed
    /// an event and a snapshot at the same time keep the events first.
    /// </summary>
    [Fact]
    public async Task OrdersEqualTimesByIdentifierDescending()
    {
        await using var host = await StartWithLongBudgetAsync();
        var (administrator, _) = await host.SignInAsync("usage.ties.admin@example.test", administrator: true);
        var owner = await host.CreateUserAsync("usage.ties@example.test");
        var at = Stored(Now.AddMinutes(-3));
        await host.ExecuteAsync($"""
            INSERT INTO public.product_events
                (id, event_name, surface, device_class, metadata, user_id, inserted_at)
            VALUES ('00000000-0000-4000-8000-000000000001', 'value_surface_engaged', 'collection_index', 'mobile', '{"{}"}'::jsonb, '{owner}', '{at}'),
                   ('00000000-0000-4000-8000-000000000003', 'value_surface_engaged', 'card_show', 'mobile', '{"{}"}'::jsonb, '{owner}', '{at}'),
                   ('00000000-0000-4000-8000-000000000002', 'pack_set_selected', 'catalog_index', 'mobile', '{"{}"}'::jsonb, '{owner}', '{at}');
            INSERT INTO public.collection_value_snapshots
                (id, snapshot_date, capture_source, total_value_usd, user_id, inserted_at, updated_at)
            VALUES ('00000000-0000-4000-8000-00000000000a', '2026-01-01', 'collection_create', 1, '{owner}', '{at}', '{at}'),
                   ('00000000-0000-4000-8000-00000000000c', '2026-01-03', 'collection_delete', 3, '{owner}', '{at}', '{at}'),
                   ('00000000-0000-4000-8000-00000000000b', '2026-01-02', 'analytics_page', 2, '{owner}', '{at}', '{at}');
            """);

        using var response = await AnalyticsRoutesHost.GetUsageAsync(administrator);
        using var usage = ReadUsage(response, await response.Content.ReadAsStringAsync(Cancellation));
        var root = usage.RootElement;

        Assert.Equal(
            ["card_show", "catalog_index", "collection_index"],
            root.GetProperty("productEvents").GetProperty("recent").EnumerateArray().Select(static row => row.GetProperty("surface").GetString()));
        Assert.Equal(
            ["collection_delete", "analytics_page", "collection_create"],
            root.GetProperty("analyticsSnapshots").GetProperty("recent").EnumerateArray().Select(static row => row.GetProperty("captureSource").GetString()));
        Assert.Equal(
            ["product_event", "product_event", "product_event", "analytics_snapshot", "analytics_snapshot", "analytics_snapshot"],
            root.GetProperty("recentActivity").EnumerateArray().Select(static row => row.GetProperty("source").GetString()));
    }

    /// <summary>
    /// <c>waiting</c> counts the snapshot retry jobs that are available, scheduled, or
    /// retryable, and <c>abandoned</c> the discarded ones; other states and other kinds count
    /// in neither.
    /// </summary>
    [Fact]
    public async Task CountsWaitingAndAbandonedRetries()
    {
        await using var host = await StartWithLongBudgetAsync();
        var (administrator, _) = await host.SignInAsync("usage.jobs.admin@example.test", administrator: true);

        foreach (var state in new[] { "available", "scheduled", "retryable", "retryable", "discarded", "completed", "cancelled", "executing" })
        {
            await InsertJobAsync(host, AnalyticsSnapshotCaptureJobs.KindName, state);
        }

        await InsertJobAsync(host, "operations.job_prune", "discarded");
        await InsertJobAsync(host, "operations.job_prune", "retryable");

        using var response = await AnalyticsRoutesHost.GetUsageAsync(administrator);
        using var usage = ReadUsage(response, await response.Content.ReadAsStringAsync(Cancellation));
        var retries = usage.RootElement.GetProperty("analyticsSnapshots").GetProperty("captureRetries");

        Assert.Equal(["waiting", "abandoned"], retries.EnumerateObject().Select(static member => member.Name));
        Assert.Equal(4, retries.GetProperty("waiting").GetInt32());
        Assert.Equal(1, retries.GetProperty("abandoned").GetInt32());
    }

    /// <summary>
    /// One retryable and one discarded snapshot retry job report one waiting and one abandoned
    /// retry, as the spec's scenario states.
    /// </summary>
    [Fact]
    public async Task ReportsOneWaitingAndOneAbandonedRetry()
    {
        await using var host = await StartWithLongBudgetAsync();
        var (administrator, _) = await host.SignInAsync("usage.retry.admin@example.test", administrator: true);
        await InsertJobAsync(host, AnalyticsSnapshotCaptureJobs.KindName, "retryable");
        await InsertJobAsync(host, AnalyticsSnapshotCaptureJobs.KindName, "discarded");

        using var response = await AnalyticsRoutesHost.GetUsageAsync(administrator);
        using var usage = ReadUsage(response, await response.Content.ReadAsStringAsync(Cancellation));
        var retries = usage.RootElement.GetProperty("analyticsSnapshots").GetProperty("captureRetries");

        Assert.Equal(1, retries.GetProperty("waiting").GetInt32());
        Assert.Equal(1, retries.GetProperty("abandoned").GetInt32());
    }

    /// <summary>
    /// A source that throws answers <c>error</c> with zeroed fields and no rows and is logged
    /// by name as failed, while the other source, its retry counts included, and its feed rows
    /// still answer.
    /// </summary>
    [Theory]
    [InlineData("productEvents")]
    [InlineData("analyticsSnapshots")]
    public async Task DegradesAFailingSourceAlone(string failing)
    {
        await using var host = await StartWithLongBudgetAsync(services => Replace(services, failing, new ThrowingSource()));
        var (administrator, _) = await host.SignInAsync("usage.failing.admin@example.test", administrator: true);
        await SeedOneOfEachAsync(host);

        using var response = await AnalyticsRoutesHost.GetUsageAsync(administrator);
        using var usage = ReadUsage(response, await response.Content.ReadAsStringAsync(Cancellation));

        AssertDegradedAlone(usage.RootElement, failing);
        var failure = Assert.Single(host.Events(2060));
        Assert.Equal(failing == "productEvents" ? "product_events" : "analytics_snapshots", failure.Properties["source"]);
        Assert.Equal("failed", failure.Properties["outcome"]);
    }

    /// <summary>
    /// A source that does not answer within 250 ms, whether or not it honours cancellation, is
    /// abandoned and answered as <c>error</c> without holding the response, and logged by name
    /// as timed out; a cooperative source sees its token cancelled. The other source is an
    /// in-memory stub, so the real bound races only the slow source.
    /// </summary>
    [Theory]
    [InlineData("productEvents", true)]
    [InlineData("productEvents", false)]
    [InlineData("analyticsSnapshots", true)]
    [InlineData("analyticsSnapshots", false)]
    public async Task DegradesASourceThatRunsOverTheBound(string slow, bool honoursCancellation)
    {
        var source = new SlowSource(honoursCancellation);
        await using var host = await AnalyticsRoutesHost.StartAsync(
            fixture,
            configure: services =>
            {
                Replace(services, slow, source);
                Replace(services, slow == "productEvents" ? "analyticsSnapshots" : "productEvents", new ReadySource());
            });
        var (administrator, _) = await host.SignInAsync("usage.slow.admin@example.test", administrator: true);

        var stopwatch = Stopwatch.StartNew();
        using var response = await AnalyticsRoutesHost.GetUsageAsync(administrator);
        stopwatch.Stop();
        using var usage = ReadUsage(response, await response.Content.ReadAsStringAsync(Cancellation));

        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(3), $"the usage answer took {stopwatch.Elapsed}");
        AssertDegradedAlone(usage.RootElement, slow);
        var failure = Assert.Single(host.Events(2060));
        Assert.Equal(slow == "productEvents" ? "product_events" : "analytics_snapshots", failure.Properties["source"]);
        Assert.Equal("timed_out", failure.Properties["outcome"]);
        // A timer may fire a fraction of a millisecond before the stopwatch reads 250.
        Assert.True((double)failure.Properties["elapsedMs"]! >= 240, $"timed out after {failure.Properties["elapsedMs"]} ms");
        if (honoursCancellation)
        {
            await source.Cancelled.Task.WaitAsync(TimeSpan.FromSeconds(5), Cancellation);
        }
    }

    /// <summary>
    /// Only an internal administrator reads usage, whatever the tier: a free or premium
    /// non-administrator gets <c>403</c>, an anonymous caller and a bearer token <c>401</c>.
    /// </summary>
    [Fact]
    public async Task AdmitsOnlyInternalAdministrators()
    {
        await using var host = await StartWithLongBudgetAsync();
        var (free, _) = await host.SignInAsync("usage.free@example.test");
        var (premium, _) = await host.SignInAsync("usage.premium@example.test", tier: ProductTiers.Premium);
        var (freeAdministrator, freeAdministratorId) = await host.SignInAsync("usage.free.admin@example.test", administrator: true);
        var (premiumAdministrator, _) = await host.SignInAsync(
            "usage.premium.admin@example.test",
            administrator: true,
            tier: ProductTiers.Premium);
        var anonymous = new AccountBrowser(host.Client);
        var token = await host.BearerTokenAsync(freeAdministratorId);

        using (var response = await AnalyticsRoutesHost.GetUsageAsync(anonymous))
        {
            Assert.Equal(
                "urn:grimoire:problem:unauthenticated",
                await AnalyticsRoutesHost.ReadProblemTypeAsync(response, HttpStatusCode.Unauthorized));
        }

        foreach (var browser in new[] { free, premium })
        {
            using var response = await AnalyticsRoutesHost.GetUsageAsync(browser);
            Assert.Equal(
                "urn:grimoire:problem:forbidden",
                await AnalyticsRoutesHost.ReadProblemTypeAsync(response, HttpStatusCode.Forbidden));
        }

        using (var request = new HttpRequestMessage(HttpMethod.Get, AnalyticsRoutesHost.UsagePath))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var bearer = await host.Client.SendAsync(request, Cancellation);
            Assert.Equal(HttpStatusCode.Unauthorized, bearer.StatusCode);
        }

        foreach (var browser in new[] { freeAdministrator, premiumAdministrator })
        {
            using var response = await AnalyticsRoutesHost.GetUsageAsync(browser);
            using var usage = ReadUsage(response, await response.Content.ReadAsStringAsync(Cancellation));
            Assert.Equal("ok", usage.RootElement.GetProperty("productEvents").GetProperty("status").GetString());
        }

        await host.ExecuteAsync($"UPDATE public.users SET is_admin = false WHERE id = '{freeAdministratorId}'");
        using (var demoted = await AnalyticsRoutesHost.GetUsageAsync(freeAdministrator))
        {
            Assert.Equal(HttpStatusCode.Forbidden, demoted.StatusCode);
        }
    }

    /// <summary>
    /// While the analytics gate is closed, usage answers <c>503</c> <c>analytics-unavailable</c>
    /// with the state token and reads no source.
    /// </summary>
    [Theory]
    [InlineData("absent")]
    [InlineData("incompatible")]
    public async Task AnswersUnavailableWhileTheGateIsClosed(string token)
    {
        var events = new SlowSource(honoursCancellation: true);
        var snapshots = new SlowSource(honoursCancellation: true);
        await using var host = await AnalyticsRoutesHost.StartAsync(
            fixture,
            new ClosedAnalyticsStateProbe(token == "absent" ? AnalyticsState.Absent : AnalyticsState.Incompatible),
            services =>
            {
                Replace(services, "productEvents", events);
                Replace(services, "analyticsSnapshots", snapshots);
            });
        var (administrator, _) = await host.SignInAsync("usage.closed.admin@example.test", administrator: true);

        using var response = await AnalyticsRoutesHost.GetUsageAsync(administrator);

        Assert.Equal(token, await AnalyticsRoutesHost.ReadUnavailableStateAsync(response));
        Assert.Equal(0, events.Calls);
        Assert.Equal(0, snapshots.Calls);
        Assert.Empty(host.Events(2060));
    }

    private static JsonDocument ReadUsage(HttpResponseMessage response, string text)
    {
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"expected 200, got {(int)response.StatusCode}: {text}");
        Assert.Equal(Json, response.Content.Headers.ContentType?.MediaType);
        return JsonDocument.Parse(text);
    }

    /// <summary>The failing section is <c>error</c> with zeroed fields; the other section and its feed rows answer.</summary>
    private static void AssertDegradedAlone(JsonElement root, string failing)
    {
        var healthy = failing == "productEvents" ? "analyticsSnapshots" : "productEvents";
        var degraded = root.GetProperty(failing);
        Assert.Equal("error", degraded.GetProperty("status").GetString());
        Assert.Equal(0, degraded.GetProperty("count").GetInt32());
        Assert.Equal(0, degraded.GetProperty("distinctUsers").GetInt32());
        Assert.Equal(JsonValueKind.Null, degraded.GetProperty("latestAt").ValueKind);
        Assert.Empty(degraded.GetProperty("recent").EnumerateArray());
        if (failing == "analyticsSnapshots")
        {
            Assert.Equal(0, degraded.GetProperty("captureRetries").GetProperty("waiting").GetInt32());
            Assert.Equal(0, degraded.GetProperty("captureRetries").GetProperty("abandoned").GetInt32());
        }

        var answered = root.GetProperty(healthy);
        Assert.Equal("ok", answered.GetProperty("status").GetString());
        Assert.Equal(1, answered.GetProperty("count").GetInt32());
        Assert.Single(answered.GetProperty("recent").EnumerateArray());
        if (healthy == "analyticsSnapshots")
        {
            Assert.Equal(1, answered.GetProperty("captureRetries").GetProperty("waiting").GetInt32());
            Assert.Equal(1, answered.GetProperty("captureRetries").GetProperty("abandoned").GetInt32());
        }

        var source = healthy == "productEvents" ? "product_event" : "analytics_snapshot";
        Assert.Equal([source], root.GetProperty("recentActivity").EnumerateArray().Select(static row => row.GetProperty("source").GetString()));
    }

    /// <summary>One event, one snapshot, and one waiting and one abandoned retry job, all this week.</summary>
    private static async Task SeedOneOfEachAsync(AnalyticsRoutesHost host)
    {
        var owner = await host.CreateUserAsync("usage.seeded@example.test");
        await InsertEventAsync(host, owner, Now.AddMinutes(-15));
        await InsertSnapshotAsync(host, owner, Now.AddMinutes(-30), totalValue: "4.00");
        await InsertJobAsync(host, AnalyticsSnapshotCaptureJobs.KindName, "retryable");
        await InsertJobAsync(host, AnalyticsSnapshotCaptureJobs.KindName, "discarded");
    }

    /// <summary>
    /// The host for a test whose real sources must answer: the usage service's source bound is
    /// stretched to 10 seconds, so a busy machine is very unlikely to run a real query over the
    /// bound and blank a section. Only <see cref="DegradesASourceThatRunsOverTheBound"/>
    /// exercises the real 250 ms bound, against stub sources;
    /// <see cref="AnswersUnavailableWhileTheGateIsClosed"/> also keeps the plain host, since its
    /// closed gate reads no source.
    /// </summary>
    private Task<AnalyticsRoutesHost> StartWithLongBudgetAsync(Action<IServiceCollection>? configure = null) =>
        AnalyticsRoutesHost.StartAsync(
            fixture,
            configure: services =>
            {
                services.RemoveAll<AnalyticsUsageService>();
                services.AddSingleton(provider =>
                    ActivatorUtilities.CreateInstance<AnalyticsUsageService>(provider, new StretchedTimers()));
                configure?.Invoke(services);
            });

    private static void Replace(IServiceCollection services, string source, object replacement)
    {
        if (source == "productEvents")
        {
            services.RemoveAll<IAnalyticsUsageProductEventSource>();
            services.AddSingleton((IAnalyticsUsageProductEventSource)replacement);
        }
        else
        {
            services.RemoveAll<IAnalyticsUsageSnapshotSource>();
            services.AddSingleton((IAnalyticsUsageSnapshotSource)replacement);
        }
    }

    private static Task InsertEventAsync(AnalyticsRoutesHost host, Guid userId, DateTime insertedAt, string surface = "collection_index") =>
        host.ExecuteAsync($$"""
            INSERT INTO public.product_events
                (id, event_name, surface, device_class, acquisition_context, value_intent, metadata, user_id, inserted_at)
            VALUES (gen_random_uuid(), 'value_surface_engaged', '{{surface}}', 'desktop', NULL, 'card_detail',
                    '{"card_id":"{{SecretCardId}}"}'::jsonb, '{{userId}}', '{{Stored(insertedAt)}}');
            """);

    private static Task InsertSnapshotAsync(AnalyticsRoutesHost host, Guid userId, DateTime updatedAt, string totalValue) =>
        host.ExecuteAsync($"""
            INSERT INTO public.collection_value_snapshots
                (id, snapshot_date, capture_source, total_value_usd, total_copies, unique_cards, priced_groups,
                 missing_finish_groups, missing_price_groups, user_id, inserted_at, updated_at)
            VALUES (gen_random_uuid(), '{Stored(updatedAt)[..10]}', 'collection_update', {totalValue}, 9, 5, 4, 0, 1,
                    '{userId}', '{Stored(updatedAt.AddMinutes(-1))}', '{Stored(updatedAt)}');
            """);

    private static Task InsertJobAsync(AnalyticsRoutesHost host, string kind, string state) =>
        host.ExecuteAsync($$"""
            INSERT INTO grimoire_operations.jobs
                (kind, queue, args, args_version, state, attempt, max_attempts, errors, inserted_at, scheduled_at)
            VALUES ('{{kind}}', 'analytics', '{}'::jsonb, 1, '{{state}}', 1, 3, '[]'::jsonb, now(), now());
            """);

    private static string Stored(DateTime value) => value.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

    private static DateTimeOffset Utc(DateTime value) => new(DateTime.SpecifyKind(value, DateTimeKind.Utc));

    private static DateTime TruncatedUtcNow()
    {
        var ticks = DateTime.UtcNow.Ticks;
        return new DateTime(ticks - (ticks % TimeSpan.TicksPerSecond), DateTimeKind.Utc);
    }

    /// <summary>
    /// The system clock, with every positive timer interval 40 times longer, so the usage
    /// service's 250 ms source bound becomes 10 seconds; zero and infinite intervals pass
    /// through.
    /// </summary>
    private sealed class StretchedTimers : TimeProvider
    {
        private const int Factor = 40;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) =>
            TimeProvider.System.CreateTimer(callback, state, Stretch(dueTime), Stretch(period));

        private static TimeSpan Stretch(TimeSpan value) =>
            value > TimeSpan.Zero ? value * Factor : value;
    }

    /// <summary>
    /// A source of either kind that answers at once with the counts
    /// <see cref="SeedOneOfEachAsync"/> would give it: one row this week, and for snapshots one
    /// waiting and one abandoned retry.
    /// </summary>
    private sealed class ReadySource : IAnalyticsUsageProductEventSource, IAnalyticsUsageSnapshotSource
    {
        private static readonly DateTimeOffset At = Utc(Now.AddMinutes(-15));

        Task<AnalyticsUsageSourceLoad<AnalyticsUsageProductEventRow>> IAnalyticsUsageProductEventSource.LoadAsync(
            DateTimeOffset windowStart,
            CancellationToken cancellationToken) =>
            Task.FromResult(new AnalyticsUsageSourceLoad<AnalyticsUsageProductEventRow>(
                1, 1, At, [new AnalyticsUsageProductEventRow("value_surface_engaged", "collection_index", "desktop", null, "card_detail", At)]));

        Task<AnalyticsUsageSnapshotLoad> IAnalyticsUsageSnapshotSource.LoadAsync(
            DateTimeOffset windowStart,
            CancellationToken cancellationToken) =>
            Task.FromResult(new AnalyticsUsageSnapshotLoad(
                new AnalyticsUsageSourceLoad<AnalyticsUsageSnapshotRow>(
                    1, 1, At, [new AnalyticsUsageSnapshotRow("collection_update", DateOnly.FromDateTime(Now), 5, 4, 1, "4.00", At)]),
                new AnalyticsUsageCaptureRetries(1, 1)));
    }

    /// <summary>A source of either kind that always throws.</summary>
    private sealed class ThrowingSource : IAnalyticsUsageProductEventSource, IAnalyticsUsageSnapshotSource
    {
        Task<AnalyticsUsageSourceLoad<AnalyticsUsageProductEventRow>> IAnalyticsUsageProductEventSource.LoadAsync(
            DateTimeOffset windowStart,
            CancellationToken cancellationToken) =>
            throw new InvalidOperationException("The product-event source failed.");

        Task<AnalyticsUsageSnapshotLoad> IAnalyticsUsageSnapshotSource.LoadAsync(
            DateTimeOffset windowStart,
            CancellationToken cancellationToken) =>
            Task.FromException<AnalyticsUsageSnapshotLoad>(new InvalidOperationException("The snapshot source failed."));
    }

    /// <summary>
    /// A source of either kind that answers only after five seconds; a cooperative one stops
    /// when its token is cancelled.
    /// </summary>
    private sealed class SlowSource(bool honoursCancellation) : IAnalyticsUsageProductEventSource, IAnalyticsUsageSnapshotSource
    {
        private int _calls;

        public TaskCompletionSource Cancelled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int Calls => Volatile.Read(ref _calls);

        async Task<AnalyticsUsageSourceLoad<AnalyticsUsageProductEventRow>> IAnalyticsUsageProductEventSource.LoadAsync(
            DateTimeOffset windowStart,
            CancellationToken cancellationToken)
        {
            await WaitAsync(cancellationToken);
            return new AnalyticsUsageSourceLoad<AnalyticsUsageProductEventRow>(99, 99, null, []);
        }

        async Task<AnalyticsUsageSnapshotLoad> IAnalyticsUsageSnapshotSource.LoadAsync(
            DateTimeOffset windowStart,
            CancellationToken cancellationToken)
        {
            await WaitAsync(cancellationToken);
            return new AnalyticsUsageSnapshotLoad(
                new AnalyticsUsageSourceLoad<AnalyticsUsageSnapshotRow>(99, 99, null, []),
                new AnalyticsUsageCaptureRetries(99, 99));
        }

        private async Task WaitAsync(CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _calls);
            if (!honoursCancellation)
            {
                await Task.Delay(TimeSpan.FromSeconds(5), CancellationToken.None);
                return;
            }

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(5), cancellationToken);
            }
            catch (OperationCanceledException)
            {
                Cancelled.TrySetResult();
                throw;
            }
        }
    }
}
