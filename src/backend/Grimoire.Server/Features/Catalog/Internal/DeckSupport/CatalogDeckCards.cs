using System.Collections.Immutable;
using System.Data;
using System.Text.Json;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.Persistence;
using Grimoire.Server.Features.Catalog.Internal.Rules;
using Grimoire.Server.Features.Catalog.Internal.Summaries;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using NpgsqlTypes;

namespace Grimoire.Server.Features.Catalog.Internal.DeckSupport;

/// <summary>
/// <see cref="ICatalogDeckCards"/> over the catalog tables. One read-only
/// <c>REPEATABLE READ</c> transaction reads the catalog data date, then the cards with their
/// featured prints, then the requested prints, and only for cards whose legalities the one
/// candidate print cannot settle, their prints.
/// </summary>
internal sealed class CatalogDeckCards(
    IDbContextFactory<CatalogDbContext> contexts,
    ICatalogReadiness readiness,
    ICatalogReadinessInvalidation readinessInvalidation,
    TimeProvider timeProvider) : ICatalogDeckCards, IRulesSupportCardReads
{
    /// <summary>
    /// The payload fields the special-print and release rules read, as a JSON object; a
    /// missing key reads as JSON <c>null</c>, which both rules treat as absent.
    /// </summary>
    private const string RulePayload = """
        jsonb_build_object(
                   'layout', p.payload -> 'layout',
                   'set_type', p.payload -> 'set_type',
                   'set_name', p.payload -> 'set_name',
                   'type_line', p.payload -> 'type_line',
                   'oracle_text', p.payload -> 'oracle_text',
                   'mana_cost', p.payload -> 'mana_cost',
                   'released_at', p.payload -> 'released_at')::text
        """;

    /// <summary>
    /// The requested MTG Oracle cards, each with its featured print and at most one candidate
    /// print: one whose stored release date is on or before today and, with a known catalog
    /// data date, before that date, and whose columns do not mark it possibly special. A
    /// candidate the full special-print rule confirms settles the card on stored legalities.
    /// </summary>
    internal const string CardsSql = $"""
        SELECT c.id AS "Id", c.name AS "Name", c.face_names AS "FaceNames", c.payload::text AS "Payload",
               featured.id AS "FeaturedId", featured.set_code AS "FeaturedSetCode",
               featured.set_name AS "FeaturedSetName", featured.collector_number AS "FeaturedCollectorNumber",
               featured.rarity AS "FeaturedRarity", featured.icon_svg_uri AS "FeaturedIconSvgUri",
               featured.image_uri AS "FeaturedImageUri", featured.price_usd AS "FeaturedPriceUsd",
               candidate.released_at AS "CandidateReleasedAt", candidate.layout AS "CandidateLayout",
               candidate.set_type AS "CandidateSetType", candidate.set_name AS "CandidateSetName",
               candidate.rule_payload AS "CandidatePayload"
        FROM public.catalog_oracle_cards AS c
        LEFT JOIN public.catalog_prints AS featured
          ON featured.id = c.featured_print_id
         AND featured.game = 'mtg'
         AND featured.provider = 'scryfall'
        LEFT JOIN LATERAL (
            SELECT p.released_at, p.layout, p.set_type, p.set_name,
                   {RulePayload} AS rule_payload
            FROM public.catalog_prints AS p
            WHERE p.oracle_card_id = c.id
              AND p.game = 'mtg'
              AND p.provider = 'scryfall'
              AND p.released_at <= @today
              AND (@data_date IS NULL OR p.released_at < @data_date)
              AND coalesce(p.set_type, '') NOT IN ('memorabilia', 'art_series')
              AND coalesce(p.layout, '') NOT IN ('art_series', 'token')
              AND lower(p.set_name) NOT LIKE '%art series%'
            LIMIT 1
        ) AS candidate ON true
        WHERE c.id = ANY(@oracle_card_ids)
          AND c.game = 'mtg'
          AND c.provider = 'scryfall'
        """;

    /// <summary>The requested MTG prints as a deck shows them.</summary>
    internal const string PrintsSql = """
        SELECT p.id AS "Id", p.oracle_card_id AS "OracleCardId", p.set_code AS "SetCode",
               p.set_name AS "SetName", p.collector_number AS "CollectorNumber", p.rarity AS "Rarity",
               p.icon_svg_uri AS "IconSvgUri", p.image_uri AS "ImageUri", p.price_usd AS "PriceUsd"
        FROM public.catalog_prints AS p
        WHERE p.id = ANY(@print_ids)
          AND p.game = 'mtg'
          AND p.provider = 'scryfall'
        """;

    /// <summary>Every MTG print of the cards no candidate settled, with the fields the rules read.</summary>
    internal const string ReleaseInputsSql = $"""
        SELECT p.oracle_card_id AS "OracleCardId", p.released_at AS "ReleasedAt", p.layout AS "Layout",
               p.set_type AS "SetType", p.set_name AS "SetName",
               {RulePayload} AS "Payload"
        FROM public.catalog_prints AS p
        WHERE p.oracle_card_id = ANY(@oracle_card_ids)
          AND p.game = 'mtg'
          AND p.provider = 'scryfall'
        """;

    private static readonly ImmutableSortedDictionary<string, string> NoLegalities =
        ImmutableSortedDictionary.Create<string, string>(StringComparer.Ordinal);

    public async Task<DeckCatalogCardsResult> GetAsync(
        IReadOnlyCollection<Guid> oracleCardIds,
        IReadOnlyCollection<Guid> printIds,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(oracleCardIds);
        ArgumentNullException.ThrowIfNull(printIds);

        if (oracleCardIds.Count == 0 && printIds.Count == 0)
        {
            return new DeckCatalogCardsResult.Available(
                new Dictionary<Guid, DeckCatalogCard>(),
                new Dictionary<Guid, DeckCatalogPrint>());
        }

        var observed = await readiness.GetAsync(cancellationToken);
        if (observed.State is CatalogState.Absent or CatalogState.Incompatible)
        {
            return new DeckCatalogCardsResult.Unavailable(observed.State);
        }

        try
        {
            return Available(await ReadAsync([.. oracleCardIds.Distinct()], [.. printIds.Distinct()], cancellationToken));
        }
        catch (Exception exception) when (CatalogReadFailures.IsPrivilegeDenied(exception))
        {
            // A privilege revoked after readiness passed: the catalog cannot be read, and the
            // cached available state must not outlive this read.
            readinessInvalidation.Invalidate();
            return new DeckCatalogCardsResult.Unavailable(CatalogState.Incompatible);
        }
    }

    /// <summary>
    /// One card for its rules support: the facts <see cref="GetAsync"/> returns for it, withheld
    /// legalities included, with its stored Commander legality and the catalog data time, all
    /// from the one read-only transaction. Readiness and a revoked privilege answer as
    /// <see cref="GetAsync"/> answers them.
    /// </summary>
    public async Task<CatalogRulesSupportCard> GetRulesSupportCardAsync(Guid oracleCardId, CancellationToken cancellationToken)
    {
        var observed = await readiness.GetAsync(cancellationToken);
        if (observed.State is CatalogState.Absent or CatalogState.Incompatible)
        {
            return new CatalogRulesSupportCard.Unavailable(observed.State, observed.Reason);
        }

        CardsRead read;
        try
        {
            read = await ReadAsync([oracleCardId], [], cancellationToken);
        }
        catch (Exception exception) when (CatalogReadFailures.IsPrivilegeDenied(exception))
        {
            readinessInvalidation.Invalidate();
            return new CatalogRulesSupportCard.Unavailable(CatalogState.Incompatible, CatalogReadFailures.PrivilegeDeniedReason);
        }

        if (read.CardRows is not [var row])
        {
            return new CatalogRulesSupportCard.NotFound();
        }

        return new CatalogRulesSupportCard.Found(
            Facts(row, read.Withheld.Contains(row.Id)),
            Legalities(ProviderPayload.Parse(row.Payload))?.GetValueOrDefault("commander"),
            read.SourceUpdatedAt);
    }

    private static DeckCatalogCardsResult.Available Available(CardsRead read)
    {
        return new DeckCatalogCardsResult.Available(
            read.CardRows.ToDictionary(
                static row => row.Id,
                row => new DeckCatalogCard(Facts(row, read.Withheld.Contains(row.Id)), FeaturedPrint(row))),
            read.PrintRows.ToDictionary(
                static row => row.Id,
                static row => new DeckCatalogPrint(
                    row.Id,
                    row.OracleCardId,
                    row.SetCode,
                    row.SetName,
                    row.CollectorNumber,
                    row.Rarity,
                    row.IconSvgUri,
                    row.ImageUri,
                    row.PriceUsd)));
    }

    private async Task<CardsRead> ReadAsync(
        Guid[] oracleCardIds,
        Guid[] printIds,
        CancellationToken cancellationToken)
    {
        var today = DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime);

        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);
        await SetReadOnlyAsync(context, transaction, cancellationToken);

        // The data date first: every completed import replaces the whole catalog, so the
        // latest one's source time dates every row the reads below return.
        var sourceUpdatedAt = await CatalogImportAuditReads.LatestSuccessful(context)
            .Select(static import => import.SourceUpdatedAt)
            .FirstOrDefaultAsync(cancellationToken);
        var catalogDataDate = DeckLegalityRelease.CatalogDataDate(CatalogFreshness.Utc(sourceUpdatedAt));

        List<CardRow> cardRows = oracleCardIds.Length == 0
            ? []
            : await context.Database
                .SqlQueryRaw<CardRow>(
                    CardsSql,
                    UuidArray("oracle_card_ids", oracleCardIds),
                    Date("today", today),
                    Date("data_date", catalogDataDate))
                .ToListAsync(cancellationToken);

        List<PrintRow> printRows = printIds.Length == 0
            ? []
            : await context.Database
                .SqlQueryRaw<PrintRow>(PrintsSql, UuidArray("print_ids", printIds))
                .ToListAsync(cancellationToken);

        var unsettled = cardRows
            .Where(static row => !SettledByCandidate(row))
            .Select(static row => row.Id)
            .ToArray();
        List<ReleaseInputRow> releaseInputs = unsettled.Length == 0
            ? []
            : await context.Database
                .SqlQueryRaw<ReleaseInputRow>(ReleaseInputsSql, UuidArray("oracle_card_ids", unsettled))
                .ToListAsync(cancellationToken);
        var releasesByCard = releaseInputs.ToLookup(static row => row.OracleCardId);

        await transaction.RollbackAsync(cancellationToken);

        var withheld = unsettled
            .Where(id => DeckLegalityRelease.IsWithheld(
                releasesByCard[id].Select(static row => DeckPrintRelease.From(
                    row.ReleasedAt,
                    row.Layout,
                    row.SetType,
                    row.SetName,
                    ProviderPayload.Parse(row.Payload))),
                catalogDataDate,
                today))
            .ToHashSet();

        return new CardsRead(cardRows, printRows, withheld, CatalogFreshness.Utc(sourceUpdatedAt));
    }

    /// <summary>
    /// True when the card's candidate print is a released gameplay print dated before the
    /// catalog data date (the SQL bounds the date), so the stored legalities stand.
    /// </summary>
    private static bool SettledByCandidate(CardRow row)
    {
        return row.CandidatePayload is { } payload &&
               !SpecialPrintProductRule.IsSpecial(
                   ProviderPayload.Parse(payload),
                   row.CandidateLayout,
                   row.CandidateSetType,
                   row.CandidateSetName);
    }

    /// <summary>The card's raw values as stored; only the legality map can be withheld.</summary>
    internal static DeckCatalogCardFacts Facts(CardRow row, bool legalitiesWithheld)
    {
        var payload = ProviderPayload.Parse(row.Payload);
        return new DeckCatalogCardFacts
        {
            OracleCardId = DisplayPrintProductRule.IdKey(row.Id),
            Name = row.Name,
            FaceNames = [.. row.FaceNames],
            Layout = payload.GetString("layout"),
            OracleText = payload.GetString("oracle_text"),
            Power = payload.GetString("power"),
            Toughness = payload.GetString("toughness"),
            Loyalty = payload.GetString("loyalty"),
            Defense = payload.GetString("defense"),
            Keywords = Strings(payload, "keywords"),
            ColorIdentity = ColorIdentity(payload),
            Legalities = legalitiesWithheld ? NoLegalities : Legalities(payload),
            Cmc = payload.Get("cmc") is { ValueKind: JsonValueKind.Number } cmc && cmc.TryGetDecimal(out var value)
                ? value
                : null,
            PayloadName = payload.GetString("name"),
            PayloadManaCost = payload.GetString("mana_cost"),
            PayloadTypeLine = payload.GetString("type_line"),
            CardFaces = payload.Get("card_faces") is { ValueKind: JsonValueKind.Array } faces
                ? [.. faces.EnumerateArray().Select(static face => Face(new ProviderPayload(face)))]
                : null
        };
    }

    private static DeckCatalogCardFace Face(ProviderPayload face)
    {
        return new DeckCatalogCardFace
        {
            Name = face.GetString("name"),
            ManaCost = face.GetString("mana_cost"),
            TypeLine = face.GetString("type_line"),
            OracleText = face.GetString("oracle_text")
        };
    }

    /// <summary>The string items of an array value, or null when the value is not an array.</summary>
    private static ImmutableArray<string>? Strings(ProviderPayload payload, string key)
    {
        return payload.Get(key) is { ValueKind: JsonValueKind.Array }
            ? [.. payload.GetStrings(key)]
            : null;
    }

    /// <summary>
    /// The stored color identity: an empty list when the payload has no <c>color_identity</c>
    /// key (colorless), null when the key holds JSON <c>null</c> or a non-array
    /// (unavailable), otherwise every element in order, a non-string element kept as its raw
    /// JSON text so <c>[1]</c> stays distinct from <c>[]</c>.
    /// </summary>
    private static ImmutableArray<string>? ColorIdentity(ProviderPayload payload)
    {
        return payload.Get("color_identity") switch
        {
            null => [],
            { ValueKind: JsonValueKind.Array } items =>
            [
                .. items.EnumerateArray().Select(static item =>
                    item.ValueKind == JsonValueKind.String ? item.GetString()! : item.GetRawText())
            ],
            _ => null
        };
    }

    /// <summary>The string-valued legalities by format key, or null when the value is not an object.</summary>
    private static ImmutableSortedDictionary<string, string>? Legalities(ProviderPayload payload)
    {
        if (payload.Get("legalities") is not { ValueKind: JsonValueKind.Object } legalities)
        {
            return null;
        }

        var builder = ImmutableSortedDictionary.CreateBuilder<string, string>(StringComparer.Ordinal);
        foreach (var format in legalities.EnumerateObject())
        {
            if (format.Value.ValueKind == JsonValueKind.String)
            {
                builder[format.Name] = format.Value.GetString()!;
            }
        }

        return builder.ToImmutable();
    }

    private static DeckCatalogPrint? FeaturedPrint(CardRow row)
    {
        return row.FeaturedId is { } id
            ? new DeckCatalogPrint(
                id,
                row.Id,
                row.FeaturedSetCode!,
                row.FeaturedSetName!,
                row.FeaturedCollectorNumber!,
                row.FeaturedRarity,
                row.FeaturedIconSvgUri,
                row.FeaturedImageUri,
                row.FeaturedPriceUsd)
            : null;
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

    private static NpgsqlParameter Date(string name, DateOnly? value)
    {
        return new NpgsqlParameter(name, NpgsqlDbType.Date) { Value = value is { } date ? date : DBNull.Value };
    }

    /// <summary>What one transaction read: the cards, the prints, the cards whose legalities are withheld, and the catalog data time.</summary>
    private sealed record CardsRead(
        List<CardRow> CardRows,
        List<PrintRow> PrintRows,
        HashSet<Guid> Withheld,
        DateTimeOffset? SourceUpdatedAt);

    internal sealed record CardRow(
        Guid Id,
        string Name,
        string[] FaceNames,
        string Payload,
        Guid? FeaturedId,
        string? FeaturedSetCode,
        string? FeaturedSetName,
        string? FeaturedCollectorNumber,
        string? FeaturedRarity,
        string? FeaturedIconSvgUri,
        string? FeaturedImageUri,
        decimal? FeaturedPriceUsd,
        DateOnly? CandidateReleasedAt,
        string? CandidateLayout,
        string? CandidateSetType,
        string? CandidateSetName,
        string? CandidatePayload);

    internal sealed record PrintRow(
        Guid Id,
        Guid OracleCardId,
        string SetCode,
        string SetName,
        string CollectorNumber,
        string? Rarity,
        string? IconSvgUri,
        string? ImageUri,
        decimal? PriceUsd);

    internal sealed record ReleaseInputRow(
        Guid OracleCardId,
        DateOnly? ReleasedAt,
        string? Layout,
        string? SetType,
        string? SetName,
        string Payload);
}

