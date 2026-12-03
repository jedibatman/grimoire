using System.Data.Common;
using System.Text.Json;
using Grimoire.Server.Features.Catalog.Internal.Persistence;
using Grimoire.Server.Features.Catalog.Internal.Reading;
using Grimoire.Server.Features.Catalog.Internal.RulesSupport;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;

namespace Grimoire.Server.IntegrationTests.Catalog.Keywords;

/// <summary>
/// The keyword browse index over PostgreSQL (speed-up-mechanic-glossary design Decision 1): it
/// answers as the SQL keyword filter does, rebuilds for a newer import or a new UTC day, builds
/// once for concurrent reads, waits for a build that a newer import overtook, keeps building when a waiting read cancels, stops on shutdown,
/// forgets a failed build, and turns a privilege denial into an unavailable catalog.
/// </summary>
[Collection(CatalogKeywordPostgreSqlTestGroup.Name)]
public sealed class CatalogKeywordBrowseIndexPostgreSqlTests(PostgreSqlFixture fixture)
{
    private static readonly DateOnly Today = DateOnly.FromDateTime(CatalogKeywordTestHost.FixedNow.UtcDateTime);

    private static readonly Guid Both = Guid.Parse("70000000-0000-4000-8000-00000000d001");
    private static readonly Guid Odd = Guid.Parse("70000000-0000-4000-8000-00000000d002");
    private static readonly Guid Future = Guid.Parse("70000000-0000-4000-8000-00000000d003");
    private static readonly Guid Art = Guid.Parse("70000000-0000-4000-8000-00000000d004");
    private static readonly Guid Bare = Guid.Parse("70000000-0000-4000-8000-00000000d005");
    private static readonly Guid Dawn = Guid.Parse("70000000-0000-4000-8000-00000000d006");
    private static readonly Guid Dusk = Guid.Parse("70000000-0000-4000-8000-00000000d007");

