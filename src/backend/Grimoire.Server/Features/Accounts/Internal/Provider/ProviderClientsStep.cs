using Grimoire.Server.Configuration;
using Grimoire.Server.Features.Accounts.Internal.Persistence;
using Grimoire.Server.Infrastructure.Diagnostics;
using Grimoire.Server.Infrastructure.Persistence;
using OpenIddict.Abstractions;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Grimoire.Server.Features.Accounts.Internal.Provider;

/// <summary>
/// <c>migrate</c> step 6 (design Decision 11): reconcile the checked-in client manifest
/// into the OpenIddict application store.
/// <list type="bullet">
/// <item>Step 1's preflight validates the whole manifest, the issuer, and every
/// confidential secret variable, so an invalid manifest changes nothing.</item>
/// <item>A missing client is created; a present one has its non-secret fields replaced
/// only when they differ. A client the manifest does not declare is never touched.</item>
/// <item>A confidential client's secret is stored only as OpenIddict's hash. When the
/// configured value no longer verifies against it, that client's authorizations and
/// tokens are revoked and then the hash is replaced, in one transaction, so the old
/// secret and everything issued under it stop working at once, and a failed run is
/// repeated whole by the next one.</item>
/// </list>
/// </summary>
internal sealed class ProviderClientsStep(
    IConfiguration configuration,
    IServiceScopeFactory scopes,
    ILogger<ProviderClientsStep> logger) : ITargetMigrationStep
{
    public int Order => TargetMigrationStepOrder.Clients;

    public Task PreflightAsync(TargetMigrationRun run, CancellationToken cancellationToken)
    {
        _ = ReadManifest();
        return Task.CompletedTask;
    }

    public async Task RunAsync(TargetMigrationRun run, CancellationToken cancellationToken)
    {
        var definitions = ReadManifest();

        await using var scope = scopes.CreateAsyncScope();
        var applications = scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();
        var authorizations = scope.ServiceProvider.GetRequiredService<IOpenIddictAuthorizationManager>();
        var tokens = scope.ServiceProvider.GetRequiredService<IOpenIddictTokenManager>();
        var db = scope.ServiceProvider.GetRequiredService<AccountsDbContext>();

        // Look every client up first, so a refused type change writes no client at all.
        var current = new List<(ProviderClientDefinition Definition, object? Application)>();
        foreach (var definition in definitions)
        {
            var application = await applications.FindByClientIdAsync(definition.ClientId, cancellationToken);
            if (application is not null &&
                !definition.Confidential &&
                await applications.HasClientTypeAsync(application, ClientTypes.Confidential, cancellationToken))
            {
                throw new TargetConfigurationRefusedException(
                    ProviderClientManifest.RefusalReason,
                    "Identity:Clients declares a stored confidential client as public; reconciliation never removes a stored secret.");
            }

            current.Add((definition, application));
        }

        int created = 0, updated = 0, rotated = 0, unchanged = 0;
        foreach (var (definition, application) in current)
        {
            if (application is null)
            {
                var descriptor = new OpenIddictApplicationDescriptor();
                definition.Apply(descriptor);
                descriptor.ClientSecret = definition.Secret;
                await applications.CreateAsync(descriptor, cancellationToken);
                created++;
                continue;
            }

            var stored = new OpenIddictApplicationDescriptor();
            await applications.PopulateAsync(stored, application, cancellationToken);
            var before = Fingerprint(stored);
            definition.Apply(stored);

            var rotate = definition.Confidential &&
                !await applications.ValidateClientSecretAsync(application, definition.Secret!, cancellationToken);
            if (!rotate)
            {
                if (string.Equals(before, Fingerprint(stored), StringComparison.Ordinal))
                {
                    unchanged++;
                    continue;
                }

                await applications.UpdateAsync(application, stored, cancellationToken);
                updated++;
                continue;
            }

            // Revoke first and replace the hash last, in one transaction. A failure
            // anywhere leaves the old hash, so the next run still sees the secret as
            // changed and repeats the whole rotation; revocation is idempotent.
            var applicationId = await applications.GetIdAsync(application, cancellationToken)
                ?? throw new InvalidOperationException("A stored client has no identifier.");
            await using (var transaction = await db.Database.BeginTransactionAsync(cancellationToken))
            {
                await authorizations.RevokeByApplicationIdAsync(applicationId, cancellationToken);
                await tokens.RevokeByApplicationIdAsync(applicationId, cancellationToken);

                // A changed value makes OpenIddict hash and replace the stored secret.
                stored.ClientSecret = definition.Secret;
                await applications.UpdateAsync(application, stored, cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }

            rotated++;
        }

        TargetDiagnosticEvents.ProviderClientsReconciled(logger, created, updated, rotated, unchanged);
    }

    public IReadOnlyList<string> GrantStatements(string quotedWebRole) => [];

    public IReadOnlyList<TargetPrivilegeFact> PrivilegeFacts => [];

    private IReadOnlyList<ProviderClientDefinition> ReadManifest()
    {
        return ProviderClientManifest.Read(configuration, Environment.GetEnvironmentVariable);
    }

    /// <summary>Every non-secret field the manifest owns, in a stable order.</summary>
    private static string Fingerprint(OpenIddictApplicationDescriptor descriptor)
    {
        static string Sorted(IEnumerable<string> values) =>
            string.Join(' ', values.Order(StringComparer.Ordinal));

        return string.Join(
            '\n',
            descriptor.ClientId,
            descriptor.DisplayName,
            descriptor.ApplicationType,
            descriptor.ClientType,
            descriptor.ConsentType,
            Sorted(descriptor.RedirectUris.Select(static uri => uri.AbsoluteUri)),
            Sorted(descriptor.PostLogoutRedirectUris.Select(static uri => uri.AbsoluteUri)),
            Sorted(descriptor.Permissions),
            Sorted(descriptor.Requirements),
            Sorted(descriptor.Settings.Select(static setting => setting.Key + "=" + setting.Value)));
    }
}
