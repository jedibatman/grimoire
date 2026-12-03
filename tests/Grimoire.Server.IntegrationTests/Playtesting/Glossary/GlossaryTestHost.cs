using System.Collections.Concurrent;
using System.Data.Common;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.Features.Accounts.Internal.Provider;
using Grimoire.Server.Features.Accounts.Internal.Sessions;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Playtesting.Internal.Commands;
using Grimoire.Server.Features.Playtesting.Internal.Persistence;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.IntegrationTests.Accounts;
using Grimoire.Server.IntegrationTests.Catalog;
using Grimoire.Server.IntegrationTests.Persistence;
using Grimoire.Server.IntegrationTests.Playtesting.Commands;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Grimoire.Server.IntegrationTests.Playtesting.Glossary;

/// <summary>
/// The glossary PostgreSQL collection: one fixture container shared by the glossary route tests,
/// each of which resets and migrates the database first.
/// </summary>
[CollectionDefinition(Name)]
public sealed class GlossaryPostgreSqlTestGroup : ICollectionFixture<PostgreSqlFixture>
{
    public const string Name = "playtesting-glossary-postgresql";
}

/// <summary>
/// The whole web host over a freshly reset and migrated fixture database: the real pipeline, the
/// real availability probe, Playtesting context, and glossary service, and either the production
/// <see cref="ICatalogMechanicSupport"/> (whose catalog is not ready on a database with no import)
/// or a scripted one. Only authentication changes: the in-memory session store signs the browser
/// in, its cookie protected by the host's own key ring, and the bearer stand-in answers
/// <c>Bearer test-scopes:…</c>. Every statement the Playtesting and platform contexts send is
/// recorded. Editions are stored by the production <c>rules-ingest</c> command.
/// </summary>
internal sealed class GlossaryTestHost : IAsyncDisposable
{
    public const string RulesUrl = "https://rules.example.test/glossary-edition.txt";

    /// <summary>
    /// A synthetic edition: a table of contents, general rules 701.1 and 702.1, one keyword action
    /// and three keyword abilities, a continuation line, examples, a rule text that names another
    /// mechanic, and an end-of-file glossary after the last subrule. Every body is a placeholder.
    /// </summary>
    public const string Edition =
        """
        Synthetic Glossary Edition

        Contents
        1. Placeholder Concepts
        100. Placeholder General
        7. Placeholder Additional Rules
        701. Placeholder Keyword Actions
        702. Placeholder Keyword Abilities
        Glossary

        1. Placeholder Concepts

        100. Placeholder General

        100.1. Placeholder text for a general rule.

        7. Placeholder Additional Rules

        701. Placeholder Keyword Actions

        701.1. Placeholder text for the general keyword action rule.

        701.2. Brindlecast

        701.2a Placeholder text for a Brindlecast subrule.

        Example: Placeholder example text for Brindlecast.

        702. Placeholder Keyword Abilities

        702.1. Placeholder text for the general keyword ability rule.

        702.2. Glimmerstride

        702.2a Placeholder text for a Glimmerstride subrule.
        Placeholder continuation text for Glimmerstride.

        Example: Placeholder first example text for Glimmerstride.

        Example: Placeholder second example text for Glimmerstride.

        702.2b Placeholder text for a second Glimmerstride subrule.

        702.3. Quillmark

        702.3a Placeholder text for a Quillmark subrule.

        702.4. Moonwake

        702.4a Placeholder text naming a quillmark token.

        702.4b Placeholder text for the last subrule of this edition.

        Glossary

        Moonwake
        Placeholder glossary text that is stored nowhere.

        """;

    public const string RulesVersion = "synthetic-glossary-2026-11-06";
    public const string EffectiveDate = "2026-11-06";

    public static readonly Guid SessionUserId = Guid.Parse("61000000-0000-0000-0000-0000000000e1");

    private readonly PostgreSqlFixture _fixture;
    private readonly InMemoryBrowserSessionStore _sessions = new();
    private string? _sessionCookie;

    private GlossaryTestHost(PostgreSqlFixture fixture, ScriptedMechanicSupport? support)
    {
        _fixture = fixture;
        Support = support;
        Factory = new GrimoireWebApplicationFactory(
            fixture.WebConnectionString,
            new Dictionary<string, string?> { ["Platform:ReadinessPollInterval"] = "00:00:00.100" },
            builder =>
            {
                builder.UseEnvironment(Environments.Development);
                builder.ConfigureTestServices(services =>
                {
                    services.Configure<AuthenticationOptions>(options =>
                        options.SchemeMap[ProviderDefaults.ValidationScheme].HandlerType = typeof(TestBearerHandler));
                    services.AddSingleton<IBrowserSessionStore>(_sessions);
                    services.ConfigureDbContext<PlaytestingDbContext>(options => options.AddInterceptors(Statements.For(nameof(PlaytestingDbContext))));
                    services.ConfigureDbContext<PlatformDbContext>(options => options.AddInterceptors(Statements.For(nameof(PlatformDbContext))));
                    if (support is not null)
                    {
                        services.AddSingleton<ICatalogMechanicSupport>(support);
                    }
                });
            });
    }

