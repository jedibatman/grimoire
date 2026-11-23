using System.Buffers.Text;
using System.Security.Cryptography;
using Grimoire.Server.Features.Accounts.Internal.Persistence;
using Microsoft.AspNetCore.DataProtection;

namespace Grimoire.Server.Features.Accounts.Internal.Credentials;

/// <summary>
/// Generates and audits the OpenIddict credentials (design Decision 10): one RSA-3,072
/// (e=65537) signing key used with RS512 and one AES-256 encryption key, each protected
/// with Data Protection under a fixed purpose.
/// </summary>
internal static class CredentialMaterial
{
    public const string ProtectionPurpose = "Grimoire.Accounts.Credentials.v1";
    public const int SigningKeySizeBits = 3072;
    public const int MinimumSigningKeySizeBits = 2048;
    public const int EncryptionKeySizeBytes = 32;

    private static readonly byte[] SelfTestPayload = "grimoire-credential-self-test"u8.ToArray();

    public static IDataProtector CreateProtector(IDataProtectionProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        return provider.CreateProtector(ProtectionPurpose);
    }

    public static ProviderCredential CreateSigning(IDataProtector protector, DateTimeOffset now)
    {
        using var rsa = RSA.Create(SigningKeySizeBits);
        var parameters = rsa.ExportParameters(includePrivateParameters: false);
        if (!parameters.Exponent.AsSpan().SequenceEqual(new byte[] { 0x01, 0x00, 0x01 }))
        {
            throw new CryptographicException("The platform RSA provider did not use exponent 65537.");
        }

        var privateKey = rsa.ExportPkcs8PrivateKey();
        try
        {
            return new ProviderCredential
            {
                Id = Guid.NewGuid(),
                Purpose = ProviderCredential.SigningPurpose,
                KeyId = NewKeyId(),
                Algorithm = ProviderCredential.SigningAlgorithm,
                ProtectedMaterial = Convert.ToBase64String(protector.Protect(privateKey)),
                PublicMaterial = Convert.ToBase64String(rsa.ExportSubjectPublicKeyInfo()),
                Status = ProviderCredential.ActiveStatus,
                CreatedAt = now
            };
        }
        finally
        {
            CryptographicOperations.ZeroMemory(privateKey);
        }
    }

    public static ProviderCredential CreateEncryption(IDataProtector protector, DateTimeOffset now)
    {
        var key = RandomNumberGenerator.GetBytes(EncryptionKeySizeBytes);
        try
        {
            return new ProviderCredential
            {
                Id = Guid.NewGuid(),
                Purpose = ProviderCredential.EncryptionPurpose,
                KeyId = NewKeyId(),
                Algorithm = ProviderCredential.EncryptionAlgorithm,
                ProtectedMaterial = Convert.ToBase64String(protector.Protect(key)),
                PublicMaterial = null,
                Status = ProviderCredential.ActiveStatus,
                CreatedAt = now
            };
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    /// <summary>
    /// The startup audit for one active credential set. It returns a fixed failure
    /// token, never key material, or <c>null</c> when every check passes: each key
    /// decrypts, the signing key is RSA of at least 2,048 bits whose public and private
    /// parts correspond, an RS512 sign/verify self-test passes, the encryption key is
    /// 256 bits, and key identifiers are unique. The JWKS checks (one JWKS entry per
    /// key identifier, and no private or symmetric member in JWKS) run next, in
    /// <c>ProviderJsonWebKeyAudit</c>, over the document OpenIddict builds.
    /// </summary>
    public static string? Audit(IDataProtector protector, IReadOnlyList<ProviderCredential> credentials)
    {
        ArgumentNullException.ThrowIfNull(protector);
        ArgumentNullException.ThrowIfNull(credentials);

        if (credentials.Select(static credential => credential.KeyId).Distinct(StringComparer.Ordinal).Count()
            != credentials.Count)
        {
            return "duplicate_key_id";
        }

        foreach (var credential in credentials)
        {
            if (credential.Status != ProviderCredential.ActiveStatus)
            {
                continue;
            }

            var failure = credential.Purpose switch
            {
                ProviderCredential.SigningPurpose => AuditSigning(protector, credential),
                ProviderCredential.EncryptionPurpose => AuditEncryption(protector, credential),
                _ => "unknown_purpose"
            };
            if (failure is not null)
            {
                return failure;
            }
        }

        return null;
    }

    private static string? AuditSigning(IDataProtector protector, ProviderCredential credential)
    {
        if (credential.Algorithm != ProviderCredential.SigningAlgorithm || credential.PublicMaterial is null)
        {
            return "signing_metadata";
        }

        if (!TryUnprotect(protector, credential.ProtectedMaterial, out var privateKey))
        {
            return "signing_unprotect";
        }

        try
        {
            using var rsa = RSA.Create();
            using var publicRsa = RSA.Create();
            try
            {
                rsa.ImportPkcs8PrivateKey(privateKey, out _);
                publicRsa.ImportSubjectPublicKeyInfo(Convert.FromBase64String(credential.PublicMaterial), out _);
            }
            catch (Exception exception) when (exception is CryptographicException or FormatException)
            {
                return "signing_format";
            }

            if (rsa.KeySize < MinimumSigningKeySizeBits)
            {
                return "signing_key_size";
            }

            if (!rsa.ExportSubjectPublicKeyInfo().AsSpan().SequenceEqual(publicRsa.ExportSubjectPublicKeyInfo()))
            {
                return "signing_public_mismatch";
            }

            var signature = rsa.SignData(SelfTestPayload, HashAlgorithmName.SHA512, RSASignaturePadding.Pkcs1);
            return publicRsa.VerifyData(SelfTestPayload, signature, HashAlgorithmName.SHA512, RSASignaturePadding.Pkcs1)
                ? null
                : "signing_self_test";
        }
        finally
        {
            CryptographicOperations.ZeroMemory(privateKey);
        }
    }

    private static string? AuditEncryption(IDataProtector protector, ProviderCredential credential)
    {
        if (credential.Algorithm != ProviderCredential.EncryptionAlgorithm || credential.PublicMaterial is not null)
        {
            return "encryption_metadata";
        }

        if (!TryUnprotect(protector, credential.ProtectedMaterial, out var key))
        {
            return "encryption_unprotect";
        }

        try
        {
            return key.Length == EncryptionKeySizeBytes ? null : "encryption_key_size";
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    private static bool TryUnprotect(IDataProtector protector, string protectedMaterial, out byte[] material)
    {
        try
        {
            material = protector.Unprotect(Convert.FromBase64String(protectedMaterial));
            return true;
        }
        catch (Exception exception) when (exception is CryptographicException or FormatException)
        {
            material = [];
            return false;
        }
    }

    private static string NewKeyId()
    {
        return Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(16));
    }
}
