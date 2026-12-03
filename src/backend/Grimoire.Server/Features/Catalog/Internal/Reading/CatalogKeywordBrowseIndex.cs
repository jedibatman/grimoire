using System.Collections.Frozen;
using System.Data;
using Grimoire.Server.Features.Catalog.Internal.Persistence;
using Grimoire.Server.Features.Catalog.Internal.RulesSupport;
using Grimoire.Server.Features.Catalog.Internal.Summaries;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace Grimoire.Server.Features.Catalog.Internal.Reading;

/// <summary>
/// The keyword browse in memory (speed-up-mechanic-glossary design Decision 1): every browsable
/// concept in browse order, and for each keyword-equality key the positions of the concepts whose
/// stored keywords hold a spelling with that key. One index is held, tagged with the completed
/// import its build read and the UTC date its order was taken on, because the browse order puts
/// cards released on or before that date first.
/// </summary>
/// <remarks>
/// <para>
/// One build at a time, as the rules support snapshot builds: a read awaits the build in flight
/// with its own cancellation, and uses the index that build produced when it fits the import and
/// date the read observed. A request cancelling never cancels a build; <see cref="StopBuildsAsync"/>
/// does, for host shutdown. A failed build is not remembered: its exception reaches the reads
/// waiting on it, and the next read builds again.
/// </para>
/// <para>
/// A completed index replaces the held one unless the held one's import is newer, or, with the
/// same import, its date is later; so with the same import the held date never goes backwards.
/// </para>
/// </remarks>
internal sealed class CatalogKeywordBrowseIndex : IDisposable
{
    private readonly IDbContextFactory<CatalogDbContext> _contexts;
    private readonly CancellationTokenSource _stopping = new();
    private readonly Lock _gate = new();

    private Snapshot? _held;
    private TaskCompletionSource<Snapshot>? _build;
    private int _buildsStarted;
    private volatile bool _disposed;

    public CatalogKeywordBrowseIndex(IDbContextFactory<CatalogDbContext> contexts)
    {
        ArgumentNullException.ThrowIfNull(contexts);
        _contexts = contexts;
    }

    /// <summary>The index held now, or null before the first build.</summary>
    internal Snapshot? Held
    {
        get
        {
            lock (_gate)
            {
                return _held;
            }
        }
    }

    /// <summary>How many builds have started; a test seam.</summary>
    internal int BuildsStarted => Volatile.Read(ref _buildsStarted);

    /// <summary>
    /// The latest completed import as the snapshot observes it, read on <paramref name="context"/>
    /// through the same indexed query the keyword spellings cache uses.
    /// </summary>
    public static async Task<RulesSupportImport?> ObserveAsync(CatalogDbContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var import = await CatalogImportAuditReads.LatestSuccessful(context)
            .Select(static import => new { import.Id, import.FinishedAt, import.InsertedAt })
            .FirstOrDefaultAsync(cancellationToken);
        return import is null ? null : new RulesSupportImport(import.Id, import.FinishedAt, import.InsertedAt);
    }

    /// <summary>
    /// An index that fits <paramref name="observed"/> and <paramref name="today"/>: the held one,
    /// the one the build in flight produces, or a new build's. <paramref name="cancellationToken"/>
    /// stops the wait, not the build.
    /// </summary>
    public async Task<Snapshot> GetAsync(RulesSupportImport? observed, DateOnly today, CancellationToken cancellationToken)
    {
        while (true)
        {
            Task<Snapshot> build;
            lock (_gate)
            {
                if (_held is { } held && held.Fits(observed, today))
                {
                    return held;
                }

                build = (_build ??= Start(today)).Task;
            }

            var built = await build.WaitAsync(cancellationToken);
            if (built.Fits(observed, today))
            {
                return built;
            }

            // A build that started before this read observed a newer import, or for another
            // date: wait for, or start, the next one, which takes this read's date.
        }
    }