/// <summary>The outcome of reading one card for its rules support.</summary>
internal abstract record CatalogRulesSupportCard
{
    private CatalogRulesSupportCard()
    {
    }

    /// <summary>
    /// The card's facts as the deck validator reads them, its stored Commander legality (read
    /// even when those facts' legalities are withheld), and the catalog data time.
    /// </summary>
    public sealed record Found(DeckCatalogCardFacts Facts, string? StoredCommanderLegality, DateTimeOffset? CatalogDataAsOf) : CatalogRulesSupportCard;

    /// <summary>No MTG Oracle card has the identifier.</summary>
    public sealed record NotFound : CatalogRulesSupportCard;

    /// <summary>
    /// The catalog cannot be read, in <paramref name="State"/> for <paramref name="Reason"/>:
    /// readiness's own reason, or <c>catalog_privilege_denied</c> after a <c>42501</c>.
    /// </summary>
    public sealed record Unavailable(CatalogState State, string Reason) : CatalogRulesSupportCard;
}

/// <summary>
/// One card's read for its rules support, which <see cref="CatalogDeckCards"/> answers; the rules
/// support read takes it through this seam so route tests can serve cards without a database.
/// </summary>
internal interface IRulesSupportCardReads
{
    /// <summary>The card's facts as the deck validator reads them, its stored Commander legality, and the catalog data time.</summary>
    Task<CatalogRulesSupportCard> GetRulesSupportCardAsync(Guid oracleCardId, CancellationToken cancellationToken);
}
