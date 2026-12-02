using System.Data;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.DeckSupport;
using Grimoire.Server.Features.Catalog.Internal.Persistence;
using Grimoire.Server.Features.Catalog.Internal.Rules;
using Grimoire.Server.Features.Catalog.Internal.Summaries;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using NpgsqlTypes;

namespace Grimoire.Server.Features.Catalog.Internal.RulesSupport;

/// <summary>
/// <see cref="IRulesSupportCardSource"/> over the catalog tables, modelled on the
/// Commander-legal card stream. One read-only <c>REPEATABLE READ</c> transaction reads the latest
/// completed import, the ordered identifiers of every card legal or restricted in at least one of
/// <see cref="LegalityProductRule.Formats"/>, then their stored values a batch at a time, so only
/// one batch of payloads is held at once. Cards legal nowhere are never read. Facts come from
/// <see cref="CatalogDeckCards.Facts"/> with nothing withheld.
/// </summary>
internal sealed class CatalogRulesSupportCards : IRulesSupportCardSource
{
    /// <summary>The cards one batch read loads.</summary>
    public const int DefaultBatchSize = 500;

    /// <summary>The statuses that make a card legal in a format; <c>banned</c>, <c>not_legal</c>, and an omitted format do not.</summary>
    internal static readonly string[] LegalStatuses = ["legal", "restricted"];

    /// <summary>
    /// Every MTG Oracle card whose stored legality is a legal status in at least one of the
    /// given formats, by identifier.
    /// </summary>
    internal const string OrderedIdsSql = """
        SELECT c.id AS "Value"
        FROM public.catalog_oracle_cards AS c
        WHERE c.game = 'mtg'
          AND c.provider = 'scryfall'
          AND EXISTS (
              SELECT 1
              FROM unnest(@formats) AS f(format)
              WHERE c.payload -> 'legalities' ->> f.format = ANY(@legal_statuses))
        ORDER BY c.id
        """;

    /// <summary>The stored values the facts read, for one batch of cards.</summary>
    internal const string BatchSql = """
        SELECT c.id AS "Id", c.name AS "Name", c.face_names AS "FaceNames", c.payload::text AS "Payload"
        FROM public.catalog_oracle_cards AS c
        WHERE c.id = ANY(@oracle_card_ids)
          AND c.game = 'mtg'
          AND c.provider = 'scryfall'
        """;

    private static readonly string[] FormatKeys = [.. LegalityProductRule.Formats.Select(static format => format.Key)];

    private readonly IDbContextFactory<CatalogDbContext> _contexts;
    private readonly ICatalogReadiness _readiness;
    private readonly ICatalogReadinessInvalidation _readinessInvalidation;
    private readonly int _batchSize;

    public CatalogRulesSupportCards(
        IDbContextFactory<CatalogDbContext> contexts,
        ICatalogReadiness readiness,
        ICatalogReadinessInvalidation readinessInvalidation)
        : this(contexts, readiness, readinessInvalidation, DefaultBatchSize)
    {
    }

    /// <summary>A stream with another batch size; dependency injection only sees the public constructor.</summary>
    internal CatalogRulesSupportCards(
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

    public async Task<RulesSupportObservation> ObserveAsync(CancellationToken cancellationToken)
    {
        var observed = await _readiness.GetAsync(cancellationToken);
        if (observed.State is CatalogState.Absent or CatalogState.Incompatible)
        {
            return new RulesSupportObservation.Unavailable(observed.State, observed.Reason);
        }

        try
        {
            await using var context = await _contexts.CreateDbContextAsync(cancellationToken);
            var import = await CatalogImportAuditReads.LatestSuccessful(context)
                .Select(static import => new { import.Id, import.FinishedAt, import.InsertedAt })
                .FirstOrDefaultAsync(cancellationToken);
            return new RulesSupportObservation.Observed(
                observed.State,
                import is null ? null : new RulesSupportImport(import.Id, import.FinishedAt, import.InsertedAt));
        }
        catch (Exception exception) when (CatalogReadFailures.IsPrivilegeDenied(exception))
        {
            // A privilege revoked after readiness passed: the cached available state must not
            // outlive this read.
            _readinessInvalidation.Invalidate();
            return new RulesSupportObservation.Unavailable(CatalogState.Incompatible, CatalogReadFailures.PrivilegeDeniedReason);
        }
    }

    public async Task<RulesSupportCardsRead> ReadAsync(IRulesSupportCardSink sink, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sink);

        var observed = await _readiness.GetAsync(cancellationToken);
        if (observed.State is CatalogState.Absent or CatalogState.Incompatible)
        {
            return new RulesSupportCardsRead.Unavailable(observed.State, observed.Reason);
        }

        await using var context = await _contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);
        await SetReadOnlyAsync(context, transaction, cancellationToken);

        // The import first: every completed import replaces the whole catalog, so the latest one
        // keys and dates every card the reads below return.
        var import = await CatalogImportAuditReads.LatestSuccessful(context)
            .Select(static import => new { import.Id, import.FinishedAt, import.InsertedAt, import.SourceUpdatedAt })
            .FirstOrDefaultAsync(cancellationToken);
        sink.Begin(
            import is null ? null : new RulesSupportImport(import.Id, import.FinishedAt, import.InsertedAt),
            CatalogFreshness.Utc(import?.SourceUpdatedAt));

        var orderedIds = await context.Database
            .SqlQueryRaw<Guid>(
                OrderedIdsSql,
                TextArray("formats", FormatKeys),
                TextArray("legal_statuses", LegalStatuses))
            .ToListAsync(cancellationToken);

        var visited = 0;
        foreach (var batch in orderedIds.Chunk(_batchSize))
        {
            var rows = await context.Database
                .SqlQueryRaw<FactsRow>(BatchSql, UuidArray("oracle_card_ids", batch))
                .ToDictionaryAsync(static row => row.Id, cancellationToken);

            // The snapshot that ordered the identifiers still holds every row they name.
            foreach (var id in batch)
            {
                sink.Add(Facts(rows[id]));
                visited++;
            }
        }

        await transaction.RollbackAsync(cancellationToken);
        return new RulesSupportCardsRead.Completed(visited);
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

    private static NpgsqlParameter TextArray(string name, string[] values)
    {
        return new NpgsqlParameter(name, NpgsqlDbType.Array | NpgsqlDbType.Text) { Value = values };
    }

    internal sealed record FactsRow(Guid Id, string Name, string[] FaceNames, string Payload);
}
