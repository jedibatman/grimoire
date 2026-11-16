using Grimoire.Server.Features.Accounts.Internal.Credentials;
using Grimoire.Server.Features.Accounts.Internal.Provider;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;

namespace Grimoire.Server.IntegrationTests.Accounts.Provider;

/// <summary>
/// For hosts that hold the readiness gate open without a database: in production the
/// readiness check publishes the audited keys before the gate opens, so a host that fakes
/// an open gate must publish keys too, or the provider's options cannot be built when
/// OpenIddict sees its first request. The keys are freshly generated, as <c>migrate</c>
/// would, and audited before they are published.
/// </summary>
internal static class ProviderTestCredentials
{
    public static void Publish(IServiceCollection services, IDataProtectionProvider protection)
    {
        var protector = CredentialMaterial.CreateProtector(protection);
        var now = DateTimeOffset.UtcNow;
        var credentials = new[]
        {
            CredentialMaterial.CreateSigning(protector, now),
            CredentialMaterial.CreateEncryption(protector, now)
        };
        Assert.Null(CredentialMaterial.Audit(protector, credentials));

        var store = new ProviderCredentialStore();
        store.Publish(protector, credentials);
        services.AddSingleton(store);
    }
}
