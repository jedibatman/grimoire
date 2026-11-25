using System.Data;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.DeckSupport;
using Grimoire.Server.Features.Catalog.Internal.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using NpgsqlTypes;

namespace Grimoire.Server.Features.Catalog.Internal.PlaytestSupport;

/// <summary>
/// <see cref="ICatalogCommanderLegalCards"/> over the catalog tables. One read-only
/// <c>REPEATABLE READ</c> transaction reads the ordered identifiers of every Commander-legal
/// card, then their stored values a batch at a time, so only one batch of payloads is held
/// while the caller visits it. Facts come from <see cref="CatalogDeckCards.Facts"/> with
/// nothing withheld.
/// </summary>
internal sealed class CatalogCommanderLegalCards : ICatalogCommanderLegalCards
{
    /// <summary>The cards one batch read loads.</summary>
    public const int DefaultBatchSize = 500;

    /// <summary>
    /// Every MTG Oracle card whose stored Commander legality is <c>legal</c>, in stream order:
    /// the lowercased name in binary (UTF-8 byte) order, then the identifier.
    /// </summary>
    internal const string OrderedIdsSql = """
        SELECT c.id AS "Value"
        FROM public.catalog_oracle_cards AS c
        WHERE c.game = 'mtg'
          AND c.provider = 'scryfall'
          AND c.payload -> 'legalities' ->> 'commander' = 'legal'
        ORDER BY lower(c.name) COLLATE "C", c.id
        """;

    /// <summary>The stored values the facts read, for one batch of cards.</summary>
    internal const string BatchSql = """
        SELECT c.id AS "Id", c.name AS "Name", c.face_names AS "FaceNames", c.payload::text AS "Payload"
        FROM public.catalog_oracle_cards AS c
        WHERE c.id = ANY(@oracle_card_ids)
          AND c.game = 'mtg'
          AND c.provider = 'scryfall'
        """;

    private readonly IDbContextFactory<CatalogDbContext> _contexts;
    private readonly ICatalogReadiness _readiness;
    private readonly ICatalogReadinessInvalidation _readinessInvalidation;
    private readonly int _batchSize;

    public CatalogCommanderLegalCards(
        IDbContextFactory<CatalogDbContext> contexts,
        ICatalogReadiness readiness,
        ICatalogReadinessInvalidation readinessInvalidation)
        : this(contexts, readiness, readinessInvalidation, DefaultBatchSize)
    {
    }

    /// <summary>A stream with another batch size; dependency injection only sees the public constructor.</summary>
    internal CatalogCommanderLegalCards(
        IDbContextFactory<CatalogDbContext> contexts,
        ICatalogReadiness readiness,
        ICatalogReadinessInvalidation readinessInvalidation,
        int batchSize)
    {
        ArgumentNullException.ThrowIfNull(contexts);
        ArgumentNullException.ThrowIfNull(readiness);
        ArgumentNullException.ThrowIfNull(readinessInvalidation);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(batchSize);

        _contexts = contexts;
        _readiness = readiness;
        _readinessInvalidation = readinessInvalidation;
        _batchSize = batchSize;
    }

    public async Task<CatalogCommanderLegalCardsResult> ReadAsync(
        Func<DeckCatalogCardFacts, CancellationToken, ValueTask> visit,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(visit);

        var observed = await _readiness.GetAsync(cancellationToken);
        if (observed.State is CatalogState.Absent or CatalogState.Incompatible)
        {
            return new CatalogCommanderLegalCardsResult.Unavailable(observed.State);
        }

        CatalogDbContext? context = null;
        IDbContextTransaction? transaction = null;
        try
        {
            List<Guid> orderedIds;
            try
            {
                context = await _contexts.CreateDbContextAsync(cancellationToken);
                transaction = await context.Database.BeginTransactionAsync(
                    IsolationLevel.RepeatableRead,
                    cancellationToken);
                await SetReadOnlyAsync(context, transaction, cancellationToken);
                orderedIds = await context.Database
                    .SqlQueryRaw<Guid>(OrderedIdsSql)
                    .ToListAsync(cancellationToken);
            }
            catch (Exception exception) when (CatalogReadFailures.IsPrivilegeDenied(exception))
            {
                return Refused();
            }

            var visited = 0;
            foreach (var batch in orderedIds.Chunk(_batchSize))
            {
                Dictionary<Guid, FactsRow> rows;
                try
                {
                    rows = await context.Database
                        .SqlQueryRaw<FactsRow>(BatchSql, UuidArray("oracle_card_ids", batch))
                        .ToDictionaryAsync(static row => row.Id, cancellationToken);
                }
                catch (Exception exception) when (CatalogReadFailures.IsPrivilegeDenied(exception))
                {
                    // After a visit the caller holds a partial stream, which no result describes.
                    if (visited == 0)
                    {
                        return Refused();
                    }

                    _readinessInvalidation.Invalidate();
                    throw;
                }

                // The snapshot that ordered the identifiers still holds every row they name. The
                // visitor runs outside the catch, so whatever it throws propagates unchanged.
                foreach (var id in batch)
                {
                    await visit(Facts(rows[id]), cancellationToken);
                    visited++;
                }
            }

            await transaction.RollbackAsync(cancellationToken);
            return new CatalogCommanderLegalCardsResult.Completed(visited);
        }
        finally
        {
            if (transaction is not null)
            {
                await transaction.DisposeAsync();
            }

            if (context is not null)
            {
                await context.DisposeAsync();
            }
        }
    }

    /// <summary>
    /// A privilege revoked after readiness passed: the catalog cannot be read, and the cached
    /// available state must not outlive this read.
    /// </summary>
    private CatalogCommanderLegalCardsResult.Unavailable Refused()
    {
        _readinessInvalidation.Invalidate();
        return new CatalogCommanderLegalCardsResult.Unavailable(CatalogState.Incompatible);
    }

    /// <summary>The facts as <see cref="ICatalogDeckCards"/> builds them, with the stored legalities.</summary>
    private static DeckCatalogCardFacts Facts(FactsRow row)
    {
        return CatalogDeckCards.Facts(
            new CatalogDeckCards.CardRow(
                row.Id,
                row.Name,
                row.FaceNames,
                row.Payload,
                FeaturedId: null,
                FeaturedSetCode: null,
                FeaturedSetName: null,
                FeaturedCollectorNumber: null,
                FeaturedRarity: null,
                FeaturedIconSvgUri: null,
                FeaturedImageUri: null,
                FeaturedPriceUsd: null,
                CandidateReleasedAt: null,
                CandidateLayout: null,
                CandidateSetType: null,
                CandidateSetName: null,
                CandidatePayload: null),
            legalitiesWithheld: false);
    }

    /// <summary>
    /// Marks the transaction read-only on its own connection: the context's read-only
    /// interceptor admits only <c>SELECT</c> and <c>SHOW</c>, which cannot set it.
    /// </summary>
    private static async Task SetReadOnlyAsync(
        CatalogDbContext context,
        IDbContextTransaction transaction,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            "SET TRANSACTION READ ONLY",
            (NpgsqlConnection)context.Database.GetDbConnection(),
            (NpgsqlTransaction)transaction.GetDbTransaction());
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static NpgsqlParameter UuidArray(string name, Guid[] values)
    {
        return new NpgsqlParameter(name, NpgsqlDbType.Array | NpgsqlDbType.Uuid) { Value = values };
    }

    internal sealed record FactsRow(Guid Id, string Name, string[] FaceNames, string Payload);
}
