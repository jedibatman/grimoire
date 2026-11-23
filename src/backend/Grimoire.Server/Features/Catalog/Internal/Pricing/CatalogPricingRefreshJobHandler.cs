using Grimoire.Server.Features.Catalog.Internal.Ingestion;
using Grimoire.Server.Features.Catalog.Internal.Jobs;
using Grimoire.Server.Features.Operations.Contracts;
using Microsoft.Extensions.Options;

namespace Grimoire.Server.Features.Catalog.Internal.Pricing;

/// <summary>
/// Runs <c>catalog.pricing_refresh</c>, ported from Phoenix <c>PricingRefreshWorker</c>.
/// <list type="bullet">
/// <item>A <c>from_file</c> the import directory no longer confines cancels the job with no
/// audit, as Phoenix's <c>{:cancel, msg}</c> for invalid arguments does.</item>
/// <item>A failed refresh records its <c>failed</c> audit and fails the attempt, so the job
/// retries after its backoff. A refused catalog shape fails the attempt the same way, with no
/// audit.</item>
/// <item>Pricing has no final business transaction: the runner marks the job completed when
/// this returns, and a rerun on unchanged prices updates nothing.</item>
/// </list>
/// </summary>
internal sealed class CatalogPricingRefreshJobHandler(
    CatalogPricingRefresher refresher,
    IOptions<CatalogIngestionOptions> options) : IJobHandler<CatalogPricingRefreshJobArgs>
{
    public const string InvalidArgumentsPrefix = "Invalid pricing refresh job args: ";

    public async Task HandleAsync(JobExecution<CatalogPricingRefreshJobArgs> execution, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(execution);

        var args = execution.Args ?? throw new InvalidJobArgumentsException(InvalidArgumentsPrefix + "arguments are required");
        string? fromFile = null;
        if (args.FromFile is { } requested)
        {
            var confined = CatalogImportPathConfinement.Confine(options.Value.ImportDirectory, requested);
            fromFile = confined.CanonicalPath
                ?? throw new InvalidJobArgumentsException(InvalidArgumentsPrefix + "from_file " + confined.Message);
        }

        await refresher.RunAsync(new CatalogPricingRefreshRequest(args.Force, fromFile, execution.JobId), cancellationToken);
    }
}
