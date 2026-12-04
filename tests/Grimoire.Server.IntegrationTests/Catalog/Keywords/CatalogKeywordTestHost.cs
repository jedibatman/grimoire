using System.Text.Json;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.Persistence;
using Grimoire.Server.Features.Catalog.Internal.Reading;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Grimoire.Server.IntegrationTests.Catalog.Keywords;

/// <summary>
/// The keyword filter tests' own PostgreSQL collection: the catalog read fixture plus synthetic
/// keyword cards, which no other collection sees, so their counts stay put.
/// </summary>
[CollectionDefinition(Name)]
public sealed class CatalogKeywordPostgreSqlTestGroup : ICollectionFixture<PostgreSqlFixture>
{
    public const string Name = "catalog-keywords-postgresql";
}

/// <summary>
/// The real <see cref="CatalogReadService"/> with a keyword spelling cache the tests hold, over the
/// catalog read fixture plus <see cref="SyntheticCards"/>, read as the web role through the
/// production read-only interceptor with a statement capture and a fixed clock.
/// </summary>
internal sealed class CatalogKeywordTestHost : IAsyncDisposable
{
    /// <summary>The fixed clock: 2026-11-17 12:00 UTC, as the catalog read tests use.</summary>
    public static readonly DateTimeOffset FixedNow = CatalogReadTestHost.FixedNow;

    /// <summary>The template row every synthetic card copies: Lightning Bolt.</summary>
    private static readonly Guid Template = Guid.Parse("4457ed35-7c10-48c8-9776-456485fdf070");

    /// <summary>
    /// Synthetic Oracle cards with chosen keyword lists, each copied from <see cref="Template"/> with
    /// no featured print. <c>Skjærstep</c> is a synthetic keyword with a non-ASCII lowercase letter.
    /// </summary>
    public static readonly IReadOnlyList<(Guid Id, string Name, string[] Keywords)> SyntheticCards =
    [
        (Guid.Parse("70000000-0000-4000-8000-00000000c001"), "Keyword Probe Marsh", ["Swampwalk"]),
        (Guid.Parse("70000000-0000-4000-8000-00000000c002"), "Keyword Probe Fen", ["Swampwalkers"]),
        (Guid.Parse("70000000-0000-4000-8000-00000000c003"), "Keyword Probe Shore", ["islandwalk", "Trample"]),
        (Guid.Parse("70000000-0000-4000-8000-00000000c004"), "Keyword Probe Fjord", ["Skjærstep"]),
    ];

    private CatalogKeywordTestHost(NpgsqlDataSource dataSource)
    {
        DataSource = dataSource;
        Statements = new CatalogReadTestHost.StatementCapture();
        Spellings = new CatalogKeywordSpellings();
        Clock = new ManualTimeProvider(FixedNow);
        Contexts = new CapturingContextFactory(dataSource, Statements);
        Service = new CatalogReadService(
            Contexts,
            new CatalogReadTestHost.RecordingInvalidation(),
            Clock,
            Spellings);
    }

    public NpgsqlDataSource DataSource { get; }

    public CatalogReadTestHost.StatementCapture Statements { get; }

    public CatalogKeywordSpellings Spellings { get; }

    /// <summary>The read service's clock, which the browse-index tests move across UTC midnight.</summary>
    public ManualTimeProvider Clock { get; }

    /// <summary>The production context options over the web role, with the statement capture.</summary>
    public IDbContextFactory<CatalogDbContext> Contexts { get; }

    public CatalogReadService Service { get; }

    public static async Task<CatalogKeywordTestHost> CreateAsync(PostgreSqlFixture fixture)
    {
        ArgumentNullException.ThrowIfNull(fixture);
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.EnsureCatalogDataAsync(cancellationToken);
        await fixture.ExecuteMigratorAsync(InsertSyntheticCardsSql(), cancellationToken);
        return new CatalogKeywordTestHost(NpgsqlDataSource.Create(fixture.WebConnectionString));
    }

    public Task<CatalogSearchResponse> SearchAsync(string query)
    {
        return Service.SearchAsync(CatalogReadTestHost.Search(query), DisplayLocales.EnglishUnitedStates, TestContext.Current.CancellationToken);
    }

    /// <summary>Every result of <paramref name="query"/>, across its pages.</summary>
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

    public ValueTask DisposeAsync()
    {
        Service.Dispose();
        return DataSource.DisposeAsync();
    }

    /// <summary>
    /// Inserts one synthetic Oracle card copied from <see cref="Template"/>, with no featured print,
    /// named <paramref name="name"/> and holding <paramref name="keywords"/>; an existing id is kept.
    /// </summary>
    public static string InsertCardSql(Guid id, string name, IReadOnlyList<string> keywords)
    {
        return $$"""
            INSERT INTO public.catalog_oracle_cards
                (id, game, provider, name, face_names, search_text, featured_print_id, print_count,
                 standard_family_print_count, payload, inserted_at, updated_at)
            SELECT '{{id:D}}', game, provider, '{{name}}', ARRAY['{{name}}']::character varying[],
                   '{{name.ToLowerInvariant()}}', NULL, 0, 0,
                   jsonb_set(jsonb_set(payload, '{keywords}', '{{JsonSerializer.Serialize(keywords)}}'::jsonb), '{name}', '"{{name}}"'::jsonb),
                   inserted_at, updated_at
            FROM public.catalog_oracle_cards
            WHERE id = '{{Template:D}}'
            ON CONFLICT (id) DO NOTHING;
            """;
    }

    private static string InsertSyntheticCardsSql()
    {
        return string.Join("\n", SyntheticCards.Select(static card => InsertCardSql(card.Id, card.Name, card.Keywords)));
    }

    /// <summary>The production catalog context options, with the statement capture first.</summary>
    private sealed class CapturingContextFactory(
        NpgsqlDataSource dataSource,
        CatalogReadTestHost.StatementCapture capture) : IDbContextFactory<CatalogDbContext>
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
