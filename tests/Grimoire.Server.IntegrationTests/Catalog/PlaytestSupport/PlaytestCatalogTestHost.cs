using System.Data.Common;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.Persistence;
using Grimoire.Server.Features.Catalog.Internal.PlaytestSupport;
using Grimoire.Server.Features.Catalog.Internal.Reading;
using Grimoire.Server.Features.Catalog.Internal.RulesSupport;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.IntegrationTests.Catalog.DeckSupport;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;

namespace Grimoire.Server.IntegrationTests.Catalog.PlaytestSupport;

/// <summary>
/// The Commander-legal card stream and the Oracle name lookup over the deck catalog host's
/// database (the catalog fixture plus the deck supplement), read as the web role, with a
/// statement capture on their own context and the deck card reader alongside for comparison.
/// </summary>
internal sealed class PlaytestCatalogTestHost : IAsyncDisposable
{
    private PlaytestCatalogTestHost(DeckCatalogTestHost deck)
    {
        Deck = deck;
        Statements = new DeckCatalogTestHost.StatementCapture();
        Invalidations = new RecordingReadinessInvalidation();
        Faults = new ReaderFault();
        Contexts = new CapturingContextFactory(deck.DataSource, Statements, Faults);
        Names = new CatalogOracleNameLookup(Contexts, deck.Readiness, Invalidations);
    }

    /// <summary>The deck host: its database, readiness, and deck card reader.</summary>
    public DeckCatalogTestHost Deck { get; }

    public DeckCatalogTestHost.StatementCapture Statements { get; }

    public RecordingReadinessInvalidation Invalidations { get; }

    /// <summary>A failure the next query on the host's context throws instead of running.</summary>
    public ReaderFault Faults { get; }

    public CatalogOracleNameLookup Names { get; }

    private IDbContextFactory<CatalogDbContext> Contexts { get; }

    public static async Task<PlaytestCatalogTestHost> CreateAsync(
        PostgreSqlFixture fixture,
        ICatalogReadiness? readiness = null)
    {
        return new PlaytestCatalogTestHost(await DeckCatalogTestHost.CreateAsync(fixture, readiness));
    }

    /// <summary>The stream with the given batch size, on the host's context, readiness, and invalidation.</summary>
    public CatalogCommanderLegalCards LegalCards(int batchSize = CatalogCommanderLegalCards.DefaultBatchSize)
    {
        return new CatalogCommanderLegalCards(Contexts, Deck.Readiness, Invalidations, batchSize);
    }

    /// <summary>
    /// The catalog read service on the host's context, readiness invalidation, and clock, with its
    /// own keyword spelling cache, as the list operation runs it.
    /// </summary>
    public CatalogReadService CatalogReads()
    {
        return new CatalogReadService(Contexts, Invalidations, Deck.Clock, new CatalogKeywordSpellings());
    }

    /// <summary>
    /// The mechanic support contract on the host's readiness and <paramref name="catalogReads"/>,
    /// with <paramref name="supportReads"/> as its rules support snapshot.
    /// </summary>
    public CatalogMechanicSupport MechanicSupport(CatalogReadService catalogReads, IRulesSupportReads supportReads)
    {
        return new CatalogMechanicSupport(Deck.Readiness, supportReads, catalogReads);
    }

    /// <summary>Streams every Commander-legal card and returns the visited facts in order.</summary>
    public async Task<IReadOnlyList<DeckCatalogCardFacts>> StreamAsync(int batchSize = CatalogCommanderLegalCards.DefaultBatchSize)
    {
        var visited = new List<DeckCatalogCardFacts>();
        var result = await LegalCards(batchSize).ReadAsync(
            (facts, _) =>
            {
                visited.Add(facts);
                return ValueTask.CompletedTask;
            },
            TestContext.Current.CancellationToken);

        Assert.Equal(new CatalogCommanderLegalCardsResult.Completed(visited.Count), result);
        return visited;
    }

    /// <summary>The matches of a lookup the catalog could answer.</summary>
    public async Task<IReadOnlyDictionary<string, IReadOnlyList<CatalogOracleNameMatch>>> LookupAsync(params string[] nameKeys)
    {
        var result = await Names.LookupAsync(nameKeys, TestContext.Current.CancellationToken);
        return Assert.IsType<CatalogOracleNameLookupResult.Available>(result).MatchesByNameKey;
    }

    /// <summary>Every Oracle card row as stored, read directly as the web role.</summary>
    public async Task<IReadOnlyList<StoredOracleCard>> StoredOracleCardsAsync()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var command = Deck.DataSource.CreateCommand(
            "SELECT id, game, provider, name, payload::text FROM public.catalog_oracle_cards");
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var cards = new List<StoredOracleCard>();
        while (await reader.ReadAsync(cancellationToken))
        {
            cards.Add(new StoredOracleCard(
                reader.GetGuid(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.GetString(4)));
        }

        return cards;
    }

    public ValueTask DisposeAsync()
    {
        return Deck.DisposeAsync();
    }

    internal sealed record StoredOracleCard(Guid Id, string Game, string Provider, string Name, string Payload);

    /// <summary>
    /// Throws an armed failure from the next query instead of sending it, so a test can fail
    /// a read at an exact point in a stream.
    /// </summary>
    internal sealed class ReaderFault : DbCommandInterceptor
    {
        private Exception? _armed;

        public void Arm(Exception failure)
        {
            Volatile.Write(ref _armed, failure);
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            return Interlocked.Exchange(ref _armed, null) is { } failure
                ? throw failure
                : ValueTask.FromResult(result);
        }
    }

    /// <summary>
    /// The production catalog context options, with the capture and the fault registered
    /// before the read-only interceptor.
    /// </summary>
    private sealed class CapturingContextFactory(
        NpgsqlDataSource dataSource,
        DeckCatalogTestHost.StatementCapture capture,
        ReaderFault fault)
        : IDbContextFactory<CatalogDbContext>
    {
        public CatalogDbContext CreateDbContext()
        {
            var options = new DbContextOptionsBuilder<CatalogDbContext>();
            options.UseNpgsql(dataSource);
            options.UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking);
            options.AddInterceptors(capture, fault, ReadOnlyCommandInterceptor.Instance);
            return new CatalogDbContext(options.Options);
        }
    }
}
