using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Grimoire.Server.Features.Accounts.Internal.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace Grimoire.Server.Features.Accounts.Internal.Access;

/// <summary>The outcome of one password check: whether it verified, and the V3 hash to store when it did and a rehash is due.</summary>
internal readonly record struct PasswordCheck(bool Verified, string? Rehash)
{
    public static PasswordCheck Failed { get; } = new(false, null);
}

/// <summary>
/// The composite password verifier (design Decision 7):
/// <list type="bullet">
/// <item>a well-formed <c>$2a$</c>, <c>$2b$</c>, or <c>$2y$</c> hash with a cost from 4 to
/// <see cref="MaxBcryptCost"/> goes to the verify-only bcrypt library, and a success asks
/// for a V3 rehash;</item>
/// <item>a well-formed ASP.NET Core <see cref="PasswordHasher{TUser}"/> V3 value goes to the
/// hasher, and <see cref="PasswordVerificationResult.SuccessRehashNeeded"/> asks for a rehash;</item>
/// <item>an unknown email, a null hash, a bcrypt cost above the cap (which would let a
/// stored value buy unbounded work), the hasher's V2 format (which the target never
/// writes and no adopted row holds), and any malformed or unknown-format hash each run
/// exactly one dummy V3 verification at the framework iteration count, then fail.</item>
/// </list>
/// The bcrypt and V3 paths do not take the same time; that gap closes as users sign in
/// and are rehashed, an accepted local-only limitation.
/// </summary>
internal sealed partial class AccountPasswordVerifier
{
    /// <summary>The highest bcrypt cost verified: above Phoenix's 12, below a request-stalling cost.</summary>
    public const int MaxBcryptCost = 14;

    private static readonly AccountUser DummyUser = new();

    private readonly IPasswordHasher<AccountUser> _hasher;
    private readonly string _dummyHash;

    public AccountPasswordVerifier(IPasswordHasher<AccountUser> hasher)
    {
        ArgumentNullException.ThrowIfNull(hasher);

        _hasher = hasher;
        _dummyHash = hasher.HashPassword(DummyUser, Convert.ToHexString(RandomNumberGenerator.GetBytes(32)));
    }

    /// <param name="user">The user the email resolved to, or <c>null</c> for an unknown email.</param>
    public PasswordCheck Verify(AccountUser? user, string password)
    {
        ArgumentNullException.ThrowIfNull(password);

        var stored = user?.HashedPassword;
        switch (Classify(stored))
        {
            case StoredHashKind.Bcrypt:
                bool verified;
                try
                {
                    verified = BCrypt.Net.BCrypt.Verify(password, stored);
                }
                catch (Exception exception) when (exception is BCrypt.Net.SaltParseException or ArgumentException)
                {
                    return Dummy(password);
                }

                return verified ? new PasswordCheck(true, Hash(user!, password)) : PasswordCheck.Failed;

            case StoredHashKind.AspNetCore:
                return _hasher.VerifyHashedPassword(user!, stored!, password) switch
                {
                    PasswordVerificationResult.Success => new PasswordCheck(true, null),
                    PasswordVerificationResult.SuccessRehashNeeded => new PasswordCheck(true, Hash(user!, password)),
                    _ => PasswordCheck.Failed
                };

            default:
                return Dummy(password);
        }
    }

    /// <summary>A fresh V3 hash, the only format the target writes.</summary>
    public string Hash(AccountUser user, string password)
    {
        return _hasher.HashPassword(user, password);
    }

    internal static StoredHashKind Classify(string? stored)
    {
        if (string.IsNullOrEmpty(stored))
        {
            return StoredHashKind.Unusable;
        }

        if (stored.StartsWith('$'))
        {
            return Bcrypt().IsMatch(stored) ? StoredHashKind.Bcrypt : StoredHashKind.Unusable;
        }

        // The hasher's V3 marker is 0x01. Its V2 format (0x00, single-iteration-count
        // PBKDF2-SHA1) is not accepted, and anything else would throw or fail inside it.
        var buffer = new byte[(stored.Length * 3 / 4) + 3];
        if (!Convert.TryFromBase64String(stored, buffer, out var length) || length == 0)
        {
            return StoredHashKind.Unusable;
        }

        return buffer[0] == 0x01 && length >= 13 ? StoredHashKind.AspNetCore : StoredHashKind.Unusable;
    }

