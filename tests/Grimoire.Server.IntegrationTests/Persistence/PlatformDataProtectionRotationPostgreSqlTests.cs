using System.Xml;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.Infrastructure.Persistence.TargetDatabase;
using Microsoft.Extensions.DependencyInjection;

namespace Grimoire.Server.IntegrationTests.Persistence;

/// <summary>
/// A key ring whose only key expires within Data Protection's regeneration window (about
/// 72 hours) refuses web: Data Protection tries to generate a successor, web cannot
/// write it before its gate opens, and the credential audit's unprotect fails. Rerunning
/// <c>migrate</c> must add the successor, so web passes the audit without writing a key.
/// </summary>
[Collection(PersistencePostgreSqlTestGroup.Name)]
public sealed class PlatformDataProtectionRotationPostgreSqlTests(PostgreSqlFixture fixture)
{
    [Theory]
    [InlineData(24)]
    [InlineData(60)]
    public async Task MigrateAddsASuccessorForAKeyInsideTheRegenerationWindow(int hoursLeft)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(LegacySchemaVariant.Absent, cancellationToken);
        await fixture.MigrateAsync(cancellationToken);
        Assert.Equal(1, await CountKeysAsync(cancellationToken));

        // Shorten the only key's life; the credentials stay protected by it.
        var expiration = XmlConvert.ToString(DateTimeOffset.UtcNow + TimeSpan.FromHours(hoursLeft));
        await fixture.ExecuteTargetAdminAsync(
            $"""
            UPDATE grimoire_platform.data_protection_keys
            SET xml = regexp_replace(
                xml,
                '<expirationDate>[^<]*</expirationDate>',
                '<expirationDate>{expiration}</expirationDate>');
            """,
            cancellationToken);

        var refused = await CheckWebReadinessAsync(cancellationToken);
        Assert.Equal(TargetReadinessState.Refused, refused.State);
        Assert.Equal(TargetDatabaseRefusalReasons.CredentialAuditFailed, refused.Reason);
        Assert.EndsWith("_unprotect", refused.Refusal!.ObjectClass, StringComparison.Ordinal);

        await fixture.MigrateAsync(cancellationToken);

        Assert.Equal(2, await CountKeysAsync(cancellationToken));
        Assert.Equal(TargetReadinessState.Open, (await CheckWebReadinessAsync(cancellationToken)).State);
        Assert.Equal(2, await CountKeysAsync(cancellationToken));
    }

    private Task<long> CountKeysAsync(CancellationToken cancellationToken) =>
        fixture.ScalarTargetAdminAsync<long>(
            "SELECT count(*) FROM grimoire_platform.data_protection_keys",
            cancellationToken);

    private async Task<TargetReadinessSnapshot> CheckWebReadinessAsync(CancellationToken cancellationToken)
    {
        await using var services = TargetServices.Create(TargetRuntimeMode.Web, fixture.TargetSettings());
        return await services
            .GetRequiredService<TargetReadinessMonitor>()
            .CheckNowAsync(cancellationToken);
    }
}
