using System.Data.Common;

namespace Grimoire.Server.Features.Collection.Internal.Import;

/// <summary>
/// Builds a preview from a parse (design Decision 6): it resolves the mapped rows on the
/// caller's transaction, adds the file-level problems that follow resolution
/// (<c>catalog_not_synced</c>, <c>import_too_large</c>, <c>no_importable_rows</c>), and
/// computes the totals, completeness, and fingerprint. The preview and the apply both use it,
/// so the apply's rebuilt fingerprint is comparable with the preview's.
/// </summary>
internal sealed class CollectionImportPreviewBuilder(CollectionImportResolver resolver)
{
    /// <summary>The most copies one import may add across its importable rows.</summary>
    public const int MaximumCopies = 25_000;

    public async Task<CollectionImportPreview> BuildAsync(
        CollectionImportParse parse,
        DbTransaction transaction,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(parse);
        if (parse.FileProblem is { } problem)
        {
            return Assemble(parse, [], [problem]);
        }

        var resolution = await resolver.ResolveAsync(parse.Rows, transaction, cancellationToken);
        if (resolution is not CollectionImportResolution.Resolved resolved)
        {
            return Assemble(parse, [], [CollectionImportIssues.FileError(CollectionImportIssues.CatalogNotSynced)]);
        }

        var importable = resolved.Rows.Where(static row => row.Status == CollectionImportRowStatus.Importable).ToList();
        var copies = importable.Sum(static row => (long)row.Copies!.Value);
        var fileProblem = copies > MaximumCopies ? CollectionImportIssues.ImportTooLarge
            : importable.Count == 0 ? CollectionImportIssues.NoImportableRows
            : null;
        IReadOnlyList<CollectionImportIssue> issues = fileProblem is null
            ? resolved.Issues
            : [CollectionImportIssues.FileError(fileProblem), .. resolved.Issues];
        return Assemble(parse, resolved.Rows, issues);
    }

    /// <summary>
    /// The preview of these rows and issues. It is complete when no issue is a file-level
    /// error (one without a line) and at least one row is importable.
    /// </summary>
    internal static CollectionImportPreview Assemble(
        CollectionImportParse parse,
        IReadOnlyList<CollectionImportRow> rows,
        IReadOnlyList<CollectionImportIssue> issues)
    {
        var importable = rows.Where(static row => row.Status == CollectionImportRowStatus.Importable).ToList();
        var complete = importable.Count > 0 && !issues.Any(static issue =>
            issue.Severity == CollectionImportIssueSeverity.Error && issue.LineNumber is null);
        var totals = new CollectionImportTotals(
            rows.Count,
            importable.Count,
            rows.Count - importable.Count,
            importable.Sum(static row => row.Copies!.Value),
            importable.Select(static row => (row.Print!.Id, row.Finish, row.Condition)).Distinct().Count());
        return new CollectionImportPreview(
            parse.SourceText,
            parse.SourceHash,
            rows,
            issues,
            totals,
            complete,
            CollectionImportFingerprint.Compute(parse.SourceHash, complete, rows, issues));
    }
}
