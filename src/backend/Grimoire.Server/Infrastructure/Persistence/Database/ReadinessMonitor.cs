using System.Data;
using System.Net.Sockets;
using Grimoire.Server.Configuration;
using Grimoire.Server.Infrastructure.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Grimoire.Server.Infrastructure.Persistence.Database;

/// <summary>The web process's latest readiness pass.</summary>
public sealed record ReadinessSnapshot(
    ReadinessState State,
    string? Reason,
    DatabaseRefusedException? Refusal)
{
    public static ReadinessSnapshot Open { get; } = new(ReadinessState.Open, null, null);

    public static ReadinessSnapshot Pending(string reason) =>
        new(ReadinessState.Pending, reason, null);
}

/// <summary>
/// The web readiness gate's driver. Startup runs one pass: a
/// refused database fails startup, and an unreachable or pending one starts the
/// process not-ready and keeps polling until the gate opens. A pass holds the shared
/// <c>migrate</c> advisory lock inside its own transaction, so it never reads between
/// two migration steps, and it opens the gate only when the guard, the platform
/// migrations, and every <see cref="IReadinessCheck"/> pass. A refusal found
/// after startup stops the application, and <c>Program</c> exits non-zero.
/// </summary>
public sealed class ReadinessMonitor(
    ReadinessGate gate,
    PlatformConnection platform,
    IDbContextFactory<PlatformDbContext> platformContexts,
    IEnumerable<IReadinessCheck> checks,
    IConfiguration configuration,
    IHostApplicationLifetime lifetime,
    TimeProvider timeProvider,
    ILogger<ReadinessMonitor> logger) : IHostedService, IDisposable
{
    /// <summary>The migration advisory lock is held: <c>migrate</c> is running.</summary>
    public const string MigrationRunningReason = "migration_running";

    /// <summary>Platform migrations are not all applied.</summary>
    public const string PlatformMigrationsPendingReason = "platform_migrations_pending";

    /// <summary>A grant or table the pass reads does not exist yet (42501 or 42P01).</summary>
    public const string ObjectsPendingReason = "objects_pending";

    private const string PlatformHistorySql =
        $"SELECT \"MigrationId\" FROM {PlatformDbContext.SchemaName}.\"{PlatformDbContext.MigrationsHistoryTableName}\"";

    private readonly IReadinessCheck[] _checks = [.. checks.OrderBy(static check => check.Order)];
    private readonly SemaphoreSlim _passLock = new(1, 1);
    private readonly CancellationTokenSource _stopping = new();
    private ReadinessSnapshot _current = ReadinessSnapshot.Pending(
        PlatformReadinessResult.DatabaseUnreachableReason);
    private Task? _polling;
    private volatile bool _started;
    private int _disposed;

    public ReadinessSnapshot Current => _current;

    /// <summary>The refusal that stopped the application after startup, if any.</summary>
    public DatabaseRefusedException? RefusalAfterStartup { get; private set; }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var snapshot = await CheckNowAsync(cancellationToken);
        if (snapshot.Refusal is not null)
        {
            throw snapshot.Refusal;
        }

        _started = true;
        if (!gate.IsOpen)
        {
            _polling = PollAsync(_stopping.Token);
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        // A host whose startup failed, or that already stopped, may dispose the
        // monitor before a later stop call reaches it.
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        try
        {
            await _stopping.CancelAsync();
        }
        catch (ObjectDisposedException)
        {
            // Dispose cancels before it disposes, so stopping is already requested.
            return;
        }

        if (_polling is not null)
        {
            try
            {
                await _polling.WaitAsync(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                // Stopping.
            }
        }
    }

    /// <summary>
    /// Runs one pass now unless the gate is already open. Concurrent callers share
    /// passes one at a time; <c>/health/ready</c> calls this on every request.
    /// </summary>
    public async Task<ReadinessSnapshot> CheckNowAsync(CancellationToken cancellationToken)
    {
        if (gate.IsOpen)
        {
            return ReadinessSnapshot.Open;
        }

        await _passLock.WaitAsync(cancellationToken);
        try
        {
            if (gate.IsOpen)
            {
                return ReadinessSnapshot.Open;
            }

            var snapshot = await EvaluateAsync(cancellationToken);
            Apply(snapshot);
            return snapshot;
        }
        finally
        {
            _passLock.Release();
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _stopping.Cancel();
        _stopping.Dispose();
        _passLock.Dispose();
    }

    private async Task PollAsync(CancellationToken cancellationToken)
    {
        var interval = PersistenceConfiguration.GetReadinessPollInterval(configuration);
        try
        {
            while (!gate.IsOpen && RefusalAfterStartup is null)
            {
                await Task.Delay(interval, timeProvider, cancellationToken);
                await CheckNowAsync(cancellationToken);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The host is stopping.
        }
    }

    private void Apply(ReadinessSnapshot snapshot)
    {
        var previous = _current;
        _current = snapshot;

        switch (snapshot.State)
        {
            case ReadinessState.Open:
                gate.Open();
                DiagnosticEvents.ReadinessGateOpened(logger);
                break;
            case ReadinessState.Pending when previous.Reason != snapshot.Reason:
                DiagnosticEvents.ReadinessPending(logger, snapshot.Reason!);
                break;
            case ReadinessState.Refused:
                DiagnosticEvents.DatabaseRefused(
                    logger,
                    "web",
                    snapshot.Refusal!.Reason,
                    snapshot.Refusal.ObjectClass);
                if (_started && RefusalAfterStartup is null)
                {
                    RefusalAfterStartup = snapshot.Refusal;
                    lifetime.StopApplication();
                }

                break;
        }
    }

    private async Task<ReadinessSnapshot> EvaluateAsync(CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(platform.ConnectionString);
        try
        {
            await connection.OpenAsync(cancellationToken);
        }
        catch (Exception exception) when (IsUnreachable(exception, cancellationToken))
        {
            return ReadinessSnapshot.Pending(PlatformReadinessResult.DatabaseUnreachableReason);
        }

        try
        {
            ReadinessSnapshot snapshot;
            await using (var transaction = await connection.BeginTransactionAsync(
                IsolationLevel.ReadCommitted,
                cancellationToken))
            {
                try
                {
                    await using (var readOnly = new NpgsqlCommand(
                        "SET TRANSACTION READ ONLY",
                        connection,
                        transaction))
                    {
                        await readOnly.ExecuteNonQueryAsync(cancellationToken);
                    }

                    snapshot = await EvaluateInTransactionAsync(connection, transaction, cancellationToken);
                }
                finally
                {
                    if (connection.State == ConnectionState.Open)
                    {
                        await transaction.RollbackAsync(CancellationToken.None);
                    }
                }
            }

            if (snapshot.State == ReadinessState.Open)
            {
                // Npgsql caches the database's types per connection string from the
                // first connection, which a pending pass may have opened before
                // migrate created citext and the identity tables (or before the database
                // was recreated). Reload them before the gate lets any request use the
                // same connection string.
                await connection.ReloadTypesAsync(cancellationToken);
            }

            return snapshot;
        }
        catch (DatabaseRefusedException refusal)
        {
            return new ReadinessSnapshot(ReadinessState.Refused, refusal.Reason, refusal);
        }
        catch (PostgresException exception) when (exception.SqlState is
            PostgresErrorCodes.InsufficientPrivilege or PostgresErrorCodes.UndefinedTable)
        {
            return ReadinessSnapshot.Pending(ObjectsPendingReason);
        }
        catch (Exception exception) when (IsUnreachable(exception, cancellationToken))
        {
            return ReadinessSnapshot.Pending(PlatformReadinessResult.DatabaseUnreachableReason);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            DiagnosticEvents.PlatformReadinessProbeFailed(
                logger,
                PlatformReadinessResult.ProbeFailedReason);
            return ReadinessSnapshot.Pending(PlatformReadinessResult.ProbeFailedReason);
        }
    }

    private async Task<ReadinessSnapshot> EvaluateInTransactionAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        CancellationToken cancellationToken)
    {
        await using (var lockCommand = new NpgsqlCommand(
            "SELECT pg_try_advisory_xact_lock_shared(@key)",
            connection,
            transaction))
        {
            lockCommand.Parameters.AddWithValue("key", PlatformMigrationRunner.MigrationLockKey);
            if (!(bool)(await lockCommand.ExecuteScalarAsync(cancellationToken))!)
            {
                return ReadinessSnapshot.Pending(MigrationRunningReason);
            }
        }

        var outcome = await DatabaseGuard.EvaluateAsync(
            connection,
            transaction,
            GuardPolicy.Web,
            MigrationArguments.None,
            cancellationToken);
        if (outcome.IsPending)
        {
            return ReadinessSnapshot.Pending(outcome.PendingReason!);
        }

        if (!await PlatformMigrationsAppliedAsync(connection, transaction, cancellationToken))
        {
            return ReadinessSnapshot.Pending(PlatformMigrationsPendingReason);
        }

        var context = new ReadinessCheckContext(connection, transaction, outcome.Marker!);
        foreach (var check in _checks)
        {
            var result = await check.CheckAsync(context, cancellationToken);
            switch (result.State)
            {
                case ReadinessState.Pending:
                    return ReadinessSnapshot.Pending(result.Reason ?? ObjectsPendingReason);
                case ReadinessState.Refused:
                    throw new DatabaseRefusedException(
                        result.Reason ?? "readiness_refused",
                        result.ObjectClass ?? "unknown");
            }
        }

        return ReadinessSnapshot.Open;
    }

    private async Task<bool> PlatformMigrationsAppliedAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        CancellationToken cancellationToken)
    {
        await using var context = await platformContexts.CreateDbContextAsync(cancellationToken);
        var known = context.Database.GetMigrations().ToHashSet(StringComparer.Ordinal);

        await using var command = new NpgsqlCommand(PlatformHistorySql, connection, transaction);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            known.Remove(reader.GetString(0));
        }

        return known.Count == 0;
    }

    private static bool IsUnreachable(Exception exception, CancellationToken cancellationToken)
    {
        if (exception is OperationCanceledException && cancellationToken.IsCancellationRequested)
        {
            return false;
        }

        return exception is NpgsqlException and not PostgresException
            or SocketException
            or TimeoutException
            or PostgresException
        {
            SqlState: PostgresErrorCodes.InvalidCatalogName
                    or PostgresErrorCodes.InvalidPassword
                    or PostgresErrorCodes.InvalidAuthorizationSpecification
                    or PostgresErrorCodes.CannotConnectNow
                    or PostgresErrorCodes.TooManyConnections
                    or PostgresErrorCodes.AdminShutdown
        };
    }
}
