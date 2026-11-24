using System.Data.Common;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.Rules;
using Npgsql;
using NpgsqlTypes;

namespace Grimoire.Server.Features.Catalog.Internal.DeckSupport;

/// <summary>
/// <see cref="ICatalogImportResolver"/> over the catalog tables, on the caller's transaction.
/// Resolution reads with at most two set-based queries, one for every complete print hint and
/// one for every name, and decides each row in memory from the rows its own keys matched, so a
/// row resolves the same alone or among a thousand others.
/// </summary>
internal sealed class CatalogImportResolver(ICatalogReadiness readiness) : ICatalogImportResolver
{
    /// <summary>
    /// Every MTG print matching a requested (set code, collector number) pair, with its Oracle
    /// card's names and the payload fields the special-print rule reads.
    /// </summary>
    internal const string PrintHintSql = """
        SELECT hint.set_key, hint.collector_key,
               p.id, p.oracle_card_id, p.set_code, p.collector_number,
               p.layout, p.set_type, p.set_name,
               jsonb_build_object(
                   'layout', p.payload -> 'layout',
                   'set_type', p.payload -> 'set_type',
                   'set_name', p.payload -> 'set_name',
                   'type_line', p.payload -> 'type_line',
                   'oracle_text', p.payload -> 'oracle_text',
                   'mana_cost', p.payload -> 'mana_cost')::text,
               c.name, c.face_names
        FROM unnest(@set_keys, @collector_keys) AS hint(set_key, collector_key)
        JOIN public.catalog_prints AS p
          ON upper(p.set_code) = hint.set_key
         AND lower(p.collector_number) = hint.collector_key
         AND p.game = 'mtg'
         AND p.provider = 'scryfall'
        JOIN public.catalog_oracle_cards AS c
          ON c.id = p.oracle_card_id
         AND c.game = 'mtg'
         AND c.provider = 'scryfall'
        """;

    /// <summary>
    /// Every nonspecial MTG Oracle card whose name or a face name, lowercased with whitespace
    /// runs collapsed, equals a requested key. Each card's names are normalized once and
    /// joined to the keys, so the cost does not grow with keys times cards.
    /// </summary>
    // Matching relies on PostgreSQL lower() agreeing with TextCaseMapping.Downcase, which keys the import names.
    internal const string NameSql = """
        SELECT DISTINCT named.name_key, named.id, named.name
        FROM (
            SELECT c.id, c.name, regexp_replace(lower(c.name), '\s+', ' ', 'g') AS name_key
            FROM public.catalog_oracle_cards AS c
            WHERE c.game = 'mtg'
              AND c.provider = 'scryfall'
              AND coalesce(c.payload ->> 'layout', '') <> 'art_series'
              AND coalesce(c.payload ->> 'set_type', '') NOT IN ('art_series', 'memorabilia')
            UNION ALL
            SELECT c.id, c.name, regexp_replace(lower(face.face_name), '\s+', ' ', 'g')
            FROM public.catalog_oracle_cards AS c
            CROSS JOIN LATERAL unnest(c.face_names) AS face(face_name)
            WHERE c.game = 'mtg'
              AND c.provider = 'scryfall'
              AND coalesce(c.payload ->> 'layout', '') <> 'art_series'
              AND coalesce(c.payload ->> 'set_type', '') NOT IN ('art_series', 'memorabilia')
        ) AS named
        JOIN unnest(@name_keys) AS wanted(name_key) ON wanted.name_key = named.name_key
        """;

    /// <summary>Key-share locks on the requested Oracle card rows, in ascending id order.</summary>
    internal const string LockOracleCardsSql = """
        SELECT c.id
        FROM public.catalog_oracle_cards AS c
        WHERE c.id = ANY(@ids)
          AND c.game = 'mtg'
          AND c.provider = 'scryfall'
        ORDER BY c.id
        FOR KEY SHARE
        """;

    /// <summary>Key-share locks on the requested print rows, in ascending id order.</summary>
    internal const string LockPrintsSql = """
        SELECT p.id
        FROM public.catalog_prints AS p
        WHERE p.id = ANY(@ids)
          AND p.game = 'mtg'
          AND p.provider = 'scryfall'
        ORDER BY p.id
        FOR KEY SHARE
        """;

    public async Task<DeckCatalogResolutionResult> ResolveAsync(
        IReadOnlyList<DeckCatalogImportRow> rows,
        DbTransaction transaction,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(transaction);

        var observed = await readiness.GetAsync(cancellationToken);
        if (observed.State != CatalogState.Available || !observed.GeneralReady)
        {
            return new DeckCatalogResolutionResult.CatalogNotSynced();
        }

        var requests = rows.Select(static row => RowRequest.From(row)).ToList();
        var hints = await ReadPrintHintsAsync(requests, transaction, cancellationToken);
        var names = await ReadNamesAsync(requests, transaction, cancellationToken);

        return new DeckCatalogResolutionResult.Resolved(
            [.. requests.Select(request => request.Hint is { } hint
                ? ResolveByPrintHint(request.NameKey, hint, hints)
                : ResolveByName(request.NameKey, names))]);
    }

