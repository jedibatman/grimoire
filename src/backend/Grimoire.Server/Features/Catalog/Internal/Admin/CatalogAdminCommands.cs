using System.Globalization;
using System.Text.Json;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.Persistence;
using Grimoire.Server.Features.Operations.Contracts;
using Grimoire.Server.Infrastructure.Diagnostics;
using Grimoire.Server.Infrastructure.Persistence;

namespace Grimoire.Server.Features.Catalog.Internal.Admin;

/// <summary>
/// The <c>catalog-sync</c> one-shot mode (Phoenix <c>mix catalog.sync mtg</c>, design
/// Decision 12): one snapshot <c>catalog.refresh</c> enqueue through the web role, after the
/// target-database guard has opened the write gate. It prints Phoenix's line and the snake_case
/// job summary, and exits <c>0</c> after an enqueue or a partition reuse and <c>2</c> on a
/// validation failure. The worker runs the import; this never does.
/// </summary>
internal sealed class CatalogSyncCommand(CatalogAdminOperations operations, ITargetReadinessGate gate) : ICatalogSyncCommand
{
    public async Task<int> RunAsync(
        CatalogSyncArguments arguments,
        TextWriter output,
        TextWriter errorOutput,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(errorOutput);

        if (!gate.IsOpen)
        {
            throw new InvalidOperationException("catalog-sync runs only after the target-database guard opens the write gate.");
        }

        var outcome = await operations.EnqueueImportAsync(
            new CatalogImportInput(
                CatalogAuditValues.SnapshotSourceKind,
                false,
                arguments.Force,
                arguments.FromFile,
                arguments.SetsFromFile),
            TargetDiagnosticEvents.CatalogAdminCommandTransport,
            cancellationToken);
        if (outcome.Job is not { } job)
        {
            var fields = outcome.Errors
                .OrderBy(static entry => entry.Key, StringComparer.Ordinal)
                .Select(static entry => $"{entry.Key} {string.Join(", ", entry.Value)}");
            await CatalogAdminCommandJson.WriteLineAsync(errorOutput, $"MTG catalog refresh enqueue failed: {string.Join(", ", fields)}");
            return 2;
        }

        await CatalogAdminCommandJson.WriteLineAsync(output, job.Conflict
            ? $"Catalog refresh job #{job.Id} is already queued in {job.Queue} (state: {job.StateLabel})."
            : $"Queued catalog refresh job #{job.Id} in {job.Queue} (state: {job.StateLabel}, source: {job.SourceKind}).");
        await CatalogAdminCommandJson.WriteLineAsync(output, JsonSerializer.Serialize(CatalogRefreshJobSummary.From(job), CatalogAdminCommandJson.Options));
        return 0;
    }
}

