using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.Persistence;
using Grimoire.Server.Infrastructure.Diagnostics;
using Grimoire.Server.Infrastructure.Persistence;

namespace Grimoire.Server.Features.Catalog.Internal.Ingestion;

/// <summary>
/// The <c>catalog-bootstrap</c> one-shot mode (Phoenix <c>mix catalog.bootstrap</c>): the
/// committed seed through the target ingestion path, inline, as the web role, under the
/// catalog write lock waited for at most <see cref="LockMaxWait"/>, with no job row. It runs
/// only after the target-database guard has opened the write gate. It exits <c>0</c> after
/// an import or a no-op and <c>1</c> on any failure, including a lock wait that expires.
/// </summary>
internal sealed class CatalogBootstrapCommand(
    CatalogImportService imports,
    ITargetReadinessGate gate,
    ILogger<CatalogBootstrapCommand> logger) : ICatalogBootstrapCommand
{
    /// <summary>The longest wait for the write lock; tests shorten it.</summary>
    public TimeSpan LockMaxWait { get; set; } = CatalogWriteLock.BootstrapMaxWait;

    public async Task<int> RunAsync(CatalogBootstrapArguments arguments, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        if (!gate.IsOpen)
        {
            throw new InvalidOperationException(
                "catalog-bootstrap runs only after the target-database guard opens the write gate.");
        }

        try
        {
            await imports.RunAsync(
                new CatalogSourceRequest(CatalogImportConstants.SeedSourceKind, arguments.Force),
                new CatalogImportRun(CatalogImportService.BootstrapRoute, LockMaxWait: LockMaxWait),
                cancellationToken);
            return 0;
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // The import has already logged its phase and marked any audit; this names the exit.
            TargetDiagnosticEvents.CatalogBootstrapFailed(logger, exception.GetType().Name);
            return 1;
        }
    }
}