    public async Task<DeckCatalogReferenceLocks> LockReferencesAsync(
        IReadOnlyCollection<Guid> oracleCardIds,
        IReadOnlyCollection<Guid> printIds,
        DbTransaction transaction,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(oracleCardIds);
        ArgumentNullException.ThrowIfNull(printIds);
        ArgumentNullException.ThrowIfNull(transaction);

        var missingOracleCards = await LockAsync(LockOracleCardsSql, oracleCardIds, transaction, cancellationToken);
        var missingPrints = await LockAsync(LockPrintsSql, printIds, transaction, cancellationToken);
        return new DeckCatalogReferenceLocks(missingOracleCards, missingPrints);
    }

    private static DeckCatalogRowResolution ResolveByPrintHint(
        string nameKey,
        HintKey hint,
        ILookup<HintKey, HintPrint> hints)
    {
        // Special prints never match; the print's Oracle card must also carry the row's name.
        var prints = hints[hint]
            .Where(static print => !print.IsSpecial)
            .Where(print => print.OracleNameKeys.Contains(nameKey))
            .ToList();
        var oracleCards = Distinct(prints.Select(static print => print.OracleCard));

        return oracleCards.Count switch
        {
            0 => Unresolved(matchedByPrintHint: true),
            1 => new DeckCatalogRowResolution(
                DeckCatalogResolutionStatus.Resolved,
                MatchedByPrintHint: true,
                oracleCards[0],
                ChoosePrint(prints).Id,
                [],
                prints.Count > 1 ? [DeckCatalogResolutionWarnings.MultiplePrintsSameOracle] : []),
            _ => Ambiguous(oracleCards, matchedByPrintHint: true)
        };
    }

    private static DeckCatalogRowResolution ResolveByName(string nameKey, ILookup<string, DeckCatalogOracleCard> names)
    {
        var oracleCards = Distinct(names[nameKey]);
        return oracleCards.Count switch
        {
            0 => Unresolved(matchedByPrintHint: false),
            1 => new DeckCatalogRowResolution(
                DeckCatalogResolutionStatus.Resolved,
                MatchedByPrintHint: false,
                oracleCards[0],
                CatalogPrintId: null,
                [],
                []),
            _ => Ambiguous(oracleCards, matchedByPrintHint: false)
        };
    }

    /// <summary>
    /// The chosen print among one Oracle card's hint matches: by stored set code, the natural
    /// sort key of the collector number, then identifier.
    /// </summary>
    internal static HintPrint ChoosePrint(IReadOnlyCollection<HintPrint> prints)
    {
        return prints
            .OrderBy(static print => print, Comparer<HintPrint>.Create(static (left, right) =>
            {
                var compared = CatalogText.CompareBinary(left.SetCode, right.SetCode);
                if (compared == 0)
                {
                    compared = DisplayPrintProductRule.CompareNatural(left.CollectorNumber, right.CollectorNumber);
                }

                return compared != 0
                    ? compared
                    : string.CompareOrdinal(DisplayPrintProductRule.IdKey(left.Id), DisplayPrintProductRule.IdKey(right.Id));
            }))
            .First();
    }

    /// <summary>Candidates by Oracle name in binary order, then identifier.</summary>
    internal static List<DeckCatalogOracleCard> Distinct(IEnumerable<DeckCatalogOracleCard> cards)
    {
        return [.. cards
            .DistinctBy(static card => card.Id)
            .Order(Comparer<DeckCatalogOracleCard>.Create(static (left, right) =>
            {
                var compared = CatalogText.CompareBinary(left.Name, right.Name);
                return compared != 0
                    ? compared
                    : string.CompareOrdinal(DisplayPrintProductRule.IdKey(left.Id), DisplayPrintProductRule.IdKey(right.Id));
            }))];
    }

    private static DeckCatalogRowResolution Unresolved(bool matchedByPrintHint)
    {
        return new DeckCatalogRowResolution(
            DeckCatalogResolutionStatus.Unresolved,
            matchedByPrintHint,
            OracleCard: null,
            CatalogPrintId: null,
            [],
            []);
    }

    private static DeckCatalogRowResolution Ambiguous(List<DeckCatalogOracleCard> candidates, bool matchedByPrintHint)
    {
        return new DeckCatalogRowResolution(
            DeckCatalogResolutionStatus.Ambiguous,
            matchedByPrintHint,
            OracleCard: null,
            CatalogPrintId: null,
            candidates,
            []);
    }

