using Grimoire.Server.Features.Catalog.Internal.Jobs;
using Grimoire.Server.Features.Operations.Contracts;

namespace Grimoire.Server.Features.Catalog.Internal.Ingestion;

/// <summary>
/// Runs a <c>catalog.refresh</c> job (Phoenix <c>CatalogRefreshWorker</c>): a seed or
/// snapshot import whose final transaction also completes the job. Malformed arguments,
/// a seed with a file, or a file that fails confinement at perform time cancel the job with
/// <c>Invalid catalog refresh job args: ...</c>; any other failure is a retryable attempt
/// failure, and the import's own audit records it.
/// </summary>
internal sealed class CatalogRefreshJobHandler(CatalogImportService imports) : IJobHandler<CatalogRefreshJobArgs>
{
    public async Task HandleAsync(JobExecution<CatalogRefreshJobArgs> execution, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(execution);

        var request = ToRequest(execution.Args);
        try
        {
            await imports.RunAsync(
                request,
                new CatalogImportRun(CatalogImportService.JobRoute, execution.JobId, execution.CompleteAsync),
                cancellationToken);
        }
        catch (CatalogSourceRequestException exception)
        {
            throw Invalid(exception.Field, exception.Message, exception);
        }
    }

    /// <summary><c>normalize_mtg_catalog_refresh_job_args/1</c>, for arguments that bypassed enqueue validation.</summary>
    internal static CatalogSourceRequest ToRequest(CatalogRefreshJobArgs args)
    {
        if (args is null)
        {
            throw Invalid(null, "malformed arguments", null);
        }

        if (args.SourceKind is not (CatalogImportConstants.SeedSourceKind or CatalogImportConstants.SnapshotSourceKind))
        {
            throw Invalid("source_kind", "is invalid", null);
        }

        if (args.SourceKind == CatalogImportConstants.SeedSourceKind)
        {
            if (args.FromFile is not null)
            {
                throw Invalid("from_file", "is not supported for seed imports", null);
            }

            if (args.SetsFromFile is not null)
            {
                throw Invalid("sets_from_file", "is not supported for seed imports", null);
            }
        }

        return new CatalogSourceRequest(args.SourceKind, args.Force, args.FromFile, args.SetsFromFile);
    }

    private static InvalidJobArgumentsException Invalid(string? field, string message, Exception? inner)
    {
        var text = "Invalid catalog refresh job args: " + (field is null ? message : field + " " + message);
        return inner is null ? new InvalidJobArgumentsException(text) : new InvalidJobArgumentsException(text, inner);
    }
}
