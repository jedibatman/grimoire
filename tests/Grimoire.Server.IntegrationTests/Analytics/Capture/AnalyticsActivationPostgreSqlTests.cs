using System.Net;
using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.Features.Analytics.Internal.Capture;
using Grimoire.Server.IntegrationTests.Catalog;
using Grimoire.Server.IntegrationTests.Collection;
using Grimoire.Server.IntegrationTests.Persistence;
using Npgsql;
using static Grimoire.Server.IntegrationTests.Collection.CollectionHttp;

namespace Grimoire.Server.IntegrationTests.Analytics.Capture;

/// <summary>
/// The composed app end to end: with nothing registered by the test, a card created, then
/// changed, then deleted through the browser route leaves the owner one snapshot for the day,
/// written by the module's own subscriber and refreshed by each later write; a write through
/// the public API captures the same way.
/// </summary>
[Collection(AnalyticsCapturePostgreSqlTestGroup.Name)]
public sealed class AnalyticsActivationPostgreSqlTests(PostgreSqlFixture fixture)
{
    private const string CreateBody = """{"card":{"game":"other","name":"Activation Card","quantity":2,"finish":"nonfoil"}}""";
    private const string UpdateBody = """{"card":{"quantity":3}}""";

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task EachBrowserCollectionWriteCapturesTheOwnersSnapshot()
    {
        using var world = await PostgreSqlCollectionTransportWorld.CreateAsync(fixture, Cancellation);
        var browser = await world.CreateBrowserAsync(Cancellation);
        var owner = world.SessionOwner;

        Guid id;
        using (var created = await SendBrowserAsync(browser, "POST", CollectionHttp.BrowserCards, CreateBody))
        {
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            using var body = System.Text.Json.JsonDocument.Parse(await created.Content.ReadAsStringAsync(Cancellation));
            id = body.RootElement.GetProperty("data").GetProperty("id").GetGuid();
        }

        Assert.Equal((AnalyticsCaptureSources.CollectionCreate, 2), await SnapshotAsync(owner));

        using (var updated = await SendBrowserAsync(browser, "PATCH", $"{CollectionHttp.BrowserCards}/{id:D}", UpdateBody))
        {
            Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        }

        Assert.Equal((AnalyticsCaptureSources.CollectionUpdate, 3), await SnapshotAsync(owner));

        using (var deleted = await SendBrowserAsync(browser, "DELETE", $"{CollectionHttp.BrowserCards}/{id:D}"))
        {
            Assert.True(deleted.IsSuccessStatusCode, $"delete answered {(int)deleted.StatusCode}");
        }

        Assert.Equal((AnalyticsCaptureSources.CollectionDelete, 0), await SnapshotAsync(owner));

        using (var created = await SendPublicAsync(
                   world.Client, "POST", CollectionHttp.PublicCards, TestBearerHandler.Token(ApiScopes.CardsWrite), CreateBody))
        {
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        }

        Assert.Equal((AnalyticsCaptureSources.CollectionCreate, 2), await SnapshotAsync(TestBearerHandler.UserId));
        Assert.Empty(await AnalyticsCaptureRows.RetryJobsAsync(fixture, Cancellation));
    }

    /// <summary>
    /// The owner's newest snapshot: its capture source and total copies. The host keeps the
    /// real clock, so a run across UTC midnight may leave a second, older snapshot.
    /// </summary>
    private async Task<(string Source, int Copies)> SnapshotAsync(Guid owner)
    {
        await using var connection = new NpgsqlConnection(fixture.AdminConnectionString);
        await connection.OpenAsync(Cancellation);
        await using var command = new NpgsqlCommand(
            """
            SELECT capture_source, total_copies, count(*) OVER ()
            FROM public.collection_value_snapshots
            WHERE user_id = @owner
            ORDER BY snapshot_date DESC
            LIMIT 1
            """,
            connection);
        command.Parameters.AddWithValue("owner", owner);
        await using var reader = await command.ExecuteReaderAsync(Cancellation);
        Assert.True(await reader.ReadAsync(Cancellation), "the owner has no snapshot");
        Assert.InRange(reader.GetInt64(2), 1, 2);
        return (reader.GetString(0), reader.GetInt32(1));
    }
}
