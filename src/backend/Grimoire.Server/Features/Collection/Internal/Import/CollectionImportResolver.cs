using System.Data.Common;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Collection.Internal.Import.ManaBox;
using Grimoire.Server.Features.Collection.Internal.Rules;

namespace Grimoire.Server.Features.Collection.Internal.Import;

/// <summary>The resolved rows and their issues in row order, or the catalog not ready to resolve any.</summary>
internal abstract record CollectionImportResolution
{
    private CollectionImportResolution()
    {
    }

    public sealed record Resolved(
        IReadOnlyList<CollectionImportRow> Rows,
        IReadOnlyList<CollectionImportIssue> Issues) : CollectionImportResolution;

    public sealed record CatalogNotSynced : CollectionImportResolution;
}

/// <summary>
/// Resolves mapped records to catalog prints (design Decision 4) with one set-based catalog
/// call: by <c>Scryfall ID</c> when the catalog holds it, otherwise by set code and collector
/// number when exactly one print has them and its name matches. A row's first error, in the
/// specified order, skips it; an importable row carries its warnings.
/// </summary>
internal sealed class CollectionImportResolver(ICatalogPrintLookup prints)
{
    public async Task<CollectionImportResolution> ResolveAsync(
        IReadOnlyList<ManaBoxMappedRow> rows,
        DbTransaction transaction,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(transaction);

        var candidates = rows.Where(static row => row.ErrorCode is null).ToList();
        var printIds = candidates
            .Select(static row => ScryfallId(row))
            .OfType<Guid>()
            .ToHashSet();
        var keys = candidates
            .Select(static row => new CatalogImportPrintKey(row.SetCode, row.CollectorNumber, row.Name))
            .ToList();

        var resolution = await prints.ResolveForImportAsync(printIds, keys, transaction, cancellationToken);
        if (resolution is not CatalogImportPrintResolution.Resolved catalog)
        {
            return new CollectionImportResolution.CatalogNotSynced();
        }

        var resolved = new List<CollectionImportRow>(rows.Count);
        var issues = new List<CollectionImportIssue>();
        var keyIndex = 0;
        foreach (var row in rows)
        {
            if (row.ErrorCode is { } mappingError)
            {
                resolved.Add(Skipped(row, null));
                issues.Add(CollectionImportIssues.RowError(mappingError, row.LineNumber));
                continue;
            }

            var matches = catalog.KeyMatches[keyIndex++];
            var (print, error, warning) = Resolve(row, catalog.PrintsById, matches);
            if (print is not null && !CollectionFinishProductRule.IsAvailable(
                    row.Finish, print.IsNonfoilAvailable, print.IsFoilAvailable, print.IsEtchedAvailable))
            {
                error = CollectionImportIssues.FinishUnavailable;
            }

            if (error is not null)
            {
                resolved.Add(Skipped(row, print));
                issues.Add(CollectionImportIssues.RowError(error, row.LineNumber));
                continue;
            }

            resolved.Add(new CollectionImportRow(
                row.LineNumber,
                CollectionImportRowStatus.Importable,
                row.Name,
                row.SetCode,
                row.CollectorNumber,
                print,
                row.Finish,
                row.Condition,
                row.Copies));
            if (warning is not null)
            {
                issues.Add(CollectionImportIssues.RowWarning(warning, row.LineNumber));
            }

            issues.AddRange(row.Warnings);
        }

        return new CollectionImportResolution.Resolved(resolved, issues);
    }

    /// <summary>The row's <c>Scryfall ID</c> when it is a hyphenated UUID.</summary>
    private static Guid? ScryfallId(ManaBoxMappedRow row) =>
        Guid.TryParseExact(row.ScryfallId.Trim(), "D", out var id) ? id : null;

    private static (CatalogPrintReference? Print, string? Error, string? Warning) Resolve(
        ManaBoxMappedRow row,
        IReadOnlyDictionary<Guid, CatalogPrintReference> printsById,
        IReadOnlyList<CatalogImportKeyMatch> matches)
    {
        if (ScryfallId(row) is { } id && printsById.TryGetValue(id, out var byId))
        {
            return (byId, null, null);
        }

        return matches switch
        {
            [] => (null, CollectionImportIssues.PrintNotFound, null),
            [{ NameMatches: false }] => (null, CollectionImportIssues.PrintNameMismatch, null),
            [var match] => (
                match.Print,
                null,
                row.ScryfallId.Trim().Length > 0 ? CollectionImportIssues.ScryfallIdNotInCatalog : null),
            _ => (null, CollectionImportIssues.AmbiguousPrint, null)
        };
    }

    private static CollectionImportRow Skipped(ManaBoxMappedRow row, CatalogPrintReference? print) =>
        new(
            row.LineNumber,
            CollectionImportRowStatus.Skipped,
            row.Name,
            row.SetCode,
            row.CollectorNumber,
            print,
            row.Finish,
            row.Condition,
            row.Copies);
}
