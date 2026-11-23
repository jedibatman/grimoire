using Grimoire.Server.Features.Accounts.Internal.Persistence;
using Grimoire.Server.Infrastructure.Diagnostics;
using Grimoire.Server.Infrastructure.Persistence;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace Grimoire.Server.Features.Accounts.Internal.Credentials;

/// <summary>
/// <c>migrate</c> step 5 (design Decision 10): provision each missing active credential
/// and leave existing ones untouched. Only <c>migrate</c> generates keys; the platform
/// step has already made sure a Data Protection key exists, and the run's advisory lock
/// plus the one-active-per-purpose index keep concurrent runs from both provisioning.
/// </summary>
internal sealed class CredentialProvisioningStep(
    IDbContextFactory<AccountsDbContext> contexts,
    IDataProtectionProvider dataProtection,
    TimeProvider timeProvider,
    ILogger<CredentialProvisioningStep> logger) : ITargetMigrationStep
{
    public int Order => TargetMigrationStepOrder.Credentials;

    public Task PreflightAsync(TargetMigrationRun run, CancellationToken cancellationToken) => Task.CompletedTask;

    public async Task RunAsync(TargetMigrationRun run, CancellationToken cancellationToken)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        var activePurposes = await context.Credentials
            .AsNoTracking()
            .Where(static credential => credential.Status == ProviderCredential.ActiveStatus)
            .Select(static credential => credential.Purpose)
            .ToListAsync(cancellationToken);

        var protector = CredentialMaterial.CreateProtector(dataProtection);
        var now = timeProvider.GetUtcNow();
        var provisioned = 0;

        if (!activePurposes.Contains(ProviderCredential.SigningPurpose))
        {
            context.Credentials.Add(CredentialMaterial.CreateSigning(protector, now));
            provisioned++;
        }

        if (!activePurposes.Contains(ProviderCredential.EncryptionPurpose))
        {
            context.Credentials.Add(CredentialMaterial.CreateEncryption(protector, now));
            provisioned++;
        }

        if (provisioned > 0)
        {
            await context.SaveChangesAsync(cancellationToken);
        }

        TargetDiagnosticEvents.TargetCredentialsProvisioned(logger, provisioned);
    }

    public IReadOnlyList<string> GrantStatements(string quotedWebRole) => [];

    public IReadOnlyList<TargetPrivilegeFact> PrivilegeFacts => [];
}