/// <summary>
/// The <c>jobs</c> one-shot mode (design Decision 12), after the target-database guard has
/// opened the write gate: <c>list</c> prints at most 50 jobs of every kind, newest first;
/// <c>retry</c> and <c>cancel</c> recover a catalog or pricing refresh job with actor
/// <c>cli</c>, which <see cref="IJobRecovery"/> logs. They exit <c>2</c>, changing nothing, when
/// the job is ineligible, missing, or of any other kind. <c>run-schedule</c> fires one
/// registered schedule through <see cref="IJobScheduleRunner"/> and prints the queued or reused
/// job and its summary; an unknown schedule exits <c>2</c> and fires nothing, and a fire no
/// worker ran in time (withdrawn) or whose enqueue queued nothing exits <c>1</c>.
/// </summary>
internal sealed class CatalogJobsCommand(
    CatalogAdminOperations operations,
    IJobReader jobs,
    IJobScheduleRunner scheduleRunner,
    ITargetReadinessGate gate) : ICatalogJobsCommand
{
    /// <summary>The actor every command recovery records.</summary>
    public const string Actor = "cli";

    /// <summary>How long <c>run-schedule</c> waits for a worker to run its fire.</summary>
    public static readonly TimeSpan ScheduleRunWait = TimeSpan.FromSeconds(60);

    public async Task<int> RunAsync(
        CatalogJobsArguments arguments,
        TextWriter output,
        TextWriter errorOutput,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(errorOutput);

        if (!gate.IsOpen)
        {
            throw new InvalidOperationException("jobs runs only after the target-database guard opens the write gate.");
        }

        if (arguments.Action == CatalogJobsAction.List)
        {
            await ListAsync(arguments, output, cancellationToken);
            return 0;
        }

        if (arguments.Action == CatalogJobsAction.RunSchedule)
        {
            return await RunScheduleAsync(arguments.ScheduleName!, output, errorOutput, cancellationToken);
        }

        var jobId = arguments.JobId ?? throw new ArgumentException("A retry or cancel names a job.", nameof(arguments));
        var retry = arguments.Action == CatalogJobsAction.Retry;
        var outcome = retry
            ? await operations.RetryAsync(jobId, Actor, cancellationToken)
            : await operations.CancelAsync(jobId, Actor, cancellationToken);
        switch (outcome)
        {
            case { Outcome: JobRecoveryOutcome.Succeeded, Job: { } job }:
                await CatalogAdminCommandJson.WriteLineAsync(output,
                    $"{(retry ? "Retried" : "Cancelled")} {job.OperationLabel.ToLowerInvariant()} job #{job.Id} in {job.Queue} (state: {job.StateLabel}).");
                return 0;
            case { Outcome: JobRecoveryOutcome.Ineligible, Job: { } job }:
                await CatalogAdminCommandJson.WriteLineAsync(errorOutput,
                    $"Job #{job.Id} cannot be {(retry ? "retried" : "cancelled")} in its current state (state: {job.StateLabel}).");
                return 2;
            default:
                await CatalogAdminCommandJson.WriteLineAsync(errorOutput, $"Job #{jobId} was not found among catalog and pricing refresh jobs.");
                return 2;
        }
    }

    private async Task<int> RunScheduleAsync(string name, TextWriter output, TextWriter errorOutput, CancellationToken cancellationToken)
    {
        var run = await scheduleRunner.RunAsync(name, ScheduleRunWait, cancellationToken);
        switch (run)
        {
            case { Outcome: JobScheduleRunOutcome.UnknownSchedule }:
                await CatalogAdminCommandJson.WriteLineAsync(errorOutput,
                    $"Schedule {name} is not registered; nothing was queued.");
                return 2;
            case { Outcome: JobScheduleRunOutcome.NoWorker }:
                await CatalogAdminCommandJson.WriteLineAsync(errorOutput,
                    $"Schedule {name} was not run: no worker ran its fire within {ScheduleRunWait.TotalSeconds.ToString(CultureInfo.InvariantCulture)} seconds, so it was withdrawn. Start the worker and run the command again.");
                return 1;
            case { Outcome: JobScheduleRunOutcome.Queued or JobScheduleRunOutcome.Reused, Job: { } job }:
                await CatalogAdminCommandJson.WriteLineAsync(output, run.Outcome == JobScheduleRunOutcome.Queued
                    ? $"Schedule {name} queued {job.Kind} job #{job.Id} in {job.Queue} (state: {job.State})."
                    : $"Schedule {name} reused {job.Kind} job #{job.Id} in {job.Queue} (state: {job.State}).");
                await CatalogAdminCommandJson.WriteLineAsync(output, JsonSerializer.Serialize(job, CatalogAdminCommandJson.Options));
                return 0;
            default:
                await CatalogAdminCommandJson.WriteLineAsync(errorOutput,
                    $"Schedule {name} fired, but its enqueue queued no job; see the worker log.");
                return 1;
        }
    }

    private async Task ListAsync(CatalogJobsArguments arguments, TextWriter output, CancellationToken cancellationToken)
    {
        var recent = await jobs.ListAsync(
            new JobListQuery(Queue: arguments.Queue, State: arguments.State, Limit: JobListQuery.MaxLimit),
            cancellationToken);
        if (recent.Count == 0)
        {
            await CatalogAdminCommandJson.WriteLineAsync(output, "No jobs found.");
            return;
        }

        await CatalogAdminCommandJson.WriteLineAsync(output, "ID\tKIND\tQUEUE\tSTATE\tATTEMPT\tINSERTED AT");
        foreach (var job in recent)
        {
            await CatalogAdminCommandJson.WriteLineAsync(output, string.Join(
                '\t',
                job.Id.ToString(CultureInfo.InvariantCulture),
                job.Kind,
                job.Queue,
                job.State,
                $"{job.Attempt.ToString(CultureInfo.InvariantCulture)}/{job.MaxAttempts.ToString(CultureInfo.InvariantCulture)}",
                job.InsertedAt.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture)));
        }
    }
}

/// <summary>The commands' output helpers.</summary>
internal static class CatalogAdminCommandJson
{
    public static JsonSerializerOptions Options { get; } = new(JsonSerializerDefaults.Web);

    /// <summary>One whole line; a one-shot command's console write is never cancelled midway.</summary>
    public static Task WriteLineAsync(TextWriter writer, string line) => writer.WriteLineAsync(line);
}
