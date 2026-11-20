using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Grimoire.Server.Features.Operations.Internal.Persistence;

/// <summary>
/// The Operations context (migrate-catalog-ingestion-operations design Decision 5). It
/// owns the <c>grimoire_operations</c> schema with its own migration history: the
/// operator-visible <c>jobs</c> table and, created by a migration from the pinned
/// Quartz.NET 4.7.3 script, the <c>qrtz_</c> job store. It binds only to the
/// target-database connection of the runtime mode.
/// </summary>
internal sealed class OperationsDbContext(DbContextOptions<OperationsDbContext> options) : DbContext(options)
{
    public const string SchemaName = "grimoire_operations";
    public const string MigrationsHistoryTableName = "__ef_migrations_history";
    public const string JobsTable = "jobs";

    /// <summary>The Quartz.NET table prefix, schema-qualified, as the job store is configured.</summary>
    public const string QuartzTablePrefix = $"{SchemaName}.{QuartzTableNamePrefix}";

    /// <summary>The Quartz.NET table-name prefix without the schema.</summary>
    public const string QuartzTableNamePrefix = "qrtz_";

    /// <summary>
    /// Every table the Quartz.NET 4.7.3 PostgreSQL script creates, without the prefix.
    /// The web role gets DML on each, and a fact fails <c>migrate</c> when one is missing it.
    /// </summary>
    public static IReadOnlyList<string> QuartzTables { get; } =
    [
        "job_details",
        "triggers",
        "simple_triggers",
        "cron_triggers",
        "simprop_triggers",
        "blob_triggers",
        "calendars",
        "paused_trigger_grps",
        "paused_job_grps",
        "fired_triggers",
        "scheduler_state",
        "locks",
        "execution_history",
        "misfire_history",
        "job_status"
    ];

    /// <summary>The job states, in the order design Decision 5 lists them.</summary>
    public static IReadOnlyList<string> JobStates { get; } =
    [
        OperationsJob.Available,
        OperationsJob.Scheduled,
        OperationsJob.Executing,
        OperationsJob.Retryable,
        OperationsJob.Completed,
        OperationsJob.Discarded,
        OperationsJob.Cancelled
    ];

    /// <summary>The incomplete states the partition index covers.</summary>
    public static IReadOnlyList<string> IncompleteJobStates { get; } =
    [
        OperationsJob.Available,
        OperationsJob.Scheduled,
        OperationsJob.Executing,
        OperationsJob.Retryable
    ];

    public DbSet<OperationsJob> Jobs => Set<OperationsJob>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        modelBuilder.HasDefaultSchema(SchemaName);

        modelBuilder.Entity<OperationsJob>(entity =>
        {
            entity.ToTable(JobsTable, static table =>
            {
                table.HasCheckConstraint("ck_jobs_state", $"state IN ({StateList(JobStates)})");
                table.HasCheckConstraint("ck_jobs_max_attempts", "max_attempts >= 1");
            });
            entity.HasKey(job => job.Id);
            entity.Property(job => job.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            entity.Property(job => job.Kind).HasColumnName("kind").IsRequired();
            entity.Property(job => job.Queue).HasColumnName("queue").IsRequired();
            entity.Property(job => job.Args).HasColumnName("args").HasColumnType("jsonb").IsRequired();
            entity.Property(job => job.ArgsVersion).HasColumnName("args_version");
            entity.Property(job => job.State).HasColumnName("state").IsRequired();
            entity.Property(job => job.Attempt).HasColumnName("attempt").HasDefaultValue(0);
            // The database default serves raw SQL inserts. EF always sends the entity's
            // value, so an explicit 0 reaches the check constraint instead of silently
            // becoming the default.
            entity.Property(job => job.MaxAttempts)
                .HasColumnName("max_attempts")
                .HasDefaultValue(OperationsJob.DefaultMaxAttempts)
                .ValueGeneratedNever();
            entity.Property(job => job.UniqueKey).HasColumnName("unique_key");
            entity.Property(job => job.Errors)
                .HasColumnName("errors")
                .HasColumnType("jsonb")
                .HasDefaultValueSql("'[]'::jsonb")
                .IsRequired();
            entity.Property(job => job.InsertedAt).HasColumnName("inserted_at");
            entity.Property(job => job.ScheduledAt).HasColumnName("scheduled_at");
            entity.Property(job => job.AttemptedAt).HasColumnName("attempted_at");
            entity.Property(job => job.CompletedAt).HasColumnName("completed_at");
            entity.Property(job => job.CancelledAt).HasColumnName("cancelled_at");
            entity.Property(job => job.DiscardedAt).HasColumnName("discarded_at");
            entity.Property(job => job.AttemptedBy).HasColumnName("attempted_by");
            entity.Property(job => job.FireInstanceId).HasColumnName("fire_instance_id");

            // One incomplete job per partition (design Decision 6). A null key never
            // conflicts, because a unique index treats nulls as distinct.
            entity.HasIndex(job => new { job.Queue, job.UniqueKey })
                .IsUnique()
                .HasFilter($"state IN ({StateList(IncompleteJobStates)})")
                .HasDatabaseName("ux_jobs_queue_unique_key_incomplete");
        });
    }