    /// <summary>
    /// Cancels the build in flight, and any later one, and awaits it; for host shutdown. After
    /// disposal it does nothing: every build already ended when the host first stopped.
    /// </summary>
    internal async Task StopBuildsAsync()
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            await _stopping.CancelAsync();
        }
        catch (ObjectDisposedException)
        {
            return;
        }

        TaskCompletionSource<Snapshot>? build;
        lock (_gate)
        {
            build = _build;
        }

        if (build is not null)
        {
            try
            {
                await build.Task;
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                // A cancelled or failed build has ended, which is all shutdown waits for.
            }
        }
    }

    public void Dispose()
    {
        _disposed = true;
        _stopping.Dispose();
    }

    /// <summary>Starts a build with the date <paramref name="today"/>; the caller holds the gate.</summary>
    private TaskCompletionSource<Snapshot> Start(DateOnly today)
    {
        var completion = new TaskCompletionSource<Snapshot>(TaskCreationOptions.RunContinuationsAsynchronously);

        // Every waiting read may have cancelled before a build fails; observe the failure so it
        // never surfaces as an unobserved task exception.
        _ = completion.Task.ContinueWith(
            static build => _ = build.Exception,
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
        Interlocked.Increment(ref _buildsStarted);
        _ = Task.Run(() => RunAsync(completion, today), CancellationToken.None);
        return completion;
    }

    /// <summary>Runs one build and always completes <paramref name="completion"/>, clearing the build in flight first.</summary>
    private async Task RunAsync(TaskCompletionSource<Snapshot> completion, DateOnly today)
    {
        var token = CancellationToken.None;
        try
        {
            token = _stopping.Token;
            token.ThrowIfCancellationRequested();
            var snapshot = await ReadAsync(today, token);
            lock (_gate)
            {
                if (snapshot.Replaces(_held))
                {
                    _held = snapshot;
                }

                Clear(completion);
            }

            completion.TrySetResult(snapshot);
        }
        catch (Exception exception)
        {
            lock (_gate)
            {
                Clear(completion);
            }

            if (token.IsCancellationRequested || _disposed)
            {
                // Shutdown is not a failure, whatever the cancelled or disposed read threw.
                completion.TrySetCanceled(token.IsCancellationRequested ? token : CancellationToken.None);
            }
            else
            {
                completion.TrySetException(exception);
            }
        }
    }

    /// <summary>One read-only repeatable-read transaction: the latest completed import, then the browse with its keywords.</summary>
    private async Task<Snapshot> ReadAsync(DateOnly today, CancellationToken cancellationToken)
    {
        await using var context = await _contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        await SetReadOnlyAsync(context, transaction, cancellationToken);

        var import = await ObserveAsync(context, cancellationToken);
        var command = CatalogSearchSql.KeywordBrowseIndex(today);
        var rows = await context.Database
            .SqlQueryRaw<Row>(command.Sql, [.. command.Parameters])
            .ToListAsync(cancellationToken);

        await transaction.RollbackAsync(cancellationToken);
        return Snapshot.Create(import, today, rows);
    }

    /// <summary>
    /// Marks the transaction read-only on its own connection: the context's read-only
    /// interceptor admits only <c>SELECT</c> and <c>SHOW</c>, which cannot set it.
    /// </summary>
    private static async Task SetReadOnlyAsync(
        CatalogDbContext context,
        IDbContextTransaction transaction,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            "SET TRANSACTION READ ONLY",
            (NpgsqlConnection)context.Database.GetDbConnection(),
            (NpgsqlTransaction)transaction.GetDbTransaction());
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>Clears the build in flight before its completion is set; the caller holds the gate.</summary>
    private void Clear(TaskCompletionSource<Snapshot> completion)
    {
        if (ReferenceEquals(_build, completion))
        {
            _build = null;
        }
    }

    /// <summary>One browsable concept and its stored keyword texts, a null for each JSON null element.</summary>
    internal sealed record Row(Guid Id, string?[] Keywords);

    /// <summary>One immutable index.</summary>
    internal sealed class Snapshot
    {
        private readonly Guid[] _ids;
        private readonly FrozenDictionary<string, int[]> _positions;

        private Snapshot(RulesSupportImport? import, DateOnly date, Guid[] ids, FrozenDictionary<string, int[]> positions)
        {
            Import = import;
            Date = date;
            _ids = ids;
            _positions = positions;
        }

        /// <summary>The completed import the build read, or null for a catalog with none.</summary>
        public RulesSupportImport? Import { get; }

        /// <summary>The UTC date the browse order was taken on.</summary>
        public DateOnly Date { get; }

        /// <summary>The browsable concepts.</summary>
        public int Count => _ids.Length;

        /// <summary>The keyword-equality keys the index holds.</summary>
        public int KeyCount => _positions.Count;

        /// <summary>
        /// The index of <paramref name="rows"/> in their order: for each key, the ascending
        /// positions of the rows holding a spelling with that key, each row once. A null element
        /// matches nothing, as in the SQL filter.
        /// </summary>
        public static Snapshot Create(RulesSupportImport? import, DateOnly date, IReadOnlyList<Row> rows)
        {
            ArgumentNullException.ThrowIfNull(rows);
            var ids = new Guid[rows.Count];
            var positions = new Dictionary<string, List<int>>(StringComparer.Ordinal);
            var keys = new HashSet<string>(StringComparer.Ordinal);
            for (var position = 0; position < rows.Count; position++)
            {
                ids[position] = rows[position].Id;
                keys.Clear();
                foreach (var keyword in rows[position].Keywords)
                {
                    if (keyword is not null && CatalogKeywords.Key(keyword) is var key && keys.Add(key))
                    {
                        if (!positions.TryGetValue(key, out var list))
                        {
                            positions[key] = list = [];
                        }

                        list.Add(position);
                    }
                }
            }

            return new Snapshot(
                import,
                date,
                ids,
                positions.ToFrozenDictionary(static entry => entry.Key, static entry => entry.Value.ToArray(), StringComparer.Ordinal));
        }

        /// <summary>
        /// The browse filtered by <paramref name="keys"/> (keyword-equality keys): its total, and
        /// its first <paramref name="limit"/> concepts in browse order.
        /// </summary>
        public (long Total, List<Guid> Ids) Page(IReadOnlyCollection<string> keys, int limit)
        {
            ArgumentNullException.ThrowIfNull(keys);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);
            var union = new SortedSet<int>();
            foreach (var key in keys)
            {
                if (_positions.TryGetValue(key, out var found))
                {
                    union.UnionWith(found);
                }
            }

            return (union.Count, [.. union.Take(limit).Select(position => _ids[position])]);
        }

        /// <summary>Whether a read that observed <paramref name="observed"/> on <paramref name="today"/> may use this index.</summary>
        public bool Fits(RulesSupportImport? observed, DateOnly today)
        {
            return Date == today && RulesSupportImport.Compare(Import, observed) >= 0;
        }

        /// <summary>
        /// Whether this index replaces <paramref name="held"/>: unless the held import is newer,
        /// or, with the same import, the held date is later.
        /// </summary>
        public bool Replaces(Snapshot? held)
        {
            if (held is null)
            {
                return true;
            }

            var order = RulesSupportImport.Compare(Import, held.Import);
            return order > 0 || (order == 0 && Date >= held.Date);
        }
    }
}
