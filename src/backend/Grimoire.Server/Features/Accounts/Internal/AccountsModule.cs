using Grimoire.Server.Features.Accounts.Internal.Credentials;
using Grimoire.Server.Features.Accounts.Internal.Persistence;
using Grimoire.Server.Features.Contracts;
using Grimoire.Server.Infrastructure.Persistence;

namespace Grimoire.Server.Features.Accounts.Internal;

internal sealed class AccountsModule : IFeatureModule
{
    public void AddServices(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        // The Accounts context binds to the runtime mode's target-database connection
        // (the migration role in migrate, the web role elsewhere) through the gate-aware
        // interceptor. It never resolves a legacy connection.
        services.AddDbContextFactory<AccountsDbContext>((serviceProvider, options) =>
        {
            AccountsDbContextOptions.Configure(
                options,
                serviceProvider.GetRequiredService<TargetPlatformConnection>().ConnectionString);
            options.AddInterceptors(serviceProvider.GetRequiredService<ReadOnlyCommandInterceptor>());
        });

        // The OpenIddict stores resolve the same context, so they bind to the same
        // connection. The provider itself is registered with the authorization server.
        services.AddOpenIddict().AddCore(static options =>
            options.UseEntityFrameworkCore().UseDbContext<AccountsDbContext>());

        services.AddSingleton(new TargetAdoptedTable("public", "users"));
        services.AddSingleton(new TargetAdoptedTable("public", "external_identities"));
        services.AddSingleton<ITargetMigrationStep, IdentityShapeStep>();
        services.AddSingleton<ITargetMigrationStep, IdentityMigrationsStep>();
        services.AddSingleton<ITargetMigrationStep, CredentialProvisioningStep>();
        services.AddSingleton<ITargetReadinessCheck, AccountsReadinessCheck>();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
    }
}
