namespace Grimoire.Server.Features.Accounts.Internal.Persistence;

/// <summary>
/// A row of the adopted <c>public.users</c> table. <c>analytics_access</c> stays in the
/// table so clean and canonical databases match, but it is unmapped and relies on its
/// default. Timestamps are UTC with second precision.
/// </summary>
internal sealed class AccountUser
{
    public Guid Id { get; set; }

    public string Email { get; set; } = string.Empty;

    public string? HashedPassword { get; set; }

    public DateTime? ConfirmedAt { get; set; }

    public DateTime? LastLoginAt { get; set; }

    public bool IsAdmin { get; set; }

    public string ProductTier { get; set; } = "free";

    public string? PreferredLocale { get; set; }

    public DateTime InsertedAt { get; set; }

    public DateTime UpdatedAt { get; set; }
}

/// <summary>A row of the adopted <c>public.external_identities</c> table, every column mapped.</summary>
internal sealed class ExternalIdentity
{
    public Guid Id { get; set; }

    public string Provider { get; set; } = string.Empty;

    public string Issuer { get; set; } = string.Empty;

    public string Subject { get; set; } = string.Empty;

    public string? Email { get; set; }

    public bool EmailVerified { get; set; }

    /// <summary>The <c>jsonb</c> claims document as JSON text.</summary>
    public string Claims { get; set; } = "{}";

    public DateTime LastUsedAt { get; set; }

    public Guid UserId { get; set; }

    public DateTime InsertedAt { get; set; }

    public DateTime UpdatedAt { get; set; }
}

/// <summary>
/// A server-side browser session (design Decision 5). The cookie carries only a
/// protected opaque key; this row stores the key's SHA-256 digest.
/// </summary>
internal sealed class BrowserSession
{
    public Guid Id { get; set; }

    public byte[] KeyDigest { get; set; } = [];

    public Guid UserId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>The original authentication time, carried across reissues.</summary>
    public DateTimeOffset AuthenticatedAt { get; set; }

    public string AuthenticationMethod { get; set; } = string.Empty;

    public DateTimeOffset ExpiresAt { get; set; }

    public bool Remember { get; set; }

    /// <summary>Set once by the single request that wins the reissue.</summary>
    public DateTimeOffset? ReissuedAt { get; set; }

    /// <summary>
    /// The reissue lineage: a new row's own <see cref="Id"/>, copied to each replacement.
    /// Sign-in and logout delete every row of the presented lineage.
    /// </summary>
    public Guid LineageId { get; set; }
}

/// <summary>
/// A one-time token (design Decision 6), stored only as the SHA-256 digest of the
/// delivered value, bound to its user's email at issue.
/// </summary>
internal sealed class OneTimeToken
{
    public const int MaxPayloadBytes = 2048;

    public Guid Id { get; set; }

    public byte[] TokenDigest { get; set; } = [];

    public string Purpose { get; set; } = string.Empty;

    public Guid UserId { get; set; }

    public string BoundEmail { get; set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }

    public DateTimeOffset? ConsumedAt { get; set; }

    /// <summary>The bounded <c>jsonb</c> payload as JSON text, at most 2 KiB.</summary>
    public string? Payload { get; set; }
}

/// <summary>
/// An OpenIddict credential (design Decision 10). The private or symmetric material is
/// Data Protection–protected; only <c>migrate</c> writes rows.
/// </summary>
internal sealed class TargetCredential
{
    public const string SigningPurpose = "signing";
    public const string EncryptionPurpose = "encryption";
    public const string ActiveStatus = "active";
    public const string RetiredStatus = "retired";
    public const string SigningAlgorithm = "RS512";
    public const string EncryptionAlgorithm = "A256";

    public Guid Id { get; set; }

    public string Purpose { get; set; } = string.Empty;

    public string KeyId { get; set; } = string.Empty;

    public string Algorithm { get; set; } = string.Empty;

    /// <summary>The protected PKCS#8 private key or the protected AES key, base64.</summary>
    public string ProtectedMaterial { get; set; } = string.Empty;

    /// <summary>The signing key's SubjectPublicKeyInfo, base64; <c>null</c> for encryption.</summary>
    public string? PublicMaterial { get; set; }

    public string Status { get; set; } = ActiveStatus;

    public DateTimeOffset CreatedAt { get; set; }
}