    private PasswordCheck Dummy(string password)
    {
        _ = _hasher.VerifyHashedPassword(DummyUser, _dummyHash, password);
        return PasswordCheck.Failed;
    }

    // $2a$, $2b$, or $2y$, a two-digit cost from 04 to 14 (MaxBcryptCost), then 22 salt
    // and 31 hash characters of the bcrypt alphabet.
    [GeneratedRegex(@"^\$2[aby]\$(0[4-9]|1[0-4])\$[./A-Za-z0-9]{53}$", RegexOptions.CultureInvariant)]
    private static partial Regex Bcrypt();
}

internal enum StoredHashKind
{
    Unusable,
    Bcrypt,
    AspNetCore
}

/// <summary>The baseline password replacement rules: 12 to 72 characters and at most 72 UTF-8 bytes.</summary>
internal static class AccountPasswordRules
{
    public const int MinLength = 12;
    public const int MaxLength = 72;
    public const int MaxBytes = 72;

    public const string RequiredMessage = "can't be blank";
    public const string TooShortMessage = "should be at least 12 character(s)";
    public const string TooLongMessage = "should be at most 72 character(s)";
    public const string TooManyBytesMessage = "should be at most 72 byte(s)";
    public const string ConfirmationMessage = "does not match password";

    /// <summary>
    /// The field error that refuses <paramref name="password"/>, or <c>null</c>. Length is
    /// counted in text elements, as Ecto counts graphemes.
    /// </summary>
    public static string? Validate(string? password)
    {
        if (string.IsNullOrEmpty(password))
        {
            return RequiredMessage;
        }

        var length = new StringInfo(password).LengthInTextElements;
        if (length < MinLength)
        {
            return TooShortMessage;
        }

        if (length > MaxLength)
        {
            return TooLongMessage;
        }

        return Encoding.UTF8.GetByteCount(password) > MaxBytes ? TooManyBytesMessage : null;
    }
}

/// <summary>
/// The password sign-in failure controls (design Decision 17). The per-client-IP rate
/// limit runs first, in the rate-limiting middleware. Then, counting failed
/// verifications within <see cref="AccountRateLimitOptions.PasswordFailureWindow"/>:
/// <list type="bullet">
/// <item>a (client IP, normalized email) pair is refused with <c>429</c> once it reaches
/// <see cref="AccountRateLimitOptions.PasswordFailuresPerClientAndEmail"/>. Each attempt
/// reserves its slot in the same atomic step as that check, before verifying, so a
/// concurrent burst cannot pass the refusal; a success, or an attempt that verified
/// nothing, releases the slot, and a failed verification keeps it;</item>
/// <item>one email, from every address together, gets a progressive delay before
/// verification once it reaches <see cref="AccountRateLimitOptions.PasswordDelayAfterFailures"/>:
/// the base delay, doubling per further failure, up to the cap. It is never a refusal,
/// so the owner's correct password still signs in from another address.</item>
/// </list>
/// Emails and addresses are keyed by a keyed digest under a per-process random key, so
/// no table holds them, and known and unknown emails are counted alike.
/// </summary>
internal sealed class PasswordFailureLimits(IOptionsMonitor<AccountsOptions> options, TimeProvider time) : IDisposable
{
    private readonly SlidingWindows<string> _failures = new(StringComparer.Ordinal);
    private readonly HMACSHA256 _keyed = new(RandomNumberGenerator.GetBytes(32));
    private readonly Lock _keyedLock = new();

    /// <summary>
    /// Reserves a slot for one attempt by <paramref name="clientAddress"/> for
    /// <paramref name="normalizedEmail"/>, or returns how long until the pair may try again.
    /// </summary>
    public (PasswordAttempt? Attempt, TimeSpan RetryAfter) Begin(string clientAddress, string normalizedEmail)
    {
        var limits = options.CurrentValue.RateLimits;
        var now = time.GetUtcNow();
        var pair = PairKey(clientAddress, normalizedEmail);
        var refused = _failures.TryAdd(pair, limits.PasswordFailuresPerClientAndEmail, limits.PasswordFailureWindow, now);

        return refused is { } retryAfter
            ? (null, retryAfter)
            : (new PasswordAttempt(this, pair, EmailKey(normalizedEmail), now), TimeSpan.Zero);
    }

