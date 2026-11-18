using Grimoire.Server.Features.Operations.Internal.Persistence;
using Quartz;

namespace Grimoire.Server.Features.Operations.Internal.Scheduling;

/// <summary>
/// The one Quartz.NET configuration every Operations scheduler uses (migrate-catalog-
/// ingestion-operations design Decision 5): the clustered PostgreSQL store under
/// <c>grimoire_operations.qrtz_</c>, scheduler name <c>grimoire</c> with generated
/// instance ids, eight threads, System.Text.Json job data, enlisted transactions,
/// interruption on every shutdown with the interrupted firing handed back for recovery,
/// and <see cref="SchemaProvisioning.Validate"/>: the scheduler never creates or alters
/// its schema, which only <c>migrate</c> owns.
/// </summary>
internal static class OperationsQuartzConfiguration
{
    public const string SchedulerName = "grimoire";
    public const int ThreadCount = 8;

    /// <summary>A fire later than this misfires (design Decision 6).</summary>
    public static readonly TimeSpan MisfireThreshold = TimeSpan.FromSeconds(60);

    /// <param name="quartz">The builder <c>AddQuartz</c> or <c>QuartzSchedulerBuilder</c> hands out.</param>
    /// <param name="connectionString">The web-role target-database connection.</param>
    /// <param name="clustering">Adjusts the clustering check-in; tests shorten it.</param>
    /// <param name="store">Adjusts the store options after the defaults; tests shorten the misfire threshold.</param>
    public static IQuartzBuilder UseOperationsStore(
        this IQuartzBuilder quartz,
        string connectionString,
        Action<ClusteringOptions>? clustering = null,
        Action<AdoJobStoreOptions>? store = null)
    {
        ArgumentNullException.ThrowIfNull(quartz);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        quartz.ConfigureScheduler(static options =>
        {
            options.InstanceName = SchedulerName;
            options.ShutdownJobInterruption = ShutdownJobInterruption.Always;
        });
        quartz.UseDefaultThreadPool(ThreadCount);
        quartz.UsePersistentStore(persistent =>
        {
            persistent.UsePostgres(connectionString);
            persistent.UseClustering(options => clustering?.Invoke(options));
            persistent.UseSystemTextJsonSerializer();
            persistent.ConfigureStore(options =>
            {
                options.TablePrefix = OperationsDbContext.QuartzTablePrefix;
                options.SchemaProvisioning = SchemaProvisioning.Validate;
                options.AcceptEnlistedTransactions = true;
                options.RecoverFiringsCancelledByShutdown = true;
                options.MisfireThreshold = MisfireThreshold;
                store?.Invoke(options);
            });
        });

        return quartz;
    }
}
