using Grimoire.Server.Features.Accounts.Internal.Credentials;
using Grimoire.Server.Features.Accounts.Internal.Persistence;
using Grimoire.Server.Features.Accounts.Internal.Provider;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.Infrastructure.Persistence.LegacyIdentity;
using Grimoire.Server.Infrastructure.Persistence.TargetDatabase;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace Grimoire.Server.Features.Accounts.Internal;

/// <summary>
/// The Accounts part of the web readiness gate (design Decisions 4 and 10), run inside
/// the gate's read-only transaction after the guard and platform migrations pass:
/// <list type="number">
/// <item>every <c>grimoire_identity</c> migration is applied, or the gate stays pending;</item>
/// <item>the marker records the current manifest version, or web refuses;</item>
/// <item>the adopted shape matches the manifest exactly, or web refuses;</item>
/// <item>both active credentials exist, or the gate stays pending;</item>
/// <item>the credential audit passes, or web refuses;</item>
/// <item>the JWKS OpenIddict would serve for those keys passes its audit, or web refuses.</item>
/// </list>
/// Once every check passes, the audited keys are published to the provider, before the
/// gate opens and so before the provider's options are first built.
/// </summary>
internal sealed class AccountsReadinessCheck(
    IDbContextFactory<AccountsDbContext> contexts,
    IDataProtectionProvider dataProtection,
    ProviderCredentialStore providerCredentials) : ITargetReadinessCheck
{
    public const string IdentityMigrationsPendingReason = "target_identity_migrations_pending";
    public const string CredentialsMissingReason = "target_credentials_missing";

    private const string HistorySql =
        $"SELECT \"MigrationId\" FROM {AccountsDbContext.SchemaName}.\"{AccountsDbContext.MigrationsHistoryTableName}\"";

    private const string CredentialsSql = $"""
        SELECT purpose, key_id, algorithm, protected_material, public_material, status
        FROM {AccountsDbContext.SchemaName}.{AccountsDbContext.CredentialsTable}
        """;

    public int Order => 100;

    public async Task<TargetReadinessCheckResult> CheckAsync(
        TargetReadinessCheckContext context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        var reader = new ReadOnlyStatementExecutor(context.Connection, context.Transaction);

        if (!await IdentityMigrationsAppliedAsync(reader, cancellationToken))
        {
            return TargetReadinessCheckResult.Pending(IdentityMigrationsPendingReason);
        }

        if (context.Marker.ManifestVersion != LegacyIdentityShape.ManifestVersion)
        {
            return TargetReadinessCheckResult.Refused(
                TargetDatabaseRefusalReasons.MarkerVersionUnsupported,
                "marker");
        }

        var shape = await LegacyIdentityShape.CompareAsync(reader, cancellationToken);
        if (!shape.Matches)
        {
            return TargetReadinessCheckResult.Refused(
                TargetDatabaseRefusalReasons.IdentityShapeMismatch,
                shape.MismatchedObjectClass ?? "unknown");
        }

        var credentials = await reader.QueryAsync(
            CredentialsSql,
            null,
            static row => new TargetCredential
            {
                Purpose = row.GetString(0),
                KeyId = row.GetString(1),
                Algorithm = row.GetString(2),
                ProtectedMaterial = row.GetString(3),
                PublicMaterial = row.IsDBNull(4) ? null : row.GetString(4),
                Status = row.GetString(5)
            },
            cancellationToken);

        var active = credentials.Where(static credential => credential.Status == TargetCredential.ActiveStatus).ToArray();
        if (!active.Any(static credential => credential.Purpose == TargetCredential.SigningPurpose) ||
            !active.Any(static credential => credential.Purpose == TargetCredential.EncryptionPurpose))
        {
            return TargetReadinessCheckResult.Pending(CredentialsMissingReason);
        }

        // The audit's fixed failure token (for example signing_unprotect) is the object
        // class, so the refusal says which check failed without naming any key material.
        var protector = CredentialMaterial.CreateProtector(dataProtection);
        var failure = CredentialMaterial.Audit(protector, credentials);
        if (failure is not null)
        {
            return TargetReadinessCheckResult.Refused(TargetDatabaseRefusalReasons.CredentialAuditFailed, failure);
        }

        // The JWKS checks run OpenIddict's own JWKS handler over the keys about to be
        // published: one RSA entry for the signing key identifier, nothing private or
        // symmetric.
        var keys = ProviderCredentialStore.Load(protector, credentials);
        var jwksFailure = await ProviderJsonWebKeyAudit.AuditAsync(
            keys,
            active.Single(static credential => credential.Purpose == TargetCredential.SigningPurpose).KeyId,
            active.Single(static credential => credential.Purpose == TargetCredential.EncryptionPurpose).KeyId);
        if (jwksFailure is not null)
        {
            return TargetReadinessCheckResult.Refused(TargetDatabaseRefusalReasons.CredentialAuditFailed, jwksFailure);
        }

        providerCredentials.Publish(keys);
        return TargetReadinessCheckResult.Open;
    }

    private async Task<bool> IdentityMigrationsAppliedAsync(
        ReadOnlyStatementExecutor reader,
        CancellationToken cancellationToken)
    {
        await using var accounts = await contexts.CreateDbContextAsync(cancellationToken);
        var known = accounts.Database.GetMigrations().ToHashSet(StringComparer.Ordinal);
        var applied = await reader.QueryAsync(HistorySql, null, static row => row.GetString(0), cancellationToken);
        known.ExceptWith(applied);
        return known.Count == 0;
    }
}