    /// <summary>The wait before verifying a password for <paramref name="normalizedEmail"/>.</summary>
    public TimeSpan DelayFor(string normalizedEmail)
    {
        var limits = options.CurrentValue.RateLimits;
        var count = _failures.Count(EmailKey(normalizedEmail), limits.PasswordFailureWindow, time.GetUtcNow());

        return Delay(count, limits);
    }

    public void Dispose() => _keyed.Dispose();

    /// <summary>The delay after <paramref name="failures"/> recent failures for one email.</summary>
    internal static TimeSpan Delay(int failures, AccountRateLimitOptions limits)
    {
        if (failures < limits.PasswordDelayAfterFailures)
        {
            return TimeSpan.Zero;
        }

        var doublings = Math.Min(failures - limits.PasswordDelayAfterFailures, 30);
        var delay = limits.PasswordDelayBase * Math.Pow(2, doublings);
        return delay < limits.PasswordDelayCap ? delay : limits.PasswordDelayCap;
    }

    internal void RecordEmailFailure(string emailKey)
    {
        _failures.Add(emailKey, options.CurrentValue.RateLimits.PasswordFailureWindow, time.GetUtcNow());
    }

    internal void Release(string pairKey, DateTimeOffset reserved)
    {
        _failures.Remove(pairKey, reserved);
    }

    private string PairKey(string clientAddress, string normalizedEmail) => Key($"pair\n{clientAddress}\n{normalizedEmail}");

    private string EmailKey(string normalizedEmail) => Key($"email\n{normalizedEmail}");

    private string Key(string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        lock (_keyedLock)
        {
            return Convert.ToHexString(_keyed.ComputeHash(bytes));
        }
    }
}

/// <summary>
/// One reserved password attempt. <see cref="Failed"/> keeps the pair's slot as a
/// failure and counts one toward the email's delay; disposing it without that releases
/// the slot. Only the first of the two takes effect.
/// </summary>
internal sealed class PasswordAttempt : IDisposable
{
    private readonly PasswordFailureLimits _limits;
    private readonly string _pairKey;
    private readonly string _emailKey;
    private readonly DateTimeOffset _reserved;
    private int _settled;

    internal PasswordAttempt(PasswordFailureLimits limits, string pairKey, string emailKey, DateTimeOffset reserved)
    {
        _limits = limits;
        _pairKey = pairKey;
        _emailKey = emailKey;
        _reserved = reserved;
    }

    public void Failed()
    {
        if (Interlocked.Exchange(ref _settled, 1) == 0)
        {
            _limits.RecordEmailFailure(_emailKey);
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _settled, 1) == 0)
        {
            _limits.Release(_pairKey, _reserved);
        }
    }
}

/// <summary>
/// The per-user limit on email-change requests: at most
/// <see cref="AccountRateLimitOptions.EmailChangeRequestsPerUser"/> per
/// <see cref="AccountRateLimitOptions.EmailChangeRequestWindow"/>. Every request that
/// reaches the service counts, accepted or refused, so the "has already been taken"
/// answer cannot be probed past the limit and requests cannot mint links or mail
/// without bound. A request the limit refuses adds nothing.
/// </summary>
internal sealed class EmailChangeRequestLimits(IOptionsMonitor<AccountsOptions> options, TimeProvider time)
{
    private readonly SlidingWindows<Guid> _requests = new();

    /// <returns><c>null</c> when the request may proceed, otherwise how long until the user may try again.</returns>
    public TimeSpan? TryAcquire(Guid userId)
    {
        var limits = options.CurrentValue.RateLimits;
        return _requests.TryAdd(userId, limits.EmailChangeRequestsPerUser, limits.EmailChangeRequestWindow, time.GetUtcNow());
    }
}