    public GrimoireWebApplicationFactory Factory { get; }

    /// <summary>The scripted contract, or null when the production one answers.</summary>
    public ScriptedMechanicSupport? Support { get; }

    public StatementLog Statements { get; } = new();

    public HttpClient Client { get; private set; } = null!;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    /// <summary>Resets and migrates the database, then starts the host and signs the browser in.</summary>
    public static async Task<GlossaryTestHost> CreateAsync(PostgreSqlFixture fixture, ScriptedMechanicSupport? support = null)
    {
        await PlaytestCommandsTestSupport.ResetAndMigrateAsync(fixture);
        var host = new GlossaryTestHost(fixture, support);
        try
        {
            host.Client = host.Factory.CreateRawClient();
            await AccountTestHosts.WaitUntilReadyAsync(host.Client, Cancellation);
            host._sessions.Add(SessionUserId, "glossary@example.test", out var key);
            host._sessionCookie = WebEncoders.Base64UrlEncode(host.Factory.Services
                .GetRequiredService<IDataProtectionProvider>()
                .CreateProtector(AccountSessionDefaults.ProtectorPurpose)
                .Protect(key));
            return host;
        }
        catch
        {
            await host.DisposeAsync();
            throw;
        }
    }

    /// <summary>A browser signed in as <see cref="SessionUserId"/>.</summary>
    public AccountBrowser Browser()
    {
        var browser = new AccountBrowser(Client);
        browser.Cookies[AccountTestHosts.SessionCookie] = _sessionCookie!;
        return browser;
    }

    /// <summary>A signed-in <c>GET</c>, with its status and body.</summary>
    public async Task<(HttpStatusCode Status, JsonDocument Body)> GetAsync(string path)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        using var response = await Browser().SendAsync(request, Cancellation);
        return (response.StatusCode, JsonDocument.Parse(await response.Content.ReadAsStringAsync(Cancellation)));
    }

    /// <summary>A signed-in <c>GET</c> that must answer <c>200</c>.</summary>
    public async Task<JsonDocument> GetOkAsync(string path)
    {
        var (status, body) = await GetAsync(path);
        Assert.True(status == HttpStatusCode.OK, $"{path} answered {(int)status}: {body.RootElement}");
        return body;
    }

    /// <summary>A <c>GET</c> carrying a bearer token with every advertised scope (<see cref="ApiScopes.All"/>) and no session.</summary>
    public async Task<(HttpStatusCode Status, JsonDocument Body, string? ContentType)> GetWithBearerAsync(string path)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            TestBearerHandler.Token([.. ApiScopes.All]));
        using var response = await Client.SendAsync(request, Cancellation);
        return (
            response.StatusCode,
            JsonDocument.Parse(await response.Content.ReadAsStringAsync(Cancellation)),
            response.Content.Headers.ContentType?.MediaType);
    }

    /// <summary>Stores <see cref="Edition"/> (or <paramref name="text"/>) from a local file with the production command.</summary>
    public async Task IngestFileAsync(string text = Edition, string rulesVersion = RulesVersion)
    {
        await using var command = await PlaytestCommandHost.CreateAsync(_fixture);
        command.WriteImport("edition.txt", text);
        var run = await command.RulesAsync("--file", "edition.txt", "--rules-version", rulesVersion, "--effective-date", EffectiveDate);
        Assert.Equal(PlaytestIngestExitCodes.Completed, run.ExitCode);
    }

    /// <summary>Stores <see cref="Edition"/> fetched from a local stub by URL, which stores no rule text.</summary>
    public async Task IngestUrlAsync()
    {
        var handler = new FakeRulesHandler { Body = Encoding.UTF8.GetBytes(Edition) };
        await using var command = await PlaytestCommandHost.CreateAsync(_fixture, handler: handler);
        var run = await command.RulesAsync("--url", RulesUrl, "--rules-version", RulesVersion, "--effective-date", EffectiveDate);
        Assert.Equal(PlaytestIngestExitCodes.Completed, run.ExitCode);
        Assert.Single(handler.Requests);
    }

    public async ValueTask DisposeAsync()
    {
        Client?.Dispose();
        await Factory.DisposeAsync();
    }
}

/// <summary>
/// Every command text the Playtesting and platform contexts send, with the context that sent it:
/// readers, scalars, and non-queries, synchronous or not.
/// </summary>
internal sealed class StatementLog
{
    private const string ReadOnlyTransaction = "SET TRANSACTION READ ONLY";

    private readonly ConcurrentQueue<(string Context, string Sql)> _statements = new();

    public IReadOnlyList<(string Context, string Sql)> All => [.. _statements];

