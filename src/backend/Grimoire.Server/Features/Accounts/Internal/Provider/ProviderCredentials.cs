using System.Security.Cryptography;
using Grimoire.Server.Features.Accounts.Internal.Persistence;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using OpenIddict.Server;

namespace Grimoire.Server.Features.Accounts.Internal.Provider;

/// <summary>The audited database keys the provider signs and encrypts with.</summary>
internal sealed record ProviderKeys(RsaSecurityKey Signing, SymmetricSecurityKey Encryption);

/// <summary>
/// The audited credentials, published once by the readiness check after the credential
/// audit passes and before the gate opens (design Decision 10). The provider reads them
/// only through <see cref="ProviderCredentialOptions"/>, so it never generates a key and
/// never uses a development, ephemeral, or certificate key.
/// </summary>
internal sealed class ProviderCredentialStore
{
    private ProviderKeys? _current;

    public ProviderKeys? Current => Volatile.Read(ref _current);

    /// <summary>
    /// Decrypts the active signing and encryption credentials and publishes them. Call it
    /// only with credentials that passed <c>CredentialMaterial.Audit</c>.
    /// </summary>
    public void Publish(IDataProtector protector, IReadOnlyList<ProviderCredential> credentials)
    {
        Publish(Load(protector, credentials));
    }

    public void Publish(ProviderKeys keys)
    {
        ArgumentNullException.ThrowIfNull(keys);
        Volatile.Write(ref _current, keys);
    }

    /// <summary>
    /// Decrypts the active signing and encryption credentials into keys carrying their
    /// stored key identifiers. Call it only with credentials that passed
    /// <c>CredentialMaterial.Audit</c>.
    /// </summary>
    public static ProviderKeys Load(IDataProtector protector, IReadOnlyList<ProviderCredential> credentials)
    {
        ArgumentNullException.ThrowIfNull(protector);
        ArgumentNullException.ThrowIfNull(credentials);

        var active = credentials.Where(static credential => credential.Status == ProviderCredential.ActiveStatus).ToArray();
        var signing = active.Single(static credential => credential.Purpose == ProviderCredential.SigningPurpose);
        var encryption = active.Single(static credential => credential.Purpose == ProviderCredential.EncryptionPurpose);

        var privateKey = protector.Unprotect(Convert.FromBase64String(signing.ProtectedMaterial));
        var rsa = RSA.Create();
        try
        {
            rsa.ImportPkcs8PrivateKey(privateKey, out _);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(privateKey);
        }

        var symmetric = protector.Unprotect(Convert.FromBase64String(encryption.ProtectedMaterial));
        return new ProviderKeys(
            new RsaSecurityKey(rsa) { KeyId = signing.KeyId },
            new SymmetricSecurityKey(symmetric) { KeyId = encryption.KeyId });
    }
}

/// <summary>
/// Adds the published keys to the server options: RS512 signing and AES-256 key wrap
/// with AES-256-CBC-HMAC-SHA-512 content encryption for codes and refresh tokens. The
/// options are first built when the first request reaches OpenIddict, which happens only
/// after the gate opens; a missing key here is a gate defect, so it throws.
/// </summary>
internal sealed class ProviderCredentialOptions(ProviderCredentialStore store) : IConfigureOptions<OpenIddictServerOptions>
{
    public void Configure(OpenIddictServerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var keys = store.Current
            ?? throw new InvalidOperationException("The provider credentials are not published; the readiness gate has not opened.");

        options.SigningCredentials.Add(new SigningCredentials(keys.Signing, SecurityAlgorithms.RsaSha512));
        options.EncryptionCredentials.Add(new EncryptingCredentials(
            keys.Encryption,
            SecurityAlgorithms.Aes256KW,
            SecurityAlgorithms.Aes256CbcHmacSha512));
    }
}
