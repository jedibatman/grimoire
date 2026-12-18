using System.Data.Common;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.DeckSupport;
using Grimoire.Server.Features.Catalog.Internal.Persistence;
using Grimoire.Server.Features.Catalog.Internal.Rules;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;
using HintKey = Grimoire.Server.Features.Catalog.Internal.DeckSupport.CatalogImportResolver.HintKey;

namespace Grimoire.Server.Features.Catalog.Internal.Reading;

/// <summary>
/// <see cref="ICatalogPrintLookup"/> over the catalog tables. The reference lookup, the
/// import resolution, and the export labels run on the caller's transaction as raw SQL, so the
/// reference lookup's row lock belongs to that transaction; the valuation read is a no-tracking
/// <see cref="CatalogDbContext"/> query.
/// </summary>
internal sealed class CatalogPrintLookup(
    IDbContextFactory<CatalogDbContext> contexts,
    ICatalogReadiness readiness) : ICatalogPrintLookup
{
    /// <summary>Every requested MTG print by id, without locks.</summary>
    internal const string ImportByIdSql = """
        SELECT p.id, p.name, p.set_code, p.collector_number,
               p.is_nonfoil_available, p.is_foil_available, p.is_etched_available, p.oracle_card_id
        FROM public.catalog_prints AS p
        WHERE p.id = ANY(@ids)
          AND p.game = 'mtg'
          AND p.provider = 'scryfall'
        """;

    /// <summary>
    /// Every MTG print matching a requested (set code, collector number) pair, compared as
    /// deck-list print hints compare them, with its Oracle card's names, without locks.
    /// </summary>
    internal const string ImportByKeySql = """
        SELECT wanted.set_key, wanted.collector_key,
               p.id, p.name, p.set_code, p.collector_number,
               p.is_nonfoil_available, p.is_foil_available, p.is_etched_available, p.oracle_card_id,
               c.name, c.face_names
        FROM unnest(@set_keys, @collector_keys) AS wanted(set_key, collector_key)
        JOIN public.catalog_prints AS p
          ON upper(p.set_code) = wanted.set_key
         AND lower(p.collector_number) = wanted.collector_key
         AND p.game = 'mtg'
         AND p.provider = 'scryfall'
        JOIN public.catalog_oracle_cards AS c
          ON c.id = p.oracle_card_id
         AND c.game = 'mtg'
         AND c.provider = 'scryfall'
        """;

    /// <summary>Every requested MTG print's set name and rarity by id, without locks.</summary>
    internal const string ExportLabelsSql = """
        SELECT p.id, p.set_name, p.rarity
        FROM public.catalog_prints AS p
        WHERE p.id = ANY(@ids)
          AND p.game = 'mtg'
          AND p.provider = 'scryfall'
        """;

    /// <summary>One MTG print by id, under a key-share lock.</summary>
    private const string ResolveSql = """
        SELECT id, name, set_code, collector_number,
               is_nonfoil_available, is_foil_available, is_etched_available, oracle_card_id
        FROM public.catalog_prints
        WHERE id = @id
          AND game = 'mtg'
          AND provider = 'scryfall'
        FOR KEY SHARE
        """;

    public async Task<CatalogPrintReference?> ResolveForReferenceAsync(
        Guid printId,
        DbTransaction transaction,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        var connection = transaction.Connection
            ?? throw new InvalidOperationException("The transaction has completed.");

        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = ResolveSql;
        var parameter = command.CreateParameter();
        parameter.ParameterName = "id";
        parameter.Value = printId;
        command.Parameters.Add(parameter);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        return new CatalogPrintReference(
            reader.GetGuid(0),
            reader.GetString(1),
            reader.GetString(2),
            reader.GetString(3),
            reader.GetBoolean(4),
            reader.GetBoolean(5),
            reader.GetBoolean(6),
            reader.GetGuid(7));
    }

    public async Task<CatalogImportPrintResolution> ResolveForImportAsync(
        IReadOnlyCollection<Guid> printIds,
        IReadOnlyList<CatalogImportPrintKey> keys,
        DbTransaction transaction,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(printIds);
        ArgumentNullException.ThrowIfNull(keys);
        ArgumentNullException.ThrowIfNull(transaction);

        var observed = await readiness.GetAsync(cancellationToken);
        if (observed.State != CatalogState.Available || !observed.GeneralReady)
        {
            return new CatalogImportPrintResolution.CatalogNotSynced();
        }

        var byId = await ReadImportByIdAsync(printIds, transaction, cancellationToken);
        var requests = keys.Select(static key => ImportKey.From(key)).ToList();
        var byKey = await ReadImportByKeyAsync(requests, transaction, cancellationToken);

        return new CatalogImportPrintResolution.Resolved(
            byId,
            [.. requests.Select(request => MatchesFor(request, byKey))]);
    }

    /// <summary>A key's matches, ordered by print identifier; none when the key has no hint.</summary>
    private static IReadOnlyList<CatalogImportKeyMatch> MatchesFor(ImportKey request, ILookup<HintKey, KeyedPrint> byKey)
    {
        if (request.Hint is not { } hint)
        {
            return [];
        }

        return
        [
            .. byKey[hint]
                .OrderBy(static found => DisplayPrintProductRule.IdKey(found.Print.Id), StringComparer.Ordinal)
                .Select(found => new CatalogImportKeyMatch(found.Print, found.OracleNameKeys.Contains(request.NameKey)))
        ];
    }

    public async Task<IReadOnlyDictionary<Guid, CatalogPrintValuationInputs>> GetValuationInputsAsync(
        IReadOnlyCollection<Guid> printIds,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(printIds);
        if (printIds.Count == 0)
        {
            return new Dictionary<Guid, CatalogPrintValuationInputs>();
        }

        var ids = printIds.Distinct().ToArray();
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        return await context.Prints
            .AsNoTracking()
            .Where(print => ids.Contains(print.Id))
            .Select(print => new CatalogPrintValuationInputs(
                print.Id,
                print.PriceUsd,
                print.PriceUsdFoil,
                print.PriceUsdEtched,
                print.IsNonfoilAvailable,
                print.IsFoilAvailable,
                print.IsEtchedAvailable,
                print.OracleCardId,
                print.SetName))
            .ToDictionaryAsync(static inputs => inputs.Id, cancellationToken);
    }

    public async Task<IReadOnlyDictionary<Guid, CatalogPrintExportLabels>> GetExportLabelsAsync(
        IReadOnlyCollection<Guid> printIds,
        DbTransaction transaction,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(printIds);
        ArgumentNullException.ThrowIfNull(transaction);

        var labels = new Dictionary<Guid, CatalogPrintExportLabels>();
        var ids = printIds.Distinct().ToArray();
        if (ids.Length == 0)
        {
            return labels;
        }

        await using var command = CreateCommand(transaction, ExportLabelsSql);
        command.Parameters.Add(new NpgsqlParameter("ids", NpgsqlDbType.Array | NpgsqlDbType.Uuid) { Value = ids });

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var id = reader.GetGuid(0);
            labels[id] = new CatalogPrintExportLabels(id, reader.GetString(1), reader.IsDBNull(2) ? null : reader.GetString(2));
        }

        return labels;
    }

    private static async Task<IReadOnlyDictionary<Guid, CatalogPrintReference>> ReadImportByIdAsync(
        IReadOnlyCollection<Guid> printIds,
        DbTransaction transaction,
        CancellationToken cancellationToken)
    {
        var prints = new Dictionary<Guid, CatalogPrintReference>();
        var ids = printIds.Distinct().ToArray();
        if (ids.Length == 0)
        {
            return prints;
        }

        await using var command = CreateCommand(transaction, ImportByIdSql);
        command.Parameters.Add(new NpgsqlParameter("ids", NpgsqlDbType.Array | NpgsqlDbType.Uuid) { Value = ids });

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var print = ReadReference(reader, 0);
            prints[print.Id] = print;
        }

        return prints;
    }

    private static async Task<ILookup<HintKey, KeyedPrint>> ReadImportByKeyAsync(
        List<ImportKey> requests,
        DbTransaction transaction,
        CancellationToken cancellationToken)
    {
        // A key PostgreSQL text cannot hold can equal no stored value, so it is not sent.
        var hints = requests
            .Select(static request => request.Hint)
            .OfType<HintKey>()
            .Where(static hint => CatalogSearchProductRule.IsStorable(hint.SetCode) &&
                                  CatalogSearchProductRule.IsStorable(hint.CollectorNumber))
            .Distinct()
            .ToList();
        var found = new List<KeyedPrint>();
        if (hints.Count == 0)
        {
            return found.ToLookup(static print => print.Hint);
        }

        await using var command = CreateCommand(transaction, ImportByKeySql);
        command.Parameters.Add(new NpgsqlParameter("set_keys", NpgsqlDbType.Array | NpgsqlDbType.Text)
        {
            Value = hints.Select(static hint => hint.SetCode).ToArray()
        });
        command.Parameters.Add(new NpgsqlParameter("collector_keys", NpgsqlDbType.Array | NpgsqlDbType.Text)
        {
            Value = hints.Select(static hint => hint.CollectorNumber).ToArray()
        });

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var oracleName = reader.GetString(10);
            var faceNames = reader.GetFieldValue<string[]>(11);
            found.Add(new KeyedPrint(
                new HintKey(reader.GetString(0), reader.GetString(1)),
                ReadReference(reader, 2),
                faceNames.Prepend(oracleName).Select(DeckImportKeys.Name).ToHashSet(StringComparer.Ordinal)));
        }

        return found.ToLookup(static print => print.Hint);
    }

    private static CatalogPrintReference ReadReference(DbDataReader reader, int start)
    {
        return new CatalogPrintReference(
            reader.GetGuid(start),
            reader.GetString(start + 1),
            reader.GetString(start + 2),
            reader.GetString(start + 3),
            reader.GetBoolean(start + 4),
            reader.GetBoolean(start + 5),
            reader.GetBoolean(start + 6),
            reader.GetGuid(start + 7));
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

    /// <summary>One print a hint matched, with its Oracle card's normalized names.</summary>
    private sealed record KeyedPrint(HintKey Hint, CatalogPrintReference Print, IReadOnlySet<string> OracleNameKeys);

    /// <summary>One key's normalized name and, when both parts are present, its hint.</summary>
    private sealed record ImportKey(string NameKey, HintKey? Hint)
    {
        public static ImportKey From(CatalogImportPrintKey key)
        {
            ArgumentNullException.ThrowIfNull(key);
            var hint = DeckImportKeys.IsPresent(key.SetCode) && DeckImportKeys.IsPresent(key.CollectorNumber)
                ? new HintKey(DeckImportKeys.SetCode(key.SetCode), DeckImportKeys.CollectorNumber(key.CollectorNumber))
                : null;
            return new ImportKey(DeckImportKeys.Name(key.Name), hint);
        }
    }
}
