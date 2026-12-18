using System.Data.Common;
using Grimoire.Server.Features.Collection.Contracts;
using Grimoire.Server.Features.Collection.Internal.Persistence;
using Grimoire.Server.Features.Collection.Internal.Portability;
using Grimoire.Server.Infrastructure.Diagnostics;

namespace Grimoire.Server.Features.Collection.Internal.Import;

/// <summary>A ManaBox CSV plan: the preview today's parser and preview builder answer.</summary>
internal sealed record ManaBoxCsvImportPlan(CollectionImportPreview Preview)
    : CollectionImportPlan(Preview.Complete, Preview.Fingerprint, Preview.SourceHash, PrintIdsOf(Preview))
{
    private static Guid[] PrintIdsOf(CollectionImportPreview preview) =>
    [
        .. preview.Rows
            .Where(static row => row.Print is not null)
            .Select(static row => row.Print!.Id)
            .Distinct()
    ];
}

/// <summary>A committed ManaBox CSV apply: the copies added, the groups they joined or formed, and the rows skipped.</summary>
internal sealed record ManaBoxCsvImportApplied(int CopiesAdded, int GroupsTouched, int RowsSkipped) : CollectionImportApplied(Changed: true);

/// <summary>
/// The <c>manabox-csv</c> import provider (design Decision 15): today's parser, resolver, preview
/// builder, fingerprint, and writer, unchanged in behavior. It only adds copies, notifies
/// observers with the create kind, retries under the kind token <c>import</c>, and logs events
/// <c>1730</c> to <c>1732</c> with today's fields.
/// </summary>
internal sealed class ManaBoxCsvImportProvider(
    CollectionImportPreviewBuilder builder,
    ILogger<ManaBoxCsvImportProvider> logger) : ICollectionImportProvider
{
    public const string Id = "manabox-csv";
    public const string AddMode = "add";

    public string FormatId => Id;

    public string DisplayName => "ManaBox CSV";

    public IReadOnlyList<string> AcceptedFileTypes { get; } = [".csv", "text/csv"];

    public int FileLimitBytes => CollectionImportParser.MaximumFileBytes;

    /// <summary>The 2 MiB file limit plus 64 KiB of multipart framing.</summary>
    public int BodyLimitBytes => 2_162_688;

    public IReadOnlyList<string> Modes { get; } = [AddMode];

    public string DefaultMode => AddMode;

    public CollectionMutationKind MutationKind => CollectionMutationKind.Create;

    public string KindToken => "import";

    public string MissingFileMessage => "Choose a ManaBox CSV export file.";

    public bool AcceptsNoAccountIds => false;

    public async Task<CollectionImportPlan> PlanAsync(
        CollectionImportPlanInput input,
        CollectionDbContext context,
        DbTransaction transaction,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);

        var parse = CollectionImportParser.Parse(input.File.Span);
        return new ManaBoxCsvImportPlan(await builder.BuildAsync(parse, transaction, cancellationToken));
    }

    public async Task<CollectionImportApplied> WriteAsync(
        CollectionImportPlan plan,
        CollectionDbContext context,
        Guid ownerId,
        DateTime now,
        CancellationToken cancellationToken)
    {
        var preview = Preview(plan);
        var inserted = await CollectionImportWriter.InsertAsync(context, ownerId, preview.Rows, now, cancellationToken);
        return new ManaBoxCsvImportApplied(inserted, preview.Totals.ImportGroups, preview.Totals.SkippedRows);
    }

    public void LogPreviewed(CollectionImportPlan plan, double elapsedMilliseconds)
    {
        var preview = Preview(plan);
        DiagnosticEvents.CollectionImportPreviewed(
            logger,
            preview.Complete,
            preview.Totals.RowsRead,
            preview.Totals.ImportableRows,
            preview.Totals.SkippedRows,
            SkippedCodes(preview),
            FileCodes(preview),
            elapsedMilliseconds);
    }

    public void LogApplied(CollectionImportPlan plan, CollectionImportApplied applied, double elapsedMilliseconds)
    {
        var preview = Preview(plan);
        DiagnosticEvents.CollectionImportApplied(
            logger,
            preview.Totals.RowsRead,
            preview.Totals.ImportableRows,
            preview.Totals.SkippedRows,
            SkippedCodes(preview),
            ((ManaBoxCsvImportApplied)applied).CopiesAdded,
            elapsedMilliseconds);
    }

    public void LogRefused(CollectionImportPlan? plan, string outcome, string reason, double elapsedMilliseconds)
    {
        var preview = plan is null ? null : Preview(plan);
        DiagnosticEvents.CollectionImportRefused(
            logger,
            outcome,
            reason,
            preview?.Totals.RowsRead ?? 0,
            preview?.Totals.ImportableRows ?? 0,
            preview?.Totals.SkippedRows ?? 0,
            preview is null ? [] : SkippedCodes(preview),
            preview is null ? [] : FileCodes(preview),
            elapsedMilliseconds);
    }

    private static CollectionImportPreview Preview(CollectionImportPlan plan) =>
        plan is ManaBoxCsvImportPlan csv
            ? csv.Preview
            : throw new InvalidOperationException("The ManaBox CSV provider plans and writes only its own plans.");

    /// <summary>The row-error codes of the skipped rows, one per skipped row.</summary>
    private static IEnumerable<string> SkippedCodes(CollectionImportPreview preview) =>
        preview.Issues
            .Where(static issue => issue.Severity == CollectionImportIssueSeverity.Error && issue.LineNumber is not null)
            .Select(static issue => issue.Code);

    private static IEnumerable<string> FileCodes(CollectionImportPreview preview) =>
        preview.Issues.Where(static issue => issue.LineNumber is null).Select(static issue => issue.Code);
}
