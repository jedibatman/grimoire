namespace Grimoire.Server.Features.Operations.Contracts;

/// <summary>Job summaries for the console and the operator commands (design Decision 5).</summary>
public interface IJobReader
{
    /// <summary>The job, of any kind, or <c>null</c> when no row has the id.</summary>
    Task<JobSummary?> GetAsync(long jobId, CancellationToken cancellationToken);

    /// <summary>Recent jobs, newest first, bounded to <see cref="JobListQuery.MaxLimit"/>.</summary>
    Task<IReadOnlyList<JobSummary>> ListAsync(JobListQuery query, CancellationToken cancellationToken);

    /// <summary>
    /// The number of jobs of <paramref name="kind"/> in <paramref name="state"/>, uncapped,
    /// unlike <see cref="ListAsync"/>.
    /// </summary>
    Task<int> CountAsync(string kind, string state, CancellationToken cancellationToken);
}

/// <summary>A filter for <see cref="IJobReader.ListAsync"/>.</summary>
/// <param name="Queue">Only this queue, when given.</param>
/// <param name="State">Only this state, when given.</param>
/// <param name="Kinds">Only these kinds, when given.</param>
/// <param name="Limit">At most this many rows, clamped to 1–<see cref="MaxLimit"/>.</param>
public sealed record JobListQuery(
    string? Queue = null,
    string? State = null,
    IReadOnlyCollection<string>? Kinds = null,
    int Limit = JobListQuery.MaxLimit)
{
    public const int MaxLimit = 50;
}
