using System.Collections.Concurrent;
using System.Data.Common;
using System.Text.Json;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.Http;
using Grimoire.Server.Features.Catalog.Internal.Persistence;
using Grimoire.Server.Features.Catalog.Internal.Reading;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;

namespace Grimoire.Server.IntegrationTests.Catalog;

/// <summary>
/// The catalog read tests' own PostgreSQL collection: one fixture container that they
/// share. The tests only read, except the ones that revoke a privilege, which reset the
/// fixture afterwards, and the catalog data date tests, which set import source times
/// and restore them to the fixture's <c>null</c> in <c>finally</c>.
/// </summary>
[CollectionDefinition(Name)]
public sealed class CatalogReadPostgreSqlTestGroup : ICollectionFixture<PostgreSqlFixture>
{
    public const string Name = "catalog-read-postgresql";
}

/// <summary>
/// The real <see cref="CatalogReadService"/> over a migrated database holding the
/// read fixture, read as the web role, with the production
/// <see cref="ReadOnlyCommandInterceptor"/>, a fixed clock, a recording readiness
/// invalidation, and a statement capture.
/// </summary>
internal sealed class CatalogReadTestHost : IAsyncDisposable
{
    /// <summary>The fixed clock: 2026-11-17 12:00 UTC.</summary>
    public static readonly DateTimeOffset FixedNow = new(2026, 11, 17, 12, 0, 0, TimeSpan.Zero);

    private CatalogReadTestHost(NpgsqlDataSource dataSource, ManualTimeProvider clock)
    {
        DataSource = dataSource;
        Clock = clock;
        Statements = new StatementCapture();
        Invalidations = new RecordingInvalidation();
        Service = new CatalogReadService(new CapturingContextFactory(dataSource, Statements), Invalidations, clock);
    }

    public ManualTimeProvider Clock { get; }

    public StatementCapture Statements { get; }

    public RecordingInvalidation Invalidations { get; }

    public CatalogReadService Service { get; }

    /// <summary>The web-role data source every read of this host goes through.</summary>
    public NpgsqlDataSource DataSource { get; }

    /// <summary>
    /// A host over the fixture's database, which it first makes a migrated one
    /// holding the read fixture when a reset left it empty.
    /// </summary>
    public static async Task<CatalogReadTestHost> CreateAsync(PostgreSqlFixture fixture, DateTimeOffset? now = null)
    {
        ArgumentNullException.ThrowIfNull(fixture);

        await fixture.EnsureCatalogDataAsync(TestContext.Current.CancellationToken);
        return new CatalogReadTestHost(
            NpgsqlDataSource.Create(fixture.WebConnectionString),
            new ManualTimeProvider(now ?? FixedNow));
    }

    public static CatalogSearchRequest Search(string query)
    {
        var binding = CatalogParameterBinder.BindSearch(new QueryString(query.Length == 0 ? string.Empty : "?" + query));
        Assert.False(binding.QueryTooLong);
        return binding.Request!;
    }

    public Task<CatalogSearchResponse> SearchAsync(string query, string locale = DisplayLocales.EnglishUnitedStates)
    {
        return Service.SearchAsync(Search(query), locale, TestContext.Current.CancellationToken);
    }

    public async Task<IReadOnlyList<CatalogOracleCardSummary>> AllAsync(string query)
    {
        var results = new List<CatalogOracleCardSummary>();
        for (var page = 1; ; page++)
        {
            var separator = query.Length == 0 ? string.Empty : "&";
            var response = await SearchAsync($"{query}{separator}page={page}");
            results.AddRange(response.Data);
            if (!response.Meta.HasMore)
            {
                return results;
            }
        }
    }

    public async Task<IReadOnlyList<string>> NamesAsync(string query)
    {
        return [.. (await AllAsync(query)).Select(static card => card.Name)];
    }

    public Task<CatalogOracleCardDetail?> CardAsync(Guid id, string locale = DisplayLocales.EnglishUnitedStates)
    {
        return Service.GetCardAsync(new CatalogIdentifier(id), locale, TestContext.Current.CancellationToken);
    }

    public Task<CatalogGroupedPrints?> PrintsAsync(Guid id, string locale = DisplayLocales.EnglishUnitedStates)
    {
        return Service.GetGroupedPrintsAsync(new CatalogIdentifier(id), locale, TestContext.Current.CancellationToken);
    }

    public Task<CatalogIndividualPrint?> PrintAsync(Guid id, string locale = DisplayLocales.EnglishUnitedStates)
    {
        return Service.GetPrintAsync(new CatalogIdentifier(id), locale, TestContext.Current.CancellationToken);
    }

    public Task<CatalogFilterOptions> FilterOptionsAsync()
    {
        return Service.GetFilterOptionsAsync(DisplayLocales.EnglishUnitedStates, TestContext.Current.CancellationToken);
    }

    /// <summary>Serializes a representation as both transports would, for wire-level checks.</summary>
    public static JsonElement Wire<T>(T value)
    {
        return JsonSerializer.SerializeToElement(value, WireOptions);
    }

    private static readonly JsonSerializerOptions WireOptions = new(JsonSerializerDefaults.Web);

    public async ValueTask DisposeAsync()
    {
        await DataSource.DisposeAsync();
    }

    /// <summary>Records every command text the catalog context sends, and can cancel a read mid-flight.</summary>
    internal sealed class StatementCapture : DbCommandInterceptor
    {
        private readonly ConcurrentQueue<string> _statements = new();

        public IReadOnlyList<string> All => [.. _statements];

        /// <summary>Cancelled when the next command starts, then cleared.</summary>
        public CancellationTokenSource? CancelOnNextCommand { get; set; }

        public void Clear() => _statements.Clear();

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

        private void Record(DbCommand command)
        {
            _statements.Enqueue(command.CommandText);
            if (CancelOnNextCommand is { } cancellation)
            {
                CancelOnNextCommand = null;
                cancellation.Cancel();
            }
        }
    }

    internal sealed class RecordingInvalidation : ICatalogReadinessInvalidation
    {
        private int _count;

        public int Count => Volatile.Read(ref _count);

        public void Invalidate() => Interlocked.Increment(ref _count);
    }

    /// <summary>
    /// The production catalog context options (no tracking, the read-only interceptor), with
    /// the statement capture registered first so it records every command the read-only
    /// interceptor then admits or refuses.
    /// </summary>
    private sealed class CapturingContextFactory(
        NpgsqlDataSource dataSource,
        StatementCapture capture) : IDbContextFactory<CatalogDbContext>
    {
        public CatalogDbContext CreateDbContext()
        {
            var options = new DbContextOptionsBuilder<CatalogDbContext>();
            options.UseNpgsql(dataSource);
            options.UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking);
            options.AddInterceptors(capture, ReadOnlyCommandInterceptor.Instance);
            return new CatalogDbContext(options.Options);
        }
    }
}
