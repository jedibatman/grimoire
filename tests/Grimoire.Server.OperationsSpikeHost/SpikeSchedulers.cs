using Grimoire.Server.Features.Operations.Internal.Scheduling;
using Microsoft.Extensions.DependencyInjection;
using Quartz;

namespace Grimoire.Server.OperationsSpikeHost;

/// <summary>
/// Builds one scheduler with the production Operations store configuration
/// (<see cref="OperationsQuartzConfiguration"/>: clustered, <c>grimoire</c>,
/// <c>SchemaProvisioning.Validate</c>, enlisted transactions, interruption on every
/// shutdown with recovery hand-back), an explicit instance id, a one-second idle wait so
/// a test does not wait out the default, and the spike's probe and runner settings.
/// </summary>
public static class SpikeSchedulers
{
    public static StandaloneSchedulerFactory Build(
        string connectionString,
        string instanceId,
        SpikeProbe probe,
        Action<ClusteringOptions>? clustering = null,
        Action<AdoJobStoreOptions>? store = null)
    {
        ArgumentNullException.ThrowIfNull(probe);

        return QuartzSchedulerBuilder.Create(quartz =>
        {
            quartz.UseOperationsStore(connectionString, clustering, store);
            quartz.ConfigureScheduler(options =>
            {
                options.InstanceId = instanceId;
                options.IdleWaitTime = TimeSpan.FromSeconds(1);
            });
            quartz.Services.AddSingleton(probe);
            quartz.Services.AddSingleton(new SpikeRunnerSettings(connectionString));
        }).Build();
    }
}
