using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.IdentityModel.Tokens;
using OpenIddict.Server;
using static OpenIddict.Server.OpenIddictServerEvents;

namespace Grimoire.Server.Features.Accounts.Internal.Provider;

/// <summary>
/// The JWKS part of the startup credential audit (design Decision 10). It runs
/// OpenIddict's own JWKS handler over the keys about to be published, so it checks the
/// document the provider will actually serve: exactly one RSA entry per active signing
/// key identifier, no entry for the encryption key, and no private or symmetric member.
/// It returns a fixed failure token, never key material, or <c>null</c> when it passes.
/// </summary>
internal static class ProviderJsonWebKeyAudit
{
    public static async ValueTask<string?> AuditAsync(ProviderKeys keys, string signingKeyId, string encryptionKeyId)
    {
        ArgumentNullException.ThrowIfNull(keys);

        var options = new OpenIddictServerOptions();
        options.SigningCredentials.Add(new SigningCredentials(keys.Signing, SecurityAlgorithms.RsaSha512));
        options.EncryptionCredentials.Add(new EncryptingCredentials(
            keys.Encryption,
            SecurityAlgorithms.Aes256KW,
            SecurityAlgorithms.Aes256CbcHmacSha512));
        var transaction = new OpenIddictServerTransaction
        {
            Options = options,
            Logger = NullLogger.Instance,
            EndpointType = OpenIddictServerEndpointType.JsonWebKeySet
        };
        var context = new HandleJsonWebKeySetRequestContext(transaction);
        await new OpenIddictServerHandlers.Discovery.AttachSigningKeys().HandleAsync(context);

        return Inspect(context.Keys, signingKeyId, encryptionKeyId);
    }

    internal static string? Inspect(IReadOnlyList<JsonWebKey> keys, string signingKeyId, string encryptionKeyId)
    {
        ArgumentNullException.ThrowIfNull(keys);

        if (keys.Any(static key =>
                !string.IsNullOrEmpty(key.D) || !string.IsNullOrEmpty(key.P) || !string.IsNullOrEmpty(key.Q) ||
                !string.IsNullOrEmpty(key.DP) || !string.IsNullOrEmpty(key.DQ) || !string.IsNullOrEmpty(key.QI)))
        {
            return "jwks_private_member";
        }

        if (keys.Any(static key => !string.IsNullOrEmpty(key.K) || key.Kty != JsonWebAlgorithmsKeyTypes.RSA) ||
            keys.Any(key => string.Equals(key.Kid, encryptionKeyId, StringComparison.Ordinal)))
        {
            return "jwks_symmetric_member";
        }

        if (keys.Count != 1 ||
            keys.Count(key => string.Equals(key.Kid, signingKeyId, StringComparison.Ordinal)) != 1 ||
            string.IsNullOrEmpty(keys[0].N) || string.IsNullOrEmpty(keys[0].E))
        {
            return "jwks_key_id";
        }

        return null;
    }
}
