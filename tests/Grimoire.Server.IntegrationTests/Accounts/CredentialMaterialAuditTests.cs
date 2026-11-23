using System.Security.Cryptography;
using Grimoire.Server.Features.Accounts.Internal.Credentials;
using Grimoire.Server.Features.Accounts.Internal.Persistence;
using Microsoft.AspNetCore.DataProtection;

namespace Grimoire.Server.IntegrationTests.Accounts;

/// <summary>
/// Each credential audit check, against generated material. The audit returns a fixed
/// failure token and never key material.
/// </summary>
public sealed class CredentialMaterialAuditTests
{
    private readonly IDataProtector _protector =
        CredentialMaterial.CreateProtector(new EphemeralDataProtectionProvider());

    [Fact]
    public void GeneratedCredentialsPassTheAudit()
    {
        var signing = CredentialMaterial.CreateSigning(_protector, DateTimeOffset.UtcNow);
        var encryption = CredentialMaterial.CreateEncryption(_protector, DateTimeOffset.UtcNow);

        Assert.Null(CredentialMaterial.Audit(_protector, [signing, encryption]));
        Assert.Equal(ProviderCredential.SigningAlgorithm, signing.Algorithm);
        Assert.Equal(ProviderCredential.EncryptionAlgorithm, encryption.Algorithm);
        Assert.NotEqual(signing.KeyId, encryption.KeyId);
        Assert.Null(encryption.PublicMaterial);

        using var rsa = RSA.Create();
        rsa.ImportSubjectPublicKeyInfo(Convert.FromBase64String(signing.PublicMaterial!), out _);
        Assert.Equal(CredentialMaterial.SigningKeySizeBits, rsa.KeySize);
        Assert.Equal(new byte[] { 0x01, 0x00, 0x01 }, rsa.ExportParameters(false).Exponent);
    }

    [Fact]
    public void DuplicateKeyIdentifiersFail()
    {
        var signing = CredentialMaterial.CreateSigning(_protector, DateTimeOffset.UtcNow);
        var encryption = CredentialMaterial.CreateEncryption(_protector, DateTimeOffset.UtcNow);
        encryption.KeyId = signing.KeyId;

        Assert.Equal("duplicate_key_id", CredentialMaterial.Audit(_protector, [signing, encryption]));
    }

    [Fact]
    public void SigningChecksFailWithTheirOwnTokens()
    {
        Assert.Equal("signing_metadata", AuditSigning(static credential => credential.Algorithm = "RS256"));
        Assert.Equal("signing_metadata", AuditSigning(static credential => credential.PublicMaterial = null));

        // Protected under another purpose, so it never decrypts here.
        var otherPurpose = new EphemeralDataProtectionProvider().CreateProtector("other");
        Assert.Equal("signing_unprotect", AuditSigning(credential =>
            credential.ProtectedMaterial = CredentialMaterial.CreateSigning(otherPurpose, DateTimeOffset.UtcNow).ProtectedMaterial));

        Assert.Equal("signing_format", AuditSigning(credential =>
            credential.ProtectedMaterial = Convert.ToBase64String(_protector.Protect([1, 2, 3]))));

        using var small = RSA.Create(1024);
        Assert.Equal("signing_key_size", AuditSigning(credential =>
        {
            credential.ProtectedMaterial = Convert.ToBase64String(_protector.Protect(small.ExportPkcs8PrivateKey()));
            credential.PublicMaterial = Convert.ToBase64String(small.ExportSubjectPublicKeyInfo());
        }));

        var other = CredentialMaterial.CreateSigning(_protector, DateTimeOffset.UtcNow);
        Assert.Equal("signing_public_mismatch", AuditSigning(credential =>
            credential.PublicMaterial = other.PublicMaterial));
    }

    [Fact]
    public void EncryptionChecksFailWithTheirOwnTokens()
    {
        Assert.Equal("encryption_metadata", AuditEncryption(static credential => credential.Algorithm = "A128"));
        Assert.Equal("encryption_metadata", AuditEncryption(static credential => credential.PublicMaterial = "AAAA"));
        Assert.Equal("encryption_unprotect", AuditEncryption(static credential => credential.ProtectedMaterial = "not base64"));
        Assert.Equal("encryption_key_size", AuditEncryption(credential =>
            credential.ProtectedMaterial = Convert.ToBase64String(_protector.Protect(new byte[16]))));
    }

    [Fact]
    public void RetiredCredentialsAreNotAuditedButUnknownPurposesFail()
    {
        var retired = CredentialMaterial.CreateSigning(_protector, DateTimeOffset.UtcNow);
        retired.Status = ProviderCredential.RetiredStatus;
        retired.ProtectedMaterial = "not base64";
        Assert.Null(CredentialMaterial.Audit(_protector, [retired]));

        var unknown = CredentialMaterial.CreateEncryption(_protector, DateTimeOffset.UtcNow);
        unknown.Purpose = "other";
        Assert.Equal("unknown_purpose", CredentialMaterial.Audit(_protector, [unknown]));
    }

    private string? AuditSigning(Action<ProviderCredential> tamper)
    {
        var signing = CredentialMaterial.CreateSigning(_protector, DateTimeOffset.UtcNow);
        tamper(signing);
        return CredentialMaterial.Audit(_protector, [signing]);
    }

    private string? AuditEncryption(Action<ProviderCredential> tamper)
    {
        var encryption = CredentialMaterial.CreateEncryption(_protector, DateTimeOffset.UtcNow);
        tamper(encryption);
        return CredentialMaterial.Audit(_protector, [encryption]);
    }
}
