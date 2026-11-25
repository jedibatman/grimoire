using System.Collections.Immutable;
using System.Net;
using Grimoire.GameRules.Canonical;
using Grimoire.Server.Features.Playtesting.Internal.Game;
using Grimoire.Server.Features.Playtesting.Internal.Http;
using Grimoire.Server.Features.Playtesting.Internal.Sessions;
using Grimoire.Server.IntegrationTests.Persistence;
using Grimoire.Server.IntegrationTests.Playtesting.Game;
using Grimoire.Server.IntegrationTests.Playtesting.Readiness;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using static Grimoire.Server.IntegrationTests.Playtesting.Http.PlaytestHttp;

namespace Grimoire.Server.IntegrationTests.Playtesting.Http;

/// <summary>
/// The in-process restart-loss row of design Decision 17. A new host knows no earlier handle,
/// whatever the operation; against PostgreSQL, a start and an action through the real readiness
/// and freshness write no row anywhere, a new process's transport answers the earlier handle as
/// not found, and a new start works.
/// </summary>
public sealed class PlaytestHttpRestartLossTests
{
    [Fact]
    public async Task ANewHostAnswersEveryEarlierHandleAsNotFound()
    {
        string sessionId;
        string stateHash;
        using (var first = PlaytestHttpTestHost.Create())
        {
            using var client = first.CreateClient();
            var browser = await first.CreateBrowserAsync(client);
            var start = await StartAsync(browser);
            sessionId = SessionId(start);
            var applied = await PlaytestHttpConcurrencyTests.AppliedAsync(await ActAsync(browser, sessionId, StateHash(start), "keep_hand"));
            stateHash = StateHash(applied.GetProperty("session"));
        }

        using var second = PlaytestHttpTestHost.Create();
        using var secondClient = second.CreateClient();
        var restarted = await second.CreateBrowserAsync(secondClient);
        foreach (var operation in PlaytestHttp.Operations.Where(static operation => operation.AddressesSession))
        {
            using var response = await SendAsync(
                restarted,
                operation.Method,
                operation.Path(sessionId),
                operation.Body is null ? null : operation.Name == "AdvancePlaytestSession"
                    ? AdvanceBody(Guid.NewGuid(), stateHash)
                    : ActionBody(Guid.NewGuid(), stateHash, "keep_hand"));
            using var _ = await ProblemAsync(response, HttpStatusCode.NotFound, PlaytestProblemTypes.SessionNotFound);
        }

        var again = await StartAsync(restarted);
        Assert.NotEqual(sessionId, SessionId(again));
    }
}

/// <summary>The PostgreSQL half of the restart-loss row: no table gains a row, and an earlier handle is unknown after a restart.</summary>
[Collection(PlaytestReadinessPostgreSqlTestGroup.Name)]
public sealed class PlaytestHttpRestartLossPostgreSqlTests(PostgreSqlFixture fixture)
{
    /// <summary>Every base table's row count, as one string.</summary>
    private const string RowCountsSql =
        """
        SELECT string_agg(
                   format('%s.%s=%s', table_schema, table_name,
                          (xpath('/row/c/text()', query_to_xml(format('SELECT count(*) AS c FROM %I.%I', table_schema, table_name), false, true, '')))[1]::text),
                   ',' ORDER BY table_schema, table_name)
        FROM information_schema.tables
        WHERE table_type = 'BASE TABLE' AND table_schema NOT IN ('pg_catalog', 'information_schema')
        """;

    [Fact]
    public async Task SessionsLiveOnlyInTheProcessAndWriteNoRow()
    {
        await using var host = await PlaytestReadinessTestHost.CreateAsync(fixture);
        var owner = await host.NewUserAsync();
        var (human, opponents) = await host.ReadyTableAsync(owner);
        using var services = PlaytestGameFixtures.NewServices();
        var session = services.GetRequiredService<IPlaytestSession>();
        var body = new PlaytestTableBody([.. opponents.Select(static id => id.ToString("D"))]);
        var before = await fixture.ScalarAdminAsync<string>(RowCountsSql, PlaytestReadinessTestHost.Cancellation);

        var first = Transport(host, session);
        var started = Assert.IsType<PlaytestStartOutcome.Started>(await first.StartAsync(owner, human, body, PlaytestReadinessTestHost.Cancellation));
        var sessionId = started.Session.SessionId;
        var keep = new PlaytestActionCommand(Guid.NewGuid(), started.Session.State.StateHash, "keep_hand", RulesValue.EmptyMap, "digest-keep");
        var applied = Assert.IsType<PlaytestCommandAnswer.Applied>(await first.ActAsync(owner, sessionId, keep, PlaytestReadinessTestHost.Cancellation));
        Assert.NotEqual(started.Session.State.StateHash, applied.State.StateHash);

        // A restart: a new store and transport over the same database.
        var restarted = Transport(host, session);
        Assert.Null(restarted.Find(owner, sessionId));
        Assert.IsType<PlaytestCommandAnswer.NotFound>(await restarted.ActAsync(
            owner,
            sessionId,
            keep with { CommandId = Guid.NewGuid(), ExpectedStateHash = applied.State.StateHash },
            PlaytestReadinessTestHost.Cancellation));
        Assert.IsType<PlaytestCommandAnswer.NotFound>(await restarted.AdvanceAsync(
            owner,
            sessionId,
            new PlaytestAdvanceCommand(Guid.NewGuid(), applied.State.StateHash, "digest-advance"),
            PlaytestReadinessTestHost.Cancellation));
        Assert.False(restarted.Delete(owner, sessionId));

        Assert.Equal(before, await fixture.ScalarAdminAsync<string>(RowCountsSql, PlaytestReadinessTestHost.Cancellation));
        var again = Assert.IsType<PlaytestStartOutcome.Started>(await restarted.StartAsync(owner, human, body, PlaytestReadinessTestHost.Cancellation));
        Assert.NotEqual(sessionId, again.Session.SessionId);
        Assert.Equal(before, await fixture.ScalarAdminAsync<string>(RowCountsSql, PlaytestReadinessTestHost.Cancellation));
    }

    private static PlaytestTransport Transport(PlaytestReadinessTestHost host, IPlaytestSession session) =>
        new(
            new PlaytestSessionStore<PlaytestSessionState>(
                Microsoft.Extensions.Options.Options.Create(new PlaytestSessionOptions()),
                TimeProvider.System,
                NullLogger<PlaytestSessionStore<PlaytestSessionState>>.Instance,
                new PlaytestSessionSweepTargets()),
            host.Readiness,
            host.Freshness,
            session,
            new ScriptedPlaytestingAvailability(),
            NullLogger<PlaytestTransport>.Instance);
}
