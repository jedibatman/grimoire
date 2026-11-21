using Grimoire.Server.Features.Catalog.Internal.Jobs;
using Grimoire.Server.Features.Operations.Contracts;

namespace Grimoire.Server.Features.Catalog.Internal.Signals;

/// <summary>
/// Runs <c>catalog.signal</c>, ported from Phoenix <c>CatalogSignalWorker</c>. Any argument
/// member is malformed and cancels the job before this runs (the argument type disallows
/// unmapped members). The evaluation's final transaction marks the job completed, so the
/// evaluation row, any snapshot job it enqueues, and the completion commit together.
/// </summary>
internal sealed class CatalogSignalJobHandler(CatalogSignalRunner runner) : IJobHandler<CatalogSignalJobArgs>
{
    public async Task HandleAsync(JobExecution<CatalogSignalJobArgs> execution, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(execution);

        await runner.RunAsync(execution.CompleteAsync, execution.JobId, cancellationToken);
    }
}