    private static string StateList(IEnumerable<string> states)
    {
        return string.Join(", ", states.Select(static state => $"'{state}'"));
    }
}

/// <summary>
/// A row of <c>grimoire_operations.jobs</c>: the operator-visible job whose id the job
/// summary returns. Timestamps are UTC.
/// </summary>
internal sealed class OperationsJob
{
    /// <summary>The attempts a job gets when its kind sets none.</summary>
    public const int DefaultMaxAttempts = 5;

    public const string Available = "available";
    public const string Scheduled = "scheduled";
    public const string Executing = "executing";
    public const string Retryable = "retryable";
    public const string Completed = "completed";
    public const string Discarded = "discarded";
    public const string Cancelled = "cancelled";

    public long Id { get; set; }

    public string Kind { get; set; } = string.Empty;

    public string Queue { get; set; } = string.Empty;

    /// <summary>The small versioned payload, as JSON text.</summary>
    public string Args { get; set; } = "{}";

    public int ArgsVersion { get; set; }

    public string State { get; set; } = Available;

    public int Attempt { get; set; }

    public int MaxAttempts { get; set; } = DefaultMaxAttempts;

    /// <summary>The partition key; <c>null</c> never conflicts.</summary>
    public string? UniqueKey { get; set; }

    /// <summary>The JSON array of <c>{attempt, at, error}</c> entries.</summary>
    public string Errors { get; set; } = "[]";

    public DateTimeOffset InsertedAt { get; set; }

    public DateTimeOffset ScheduledAt { get; set; }

    public DateTimeOffset? AttemptedAt { get; set; }

    public DateTimeOffset? CompletedAt { get; set; }

    public DateTimeOffset? CancelledAt { get; set; }

    public DateTimeOffset? DiscardedAt { get; set; }

    /// <summary>The worker instance that claimed the current attempt.</summary>
    public string? AttemptedBy { get; set; }

    /// <summary>The Quartz fire instance id of the claiming fire.</summary>
    public string? FireInstanceId { get; set; }
}

/// <summary>The Operations context's provider options, shared by the runtime and design time.</summary>
internal static class OperationsDbContextOptions
{
    public static void Configure(DbContextOptionsBuilder options, string connectionString)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        options.UseNpgsql(
            connectionString,
            npgsql => npgsql.MigrationsHistoryTable(
                OperationsDbContext.MigrationsHistoryTableName,
                OperationsDbContext.SchemaName));
        options.EnableDetailedErrors(false);
        options.EnableSensitiveDataLogging(false);
    }

    /// <summary>
    /// Options for a context that joins a caller's open connection (the enqueuer's atomic
    /// intent, design Decision 6). The context never opens or closes that connection.
    /// </summary>
    public static void Configure(DbContextOptionsBuilder options, System.Data.Common.DbConnection connection)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(connection);

        options.UseNpgsql(
            connection,
            npgsql => npgsql.MigrationsHistoryTable(
                OperationsDbContext.MigrationsHistoryTableName,
                OperationsDbContext.SchemaName));
        options.EnableDetailedErrors(false);
        options.EnableSensitiveDataLogging(false);
    }
}

internal sealed class OperationsDbContextDesignTimeFactory : IDesignTimeDbContextFactory<OperationsDbContext>
{
    private const string DesignTimeConnectionString =
        "Host=localhost;Port=55433;Database=grimoire_target;Username=grimoire";

    public OperationsDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<OperationsDbContext>();
        OperationsDbContextOptions.Configure(options, DesignTimeConnectionString);

        return new OperationsDbContext(options.Options);
    }
}
