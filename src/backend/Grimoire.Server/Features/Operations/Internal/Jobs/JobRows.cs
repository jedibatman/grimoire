using System.Data.Common;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Grimoire.Server.Features.Operations.Contracts;
using Grimoire.Server.Features.Operations.Internal.Persistence;
using Grimoire.Server.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Grimoire.Server.Features.Operations.Internal.Jobs;

/// <summary>
/// Opens Operations contexts: on the mode's own database connection, or joined to a
/// caller's connection and transaction. Both carry the gate-aware
/// interceptor, so no job state is read or written before the readiness gate opens.
/// </summary>
internal sealed class OperationsContexts(
    IDbContextFactory<OperationsDbContext> contexts,
    ReadOnlyCommandInterceptor interceptor)
{
    public Task<OperationsDbContext> CreateAsync(CancellationToken cancellationToken) =>
        contexts.CreateDbContextAsync(cancellationToken);

    /// <summary>A context on <paramref name="transaction"/>'s connection, enlisted in it.</summary>
    public async Task<OperationsDbContext> JoinAsync(DbTransaction transaction, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        var connection = transaction.Connection
            ?? throw new InvalidOperationException("The transaction has ended.");

        var options = new DbContextOptionsBuilder<OperationsDbContext>();
        OperationsDbContextOptions.Configure(options, connection);
        options.AddInterceptors(interceptor);
        var context = new OperationsDbContext(options.Options);
        try
        {
            await context.Database.UseTransactionAsync(transaction, cancellationToken);
            return context;
        }
        catch
        {
            await context.DisposeAsync();
            throw;
        }
    }
}

/// <summary>Row reads and the bounded error entries of <c>grimoire_operations.jobs</c>.</summary>
internal static class JobRows
{
    /// <summary>Each recorded error is bounded to this many characters.</summary>
    public const int MaxErrorLength = 2000;

    /// <summary>The incomplete states, as the partition index's predicate lists them.</summary>
    public const string IncompleteStatesSql = "'available', 'scheduled', 'executing', 'retryable'";

    /// <summary>The row, locked <c>FOR UPDATE</c> on the context's transaction, or <c>null</c>.</summary>
    public static async Task<OperationsJob?> LockAsync(
        OperationsDbContext context,
        long jobId,
        CancellationToken cancellationToken)
    {
        var rows = await context.Jobs
            .FromSql($"SELECT * FROM grimoire_operations.jobs WHERE id = {jobId} FOR UPDATE")
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        return rows.Count == 0 ? null : rows[0];
    }

    /// <summary>
    /// The summary as <see cref="IJobReader"/> reports it: a kind declared with
    /// <see cref="JobKind.RedactPayload"/> shows its arguments and partition key only as
    /// <see cref="JobKind.RedactedValue"/>.
    /// </summary>
    public static JobSummary ToSummary(OperationsJob row, JobKindCatalog kinds)
    {
        ArgumentNullException.ThrowIfNull(kinds);

        var summary = ToSummary(row);
        return kinds.Find(row.Kind) is { Kind.RedactPayload: true }
            ? summary with
            {
                Args = JobKind.RedactedValue,
                UniqueKey = summary.UniqueKey is null ? null : JobKind.RedactedValue
            }
            : summary;
    }

    public static JobSummary ToSummary(OperationsJob row)
    {
        ArgumentNullException.ThrowIfNull(row);

        return new JobSummary(
            row.Id,
            row.Kind,
            row.Queue,
            row.State,
            row.Attempt,
            row.MaxAttempts,
            row.Args,
            row.ArgsVersion,
            row.UniqueKey,
            ParseErrors(row.Errors),
            row.InsertedAt,
            row.ScheduledAt,
            row.AttemptedAt,
            row.CompletedAt,
            row.CancelledAt,
            row.DiscardedAt,
            row.AttemptedBy);
    }

    /// <summary>Bounds an error to <see cref="MaxErrorLength"/> characters without splitting a surrogate pair.</summary>
    public static string Bound(string error)
    {
        ArgumentNullException.ThrowIfNull(error);

        if (error.Length <= MaxErrorLength)
        {
            return error;
        }

        var length = MaxErrorLength;
        if (char.IsHighSurrogate(error[length - 1]))
        {
            length--;
        }

        return error[..length];
    }

    /// <summary>The error recorded for a handler exception: its type name and message, bounded.</summary>
    public static string Describe(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        var builder = new StringBuilder(exception.GetType().Name);
        if (!string.IsNullOrEmpty(exception.Message))
        {
            builder.Append(": ").Append(exception.Message);
        }

        return Bound(builder.ToString());
    }

    public static string StoppedAttempt(int attempt) =>
        string.Create(CultureInfo.InvariantCulture, $"worker stopped during attempt {attempt}");

    private static List<JobError> ParseErrors(string errors)
    {
        using var document = JsonDocument.Parse(errors);
        var parsed = new List<JobError>();
        foreach (var entry in document.RootElement.EnumerateArray())
        {
            parsed.Add(new JobError(
                entry.GetProperty("attempt").GetInt32(),
                entry.GetProperty("at").GetDateTimeOffset(),
                entry.GetProperty("error").GetString() ?? string.Empty));
        }

        return parsed;
    }
}
