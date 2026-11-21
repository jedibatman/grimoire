namespace Grimoire.Server.Features.Operations.Internal.Faults;

/// <summary>
/// The places the failure-injection suite (migrate-catalog-ingestion-operations design
/// Decision 14) can stop, fail, or hold Operations. Production registers
/// <see cref="NoOperationsFaults"/>, which does nothing.
/// </summary>
internal enum OperationsFaultPoint
{
    /// <summary>A job row is inserted on the caller's transaction; its trigger is not scheduled yet.</summary>
    BeforeEnqueueSchedule,

    /// <summary>
    /// A new job's trigger is scheduled on the caller's transaction and the enqueue has not
    /// returned; the caller's transaction must issue no further business statement.
    /// </summary>
    AfterEnqueueSchedule,

    /// <summary>
    /// A fire has entered the runner: Quartz.NET has written its fired entry, and the runner has
    /// not yet registered it as running here or tried its claim.
    /// </summary>
    BeforeFireRegistered,

    /// <summary>An attempt has claimed its job and not yet run the handler.</summary>
    AfterClaim,

    /// <summary>The handler returned; the runner's standalone completion has not been written.</summary>
    BeforeStandaloneCompletion,

    /// <summary>A standalone final write (completion or failure) is about to open its transaction.</summary>
    BeforeStandaloneFinalWrite,

    /// <summary>A failure write is about to schedule the next attempt's trigger.</summary>
    BeforeRetrySchedule,

    /// <summary>The worker is about to build and start its scheduler (job id <c>0</c>); called on each start try.</summary>
    BeforeWorkerStart
}

/// <summary>The test-only seam: called at each <see cref="OperationsFaultPoint"/> with the job id.</summary>
internal interface IOperationsFaults
{
    ValueTask AtAsync(OperationsFaultPoint point, long jobId, CancellationToken cancellationToken);
}

internal sealed class NoOperationsFaults : IOperationsFaults
{
    public ValueTask AtAsync(OperationsFaultPoint point, long jobId, CancellationToken cancellationToken) =>
        ValueTask.CompletedTask;
}
