using System.Data.Common;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Grimoire.Server.Features.Catalog.Internal.Reading;

/// <summary>
/// <see cref="ICatalogPrintLookup"/> over the catalog tables. The reference lookup runs on
/// the caller's transaction as raw SQL so its row lock belongs to that transaction; the
/// valuation read is a no-tracking <see cref="CatalogDbContext"/> query.
/// </summary>
internal sealed class CatalogPrintLookup(IDbContextFactory<CatalogDbContext> contexts) : ICatalogPrintLookup
{
    /// <summary>Phoenix <c>fetch_mtg_print/1</c>, plus the key-share lock.</summary>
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
}
