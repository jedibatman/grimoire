using Grimoire.Server.Features.Contracts;
using Grimoire.Server.Features.Operations.Contracts;
using Grimoire.Server.Features.Operations.Internal.Faults;
using Grimoire.Server.Features.Operations.Internal.Jobs;
using Grimoire.Server.Features.Operations.Internal.Persistence;
using Grimoire.Server.Features.Operations.Internal.Retention;
using Grimoire.Server.Features.Operations.Internal.Scheduling;
using Grimoire.Server.Features.Operations.Internal.Worker;
using Grimoire.Server.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Grimoire.Server.Features.Operations.Internal;

/// <summary>
/// Registers Operations (design Decisions 5 and 6): the <c>grimoire_operations</c> context and
/// its <c>migrate</c> step; the job contracts and the process's one lazily built scheduler in
/// every mode; and, in <c>worker</c> mode only, the gated hosted service that registers the
/// schedules and starts the scheduler, the reconciler, and the 25-second shutdown timeout.
/// Web and the command modes resolve the scheduler only to schedule inside enlisted
/// transactions and never start it; <c>migrate</c> never resolves it.
/// </summary>
internal sealed class OperationsModule : IFeatureModule
{
    /// <summary>The host's shutdown timeout in worker mode (design Decision 6).</summary>
    public static readonly TimeSpan WorkerShutdownTimeout = TimeSpan.FromSeconds(25);

    public void AddServices(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        // Like the Accounts context: the migration role in migrate, the web role
        // elsewhere, behind the gate-aware interceptor, never a legacy connection.
        services.AddDbContextFactory<OperationsDbContext>((serviceProvider, options) =>
        {
            OperationsDbContextOptions.Configure(
                options,
                serviceProvider.GetRequiredService<TargetPlatformConnection>().ConnectionString);
            options.AddInterceptors(serviceProvider.GetRequiredService<ReadOnlyCommandInterceptor>());
        });

        services.AddSingleton<ITargetMigrationStep, OperationsMigrationsStep>();

        services.TryAddSingleton<IOperationsFaults, NoOperationsFaults>();
        services.TryAddSingleton(OperationsSchedulerSettings.Default);
        services.AddSingleton<OperationsContexts>();
        services.AddSingleton<JobKindCatalog>();
        services.AddSingleton<ActiveFires>();
        services.AddSingleton<OperationsScheduler>();
        services.AddSingleton<JobAttemptWriter>();
        services.AddSingleton<JobEnqueuer>();
        services.AddSingleton<IJobEnqueuer>(static provider => provider.GetRequiredService<JobEnqueuer>());
        services.AddSingleton<IJobReader, JobReader>();
        services.AddSingleton<IJobRecovery, JobRecovery>();
        services.AddSingleton<IJobScheduleRunner, JobScheduleRunner>();
        services.AddSingleton<ScheduleRegistrar>();

        services.AddJobKind<JobPruneArgs, JobPruneHandler>(
            new JobKind(JobPruneHandler.Kind, JobPruneHandler.Queue));
        services.AddJobSchedule(JobSchedule.Create(
            JobPruneHandler.ScheduleName,
            JobPruneHandler.Cron,
            JobPruneHandler.Kind,
            new JobPruneArgs(),
            JobPruneHandler.UniqueKey));

        if (TargetRuntimeModeRegistration.Find(services) is { Mode: TargetRuntimeMode.Worker, DocumentGeneration: false })
        {
            services.AddHostedService<OperationsWorkerService>();
            services.AddSingleton<JobReconciler>();
            services.AddHostedService(static provider => provider.GetRequiredService<JobReconciler>());
            services.Configure<HostOptions>(static options => options.ShutdownTimeout = WorkerShutdownTimeout);
        }
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
    }
}
