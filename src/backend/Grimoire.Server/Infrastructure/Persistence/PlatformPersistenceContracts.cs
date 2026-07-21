namespace Grimoire.Server.Infrastructure.Persistence;

public interface IPlatformMigrationRunner
{
    Task RunAsync(CancellationToken cancellationToken);
}

public interface IPlatformReadinessProbe
{
    Task<PlatformReadinessResult> CheckAsync(CancellationToken cancellationToken);
}

public sealed record PlatformReadinessResult(bool IsReady, string? Reason)
{
    public const string DatabaseUnreachableReason = "target_database_unreachable";
    public const string MigrationsOutOfDateReason = "target_migrations_out_of_date";
    public const string ProbeFailedReason = "target_readiness_probe_failed";

    public static PlatformReadinessResult Ready { get; } = new(true, null);
}
