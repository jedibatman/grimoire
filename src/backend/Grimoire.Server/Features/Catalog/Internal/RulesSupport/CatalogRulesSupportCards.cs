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
/// <see cref="IRulesSupportCardSource"/> over the catalog tables. One read-only
/// <c>REPEATABLE READ</c> transaction reads the latest completed import, then every stored MTG
/// Oracle card in identifier order, in keyset batches, so each payload is read once and only one
/// batch of payloads is held at once. Only the cards
/// legal or restricted in at least one of <see cref="LegalityProductRule.Formats"/>
/// (<see cref="IsLegalAnywhere"/>) reach the sink. Facts come from
/// <see cref="CatalogDeckCards.Facts"/> with nothing withheld.
/// </summary>
internal sealed class CatalogRulesSupportCards : IRulesSupportCardSource
{
    /// <summary>The cards one batch read loads.</summary>
    public const int DefaultBatchSize = 500;

    /// <summary>The statuses that make a card legal in a format; <c>banned</c>, <c>not_legal</c>, and an omitted format do not.</summary>
    internal static readonly string[] LegalStatuses = ["legal", "restricted"];

    /// <summary>
    /// The stored values the facts read, for the next batch of MTG Oracle cards after
    /// <c>@after</c> in identifier order: a range scan on the primary key. The first batch starts
    /// after the nil identifier, which no stored card has.
    /// </summary>
    internal const string BatchSql = """
        SELECT c.id AS "Id", c.name AS "Name", c.face_names AS "FaceNames", c.payload::text AS "Payload"
        FROM public.catalog_oracle_cards AS c
        WHERE c.game = 'mtg'
          AND c.provider = 'scryfall'
          AND c.id > @after
        ORDER BY c.id
        LIMIT @batch_size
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

        var visited = 0;
        var after = Guid.Empty;
        while (true)
        {
            var rows = await context.Database
                .SqlQueryRaw<FactsRow>(
                    BatchSql,
                    new NpgsqlParameter("after", NpgsqlDbType.Uuid) { Value = after },
                    new NpgsqlParameter("batch_size", NpgsqlDbType.Integer) { Value = _batchSize })
                .ToListAsync(cancellationToken);

            foreach (var row in rows)
            {
                // Each payload is parsed once; a card legal nowhere is dropped here, as the
                // snapshot would drop it, so the sink and the count see only the legal cards.
                var facts = Facts(row);
                if (IsLegalAnywhere(facts))
                {
                    sink.Add(facts);
                    visited++;
                }
            }

            if (rows.Count < _batchSize)
            {
                break;
            }

            // The rows arrive in identifier order, so the last is the next batch's lower bound.
            after = rows[^1].Id;
        }

        await transaction.RollbackAsync(cancellationToken);
        return new RulesSupportCardsRead.Completed(visited);
    }

    /// <summary>
    /// True when the card's stored legality is <c>legal</c> or <c>restricted</c> in at least one of
    /// <see cref="LegalityProductRule.Formats"/>: the per-format rule <see cref="RulesSupportSnapshot"/>
    /// applies, so the cards this keeps are exactly the cards the snapshot keeps.
    /// </summary>
    internal static bool IsLegalAnywhere(DeckCatalogCardFacts facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        if (facts.Legalities is not { } legalities)
        {
            return false;
        }

        foreach (var key in FormatKeys)
        {
            if (legalities.GetValueOrDefault(key) is { } status && LegalStatuses.Contains(status, StringComparer.Ordinal))
            {
                return true;
            }
        }

        return false;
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

    internal sealed record FactsRow(Guid Id, string Name, string[] FaceNames, string Payload);
}