    /// <summary>The statements that name <paramref name="table"/>.</summary>
    public IReadOnlyList<string> Naming(string table) =>
        [.. _statements.Select(static statement => statement.Sql).Where(sql => sql.Contains(table, StringComparison.Ordinal))];

    public void Clear() => _statements.Clear();

    /// <summary>Every recorded statement is a read by the read-only rule, or the read-only transaction setting.</summary>
    public void AssertOnlyReads()
    {
        Assert.NotEmpty(_statements);
        Assert.All(_statements, static statement => Assert.True(
            ReadOnlyCommandPolicy.IsRead(statement.Sql) || statement.Sql.Trim() == ReadOnlyTransaction,
            $"{statement.Context}: {statement.Sql}"));
    }

    public DbCommandInterceptor For(string context) => new Recorder(this, context);

    private sealed class Recorder(StatementLog log, string context) : DbCommandInterceptor
    {
        public override InterceptionResult<DbDataReader> ReaderExecuting(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result)
        {
            Record(command);
            return result;
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            Record(command);
            return ValueTask.FromResult(result);
        }

        public override InterceptionResult<int> NonQueryExecuting(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result)
        {
            Record(command);
            return result;
        }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            Record(command);
            return ValueTask.FromResult(result);
        }

        public override InterceptionResult<object> ScalarExecuting(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<object> result)
        {
            Record(command);
            return result;
        }

        public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<object> result,
            CancellationToken cancellationToken = default)
        {
            Record(command);
            return ValueTask.FromResult(result);
        }

        private void Record(DbCommand command) => log._statements.Enqueue((context, command.CommandText));
    }
}

/// <summary>
/// The mechanic support contract, scripted: a fixed capability presence, a coverage answer per
/// call, and a keyword cards answer, recording every call.
/// </summary>
internal sealed class ScriptedMechanicSupport : ICatalogMechanicSupport
{
    /// <summary>Glimmerstride's two subrules carry one present and one absent capability; Quillmark's keyword rule one present.</summary>
    public IReadOnlyList<CatalogCapabilityPresence> Presence { get; set; } =
    [
        new("cap.test-glimmer", true, ["702.2a"]),
        new("cap.test-glimmer-second", false, ["702.2b"]),
        new("cap.test-quill", true, ["702.3"]),
    ];

    /// <summary>The coverage answer; the default counts each set as its position plus one, half covered.</summary>
    public Func<IReadOnlyList<IReadOnlyCollection<string>>, CatalogKeywordCoverageResult> Coverage { get; set; } =
        static sets => new CatalogKeywordCoverageResult.Available([.. sets.Select(static (_, index) => new CatalogKeywordCoverage(index, (index + 1) * 2))]);

    public CatalogKeywordCardsResult Cards { get; set; } = new CatalogKeywordCardsResult.Available(
        30,
        [
            new CatalogKeywordCard(Guid.Parse("00000000-0000-4000-8000-000000000001"), "Placeholder Card One", "Creature", "{1}{W}", null),
            new CatalogKeywordCard(Guid.Parse("00000000-0000-4000-8000-000000000002"), "Placeholder Card Two", null, null, "https://cards.example.test/two.jpg"),
        ]);

    /// <summary>Awaited by each coverage call after it is recorded, before it answers; none by default.</summary>
    public Func<Task>? BeforeCoverage { get; set; }

    /// <summary>Thrown by each coverage call after it is recorded; none by default.</summary>
    public Exception? CoverageFailure { get; set; }

    /// <summary>Thrown by each example-cards call after it is recorded; none by default.</summary>
    public Exception? CardsFailure { get; set; }

    public ConcurrentQueue<IReadOnlyList<IReadOnlyList<string>>> CoverageCalls { get; } = new();

    public ConcurrentQueue<(IReadOnlyList<string> Keywords, int Limit)> CardCalls { get; } = new();

    public IReadOnlyList<CatalogCapabilityPresence> CapabilityPresence() => Presence;

    public async Task<CatalogKeywordCoverageResult> KeywordCoverageAsync(
        IReadOnlyList<IReadOnlyCollection<string>> keywordSets,
        CancellationToken cancellationToken)
    {
        CoverageCalls.Enqueue([.. keywordSets.Select(static set => (IReadOnlyList<string>)[.. set])]);
        if (BeforeCoverage is { } before)
        {
            await before();
        }

        return CoverageFailure is { } failure ? throw failure : Coverage(keywordSets);
    }

    public Task<CatalogKeywordCardsResult> KeywordCardsAsync(
        IReadOnlyCollection<string> keywords,
        int limit,
        CancellationToken cancellationToken)
    {
        CardCalls.Enqueue(([.. keywords], limit));
        return CardsFailure is { } failure ? Task.FromException<CatalogKeywordCardsResult>(failure) : Task.FromResult(Cards);
    }
}