    /// <summary>
    /// Each key set's index answer equals the SQL filter's total and first page, over cards with
    /// two spellings of one key, a number element, a future release, an art series layout, and no
    /// keywords. (A JSON null element is left to the snapshot tests: the spelling cache rejects one.)
    /// </summary>
    [Theory]
    [InlineData("indexwade")]
    [InlineData("Flying")]
    [InlineData("flying", "INDEXWADE")]
    [InlineData("7")]
    [InlineData("indexhide")]
    [InlineData("trample", "swampwalk", "indexwade")]
    [InlineData("Unknownkeyword")]
    public async Task TheIndexAnswersAsTheSqlFilterDoes(params string[] keywords)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await CatalogKeywordTestHost.CreateAsync(fixture);
        try
        {
            await fixture.ExecuteMigratorAsync(
                string.Join(
                    "\n",
                    Insert(Both, "Index Probe Both", """["Flying", "flying", "Indexwade"]"""),
                    Insert(Odd, "Index Probe Odd", """[7, "INDEXWADE"]"""),
                    Insert(Future, "Index Probe Future", """["Indexwade", "Flying"]""", """, "released_at": "2099-01-01" """),
                    Insert(Art, "Index Probe Art", """["Indexhide", "Indexwade"]""", """, "layout": "art_series" """),
                    Insert(Bare, "Index Probe Bare", "[]")),
                cancellationToken);

            var (total, cards) = await host.Service.KeywordBrowseAsync(CatalogKeywords.Normalize(keywords), 12, cancellationToken);
            var search = await host.SearchAsync(string.Join("&", keywords.Select(static keyword => "keywords[]=" + Uri.EscapeDataString(keyword))));

            Assert.Equal(search.Meta.TotalEntries, total);
            Assert.Equal(JsonSerializer.Serialize(search.Data.Take(12)), JsonSerializer.Serialize(cards));
        }
        finally
        {
            await DeleteAsync(Both, Odd, Future, Art, Bare);
        }
    }

    /// <summary>A newer completed import rebuilds the index, which then holds that import.</summary>
    [Fact]
    public async Task ANewerCompletedImportRebuildsTheIndex()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var newerImport = Guid.Parse("10000000-0000-4000-8000-00000000d0de");
        await using var host = await CatalogKeywordTestHost.CreateAsync(fixture);

        await host.Service.KeywordBrowseAsync(["flying"], 12, cancellationToken);
        var first = host.Service.KeywordIndex.Held;
        Assert.NotNull(first);
        Assert.NotEqual(newerImport, first.Import?.Id);
        Assert.Equal(1, host.Service.KeywordIndex.BuildsStarted);

        try
        {
            // As in the spelling-cache test: the fixture's latest import has no finish time, so a
            // newer one must have none either and a later insert time.
            var dawn = Insert(Dawn, "Index Probe Dawn", """["Indexwade"]""");
            await fixture.ExecuteMigratorAsync(
                $"""
                INSERT INTO public.catalog_imports
                    (id, game, provider, dataset_type, source_kind, selection, status, set_count,
                     started_at, finished_at, inserted_at, updated_at)
                VALUES ('{newerImport:D}', 'mtg', 'scryfall', 'default_cards', 'snapshot', 'full_default_cards', 'completed', 42,
                        TIMESTAMP '2026-11-01 00:00:00', NULL, TIMESTAMP '2026-11-01 00:00:00', TIMESTAMP '2026-11-01 00:00:00');
                {dawn}
                """,
                cancellationToken);

            var (total, cards) = await host.Service.KeywordBrowseAsync(["indexwade"], 12, cancellationToken);

            Assert.Equal(newerImport, host.Service.KeywordIndex.Held?.Import?.Id);
            Assert.Equal(2, host.Service.KeywordIndex.BuildsStarted);
            Assert.Equal(1, total);
            Assert.Equal(Dawn, Assert.Single(cards).Id);
        }
        finally
        {
            await fixture.ExecuteMigratorAsync($"DELETE FROM public.catalog_imports WHERE id = '{newerImport:D}';", CancellationToken.None);
            await DeleteAsync(Dawn);
        }
    }

    /// <summary>
    /// A new UTC day rebuilds the index, so a card released that day moves ahead of an earlier
    /// one, as the SQL browse order puts it.
    /// </summary>
    [Fact]
    public async Task ANewUtcDayRebuildsTheIndexInThatDaysOrder()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var tomorrow = Today.AddDays(1).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        await using var host = await CatalogKeywordTestHost.CreateAsync(fixture);
        try
        {
            await fixture.ExecuteMigratorAsync(
                string.Join(
                    "\n",
                    Insert(Dawn, "Index Probe Dawn", """["Indexdawn"]""", $""", "released_at": "{tomorrow}" """),
                    Insert(Dusk, "Index Probe Dusk", """["Indexdawn"]""", """, "released_at": "2026-11-10" """)),
                cancellationToken);

            var (_, before) = await host.Service.KeywordBrowseAsync(["indexdawn"], 12, cancellationToken);
            host.Clock.Advance(TimeSpan.FromDays(1));
            var (_, after) = await host.Service.KeywordBrowseAsync(["indexdawn"], 12, cancellationToken);
            var search = await host.SearchAsync("keywords[]=indexdawn");

            Assert.Equal([Dusk, Dawn], before.Select(static card => card.Id));
            Assert.Equal([Dawn, Dusk], after.Select(static card => card.Id));
            Assert.Equal(search.Data.Select(static card => card.Id), after.Select(static card => card.Id));
            Assert.Equal(Today.AddDays(1), host.Service.KeywordIndex.Held?.Date);
            Assert.Equal(2, host.Service.KeywordIndex.BuildsStarted);
        }
        finally
        {
            await DeleteAsync(Dawn, Dusk);
        }
    }

    /// <summary>Reads that arrive while a build runs share it: one build, one index.</summary>
    [Fact]
    public async Task ConcurrentReadsShareOneBuild()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await CatalogKeywordTestHost.CreateAsync(fixture);
        var contexts = new ScriptedContexts(host.Contexts);
        using var index = new CatalogKeywordBrowseIndex(contexts);
        var observed = await ObserveAsync(host);

        var reads = Enumerable.Range(0, 8).Select(_ => index.GetAsync(observed, Today, cancellationToken)).ToList();
        await contexts.Entered.Task.WaitAsync(cancellationToken);
        contexts.Gate.SetResult();
        var built = await Task.WhenAll(reads);

        Assert.Equal(1, index.BuildsStarted);
        Assert.All(built, snapshot => Assert.Same(built[0], snapshot));
        Assert.Same(built[0], index.Held);
        Assert.True(built[0].Count > 0);
    }

    /// <summary>
    /// A read that observed a newer import than the build in flight waits for that build, then
    /// builds once more; the read that started the first build keeps its own index.
    /// </summary>
    [Fact]
    public async Task ANewerImportDuringABuildWaitsForItThenBuildsOnceMore()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var newerImport = Guid.Parse("10000000-0000-4000-8000-00000000d1de");
        await using var host = await CatalogKeywordTestHost.CreateAsync(fixture);
        var hold = new HoldIndexRead();
        using var index = new CatalogKeywordBrowseIndex(new InterceptedContexts(host.DataSource, hold));
        var older = await ObserveAsync(host);

        try
        {
            // The first build has read its import and is held before the browse read.
            var first = index.GetAsync(older, Today, cancellationToken);
            await hold.Entered.Task.WaitAsync(cancellationToken);
            await fixture.ExecuteMigratorAsync(
                $"""
                INSERT INTO public.catalog_imports
                    (id, game, provider, dataset_type, source_kind, selection, status, set_count,
                     started_at, finished_at, inserted_at, updated_at)
                VALUES ('{newerImport:D}', 'mtg', 'scryfall', 'default_cards', 'snapshot', 'full_default_cards', 'completed', 42,
                        TIMESTAMP '2026-11-01 00:00:00', NULL, TIMESTAMP '2026-11-01 00:00:00', TIMESTAMP '2026-11-01 00:00:00');
                """,
                cancellationToken);
            var newer = await ObserveAsync(host);
            Assert.Equal(newerImport, newer?.Id);

            var second = index.GetAsync(newer, Today, cancellationToken);
            Assert.Equal(1, index.BuildsStarted);
            hold.Gate.SetResult();

            Assert.Equal(older, (await first).Import);
            Assert.Equal(newerImport, (await second).Import?.Id);
            Assert.Equal(2, index.BuildsStarted);
            Assert.Equal(newerImport, index.Held?.Import?.Id);
        }
        finally
        {
            hold.Gate.TrySetResult();
            await fixture.ExecuteMigratorAsync($"DELETE FROM public.catalog_imports WHERE id = '{newerImport:D}';", CancellationToken.None);
        }
    }

    /// <summary>A waiting read that cancels ends its wait, not the build, which the next read uses.</summary>
    [Fact]
    public async Task AReadThatCancelsLeavesTheBuildRunning()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await CatalogKeywordTestHost.CreateAsync(fixture);
        var contexts = new ScriptedContexts(host.Contexts);
        using var index = new CatalogKeywordBrowseIndex(contexts);
        var observed = await ObserveAsync(host);
        using var cancel = new CancellationTokenSource();

        var cancelled = index.GetAsync(observed, Today, cancel.Token);
        await contexts.Entered.Task.WaitAsync(cancellationToken);
        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled);

        var next = index.GetAsync(observed, Today, cancellationToken);
        contexts.Gate.SetResult();
        var built = await next;

        Assert.Equal(1, index.BuildsStarted);
        Assert.Same(built, index.Held);
    }

    /// <summary>Shutdown cancels the build in flight and any later one, and waits for it.</summary>
    [Fact]
    public async Task ShutdownCancelsAndAwaitsTheBuild()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await CatalogKeywordTestHost.CreateAsync(fixture);
        var contexts = new ScriptedContexts(host.Contexts);
        using var index = new CatalogKeywordBrowseIndex(contexts);
        var observed = await ObserveAsync(host);

        var waiting = index.GetAsync(observed, Today, cancellationToken);
        await contexts.Entered.Task.WaitAsync(cancellationToken);
        await index.StopBuildsAsync().WaitAsync(cancellationToken);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => index.GetAsync(observed, Today, cancellationToken));
        Assert.Null(index.Held);
    }

    /// <summary>A failed build reaches its reads and is not remembered: the next read builds again.</summary>
    [Fact]
    public async Task AFailedBuildIsNotRemembered()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await CatalogKeywordTestHost.CreateAsync(fixture);
        var contexts = new ScriptedContexts(host.Contexts) { FailuresLeft = 1 };
        contexts.Gate.SetResult();
        using var index = new CatalogKeywordBrowseIndex(contexts);
        var observed = await ObserveAsync(host);

        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => index.GetAsync(observed, Today, cancellationToken));
        Assert.Equal(ScriptedContexts.FailureMessage, failure.Message);
        Assert.Null(index.Held);

        var built = await index.GetAsync(observed, Today, cancellationToken);

        Assert.Equal(2, index.BuildsStarted);
        Assert.Same(built, index.Held);
    }

    /// <summary>
    /// A privilege denied to the build makes the keyword browse unavailable and invalidates the
    /// cached readiness, as every other catalog read does.
    /// </summary>
    [Fact]
    public async Task APrivilegeDeniedToTheBuildMakesTheCatalogUnavailable()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await CatalogKeywordTestHost.CreateAsync(fixture);
        var invalidation = new CatalogReadTestHost.RecordingInvalidation();
        using var service = new CatalogReadService(new InterceptedContexts(host.DataSource, DenyIndexRead.Instance), invalidation, host.Clock);

        var failure = await Assert.ThrowsAsync<CatalogReadUnavailableException>(
            () => service.KeywordBrowseAsync(["flying"], 12, cancellationToken));

        Assert.True(CatalogReadFailures.IsPrivilegeDenied(failure.InnerException));
        Assert.Equal(1, invalidation.Count);
        Assert.Null(service.KeywordIndex.Held);
    }

    private static async Task<RulesSupportImport?> ObserveAsync(CatalogKeywordTestHost host)
    {
        await using var context = await host.Contexts.CreateDbContextAsync(TestContext.Current.CancellationToken);
        return await CatalogKeywordBrowseIndex.ObserveAsync(context, TestContext.Current.CancellationToken);
    }

    /// <summary>Inserts a synthetic card holding <paramref name="keywordsJson"/>, with <paramref name="payloadFields"/> merged into its payload.</summary>
    private static string Insert(Guid id, string name, string keywordsJson, string payloadFields = "")
    {
        return $$"""
            {{CatalogKeywordTestHost.InsertCardSql(id, name, [])}}
            UPDATE public.catalog_oracle_cards
            SET payload = payload || '{"keywords": {{keywordsJson}}{{payloadFields}}}'::jsonb
            WHERE id = '{{id:D}}';
            """;
    }

    private Task DeleteAsync(params Guid[] ids)
    {
        return fixture.ExecuteMigratorAsync(
            $"DELETE FROM public.catalog_oracle_cards WHERE id IN ({string.Join(", ", ids.Select(static id => $"'{id:D}'"))});",
            CancellationToken.None);
    }

    /// <summary>
    /// The host's contexts, handed out to a build only once <see cref="Gate"/> opens, and failing
    /// the first <see cref="FailuresLeft"/> builds.
    /// </summary>
    private sealed class ScriptedContexts(IDbContextFactory<CatalogDbContext> inner) : IDbContextFactory<CatalogDbContext>
    {
        public const string FailureMessage = "Scripted build failure.";

        private int _failuresLeft;

        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Gate { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int FailuresLeft
        {
            get => Volatile.Read(ref _failuresLeft);
            init => _failuresLeft = value;
        }

        public CatalogDbContext CreateDbContext() => inner.CreateDbContext();

        public async Task<CatalogDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default)
        {
            Entered.TrySetResult();
            await Gate.Task.WaitAsync(cancellationToken);
            if (Interlocked.Decrement(ref _failuresLeft) >= 0)
            {
                throw new InvalidOperationException(FailureMessage);
            }

            return inner.CreateDbContext();
        }
    }

    /// <summary>The production context options over the web role, with <paramref name="interceptor"/> first.</summary>
    private sealed class InterceptedContexts(NpgsqlDataSource dataSource, IInterceptor interceptor) : IDbContextFactory<CatalogDbContext>
    {
        public CatalogDbContext CreateDbContext()
        {
            var options = new DbContextOptionsBuilder<CatalogDbContext>();
            options.UseNpgsql(dataSource);
            options.UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking);
            options.AddInterceptors(interceptor, ReadOnlyCommandInterceptor.Instance);
            return new CatalogDbContext(options.Options);
        }
    }

    /// <summary>Holds the first index build's browse read, after its import read, until <see cref="Gate"/> opens.</summary>
    private sealed class HoldIndexRead : DbCommandInterceptor
    {
        private int _held;

        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Gate { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("AS \"Keywords\"", StringComparison.Ordinal) && Interlocked.Exchange(ref _held, 1) == 0)
            {
                Entered.TrySetResult();
                await Gate.Task.WaitAsync(cancellationToken);
            }

            return result;
        }
    }

    /// <summary>Denies the index build's browse read as a revoked privilege would.</summary>
    private sealed class DenyIndexRead : DbCommandInterceptor
    {
        public static readonly DenyIndexRead Instance = new();

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("AS \"Keywords\"", StringComparison.Ordinal))
            {
                throw new PostgresException("permission denied for table catalog_oracle_cards", "ERROR", "ERROR", PostgresErrorCodes.InsufficientPrivilege);
            }

            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }
    }
}