    private static async Task<ILookup<HintKey, HintPrint>> ReadPrintHintsAsync(
        List<RowRequest> requests,
        DbTransaction transaction,
        CancellationToken cancellationToken)
    {
        // A key PostgreSQL text cannot hold can equal no stored value, so it is not sent.
        var keys = requests
            .Select(static request => request.Hint)
            .OfType<HintKey>()
            .Where(static key => CatalogSearchProductRule.IsStorable(key.SetCode) &&
                                 CatalogSearchProductRule.IsStorable(key.CollectorNumber))
            .Distinct()
            .ToList();
        var prints = new List<HintPrint>();
        if (keys.Count == 0)
        {
            return prints.ToLookup(static print => print.Key);
        }

        await using var command = CreateCommand(transaction, PrintHintSql);
        AddTextArray(command, "set_keys", [.. keys.Select(static key => key.SetCode)]);
        AddTextArray(command, "collector_keys", [.. keys.Select(static key => key.CollectorNumber)]);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var key = new HintKey(reader.GetString(0), reader.GetString(1));
            var oracleName = reader.GetString(10);
            var faceNames = reader.GetFieldValue<string[]>(11);
            var payload = ProviderPayload.Parse(reader.GetString(9));
            prints.Add(new HintPrint(
                key,
                reader.GetGuid(2),
                new DeckCatalogOracleCard(reader.GetGuid(3), oracleName),
                reader.GetString(4),
                reader.GetString(5),
                SpecialPrintProductRule.IsSpecial(
                    payload,
                    reader.IsDBNull(6) ? null : reader.GetString(6),
                    reader.IsDBNull(7) ? null : reader.GetString(7),
                    reader.GetString(8)),
                faceNames.Prepend(oracleName).Select(DeckImportKeys.Name).ToHashSet(StringComparer.Ordinal)));
        }

        return prints.ToLookup(static print => print.Key);
    }

    private static async Task<ILookup<string, DeckCatalogOracleCard>> ReadNamesAsync(
        List<RowRequest> requests,
        DbTransaction transaction,
        CancellationToken cancellationToken)
    {
        var keys = requests
            .Where(static request => request.Hint is null && CatalogSearchProductRule.IsStorable(request.NameKey))
            .Select(static request => request.NameKey)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        var matches = new List<(string Key, DeckCatalogOracleCard Card)>();
        if (keys.Length == 0)
        {
            return matches.ToLookup(static match => match.Key, static match => match.Card, StringComparer.Ordinal);
        }

        await using var command = CreateCommand(transaction, NameSql);
        AddTextArray(command, "name_keys", keys);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            matches.Add((reader.GetString(0), new DeckCatalogOracleCard(reader.GetGuid(1), reader.GetString(2))));
        }

        return matches.ToLookup(static match => match.Key, static match => match.Card, StringComparer.Ordinal);
    }

    private static async Task<IReadOnlySet<Guid>> LockAsync(
        string sql,
        IReadOnlyCollection<Guid> ids,
        DbTransaction transaction,
        CancellationToken cancellationToken)
    {
        var requested = ids.ToHashSet();
        if (requested.Count == 0)
        {
            return requested;
        }

        await using var command = CreateCommand(transaction, sql);
        command.Parameters.Add(new NpgsqlParameter("ids", NpgsqlDbType.Array | NpgsqlDbType.Uuid)
        {
            Value = requested.ToArray()
        });

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            requested.Remove(reader.GetGuid(0));
        }

        return requested;
    }

    private static DbCommand CreateCommand(DbTransaction transaction, string sql)
    {
        var connection = transaction.Connection
            ?? throw new InvalidOperationException("The transaction has completed.");
        var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        return command;
    }

    private static void AddTextArray(DbCommand command, string name, string[] values)
    {
        command.Parameters.Add(new NpgsqlParameter(name, NpgsqlDbType.Array | NpgsqlDbType.Text) { Value = values });
    }

    /// <summary>A complete print hint's keys: the uppercased set code and lowercased collector number.</summary>
    internal sealed record HintKey(string SetCode, string CollectorNumber);

    /// <summary>One print a hint matched, with its Oracle card and that card's normalized names.</summary>
    internal sealed record HintPrint(
        HintKey Key,
        Guid Id,
        DeckCatalogOracleCard OracleCard,
        string SetCode,
        string CollectorNumber,
        bool IsSpecial,
        IReadOnlySet<string> OracleNameKeys);

    /// <summary>One row's normalized name and, when the row carries both parts, its print hint.</summary>
    private sealed record RowRequest(string NameKey, HintKey? Hint)
    {
        public static RowRequest From(DeckCatalogImportRow row)
        {
            ArgumentNullException.ThrowIfNull(row);
            var hint = DeckImportKeys.IsPresent(row.SetCode) && DeckImportKeys.IsPresent(row.CollectorNumber)
                ? new HintKey(DeckImportKeys.SetCode(row.SetCode!), DeckImportKeys.CollectorNumber(row.CollectorNumber!))
                : null;
            return new RowRequest(DeckImportKeys.Name(row.Name), hint);
        }
    }
}
