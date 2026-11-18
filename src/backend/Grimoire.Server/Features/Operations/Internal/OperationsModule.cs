using Grimoire.Server.Features.Contracts;
using Grimoire.Server.Features.Operations.Internal.Persistence;
using Grimoire.Server.Infrastructure.Persistence;

namespace Grimoire.Server.Features.Operations.Internal;

/// <summary>
/// Registers the Operations persistence: the <c>grimoire_operations</c> context on the
/// runtime mode's target-database connection, and the <c>migrate</c> step that applies
/// its migrations (the job record and the Quartz.NET store) and grants the web role.
/// No mode starts or resolves a scheduler yet.
/// </summary>
internal sealed class OperationsModule : IFeatureModule
{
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
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
    }
}
