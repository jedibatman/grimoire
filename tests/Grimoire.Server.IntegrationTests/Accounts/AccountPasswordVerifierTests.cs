using System.Collections.Concurrent;
using Grimoire.Server.Features.Accounts.Internal;
using Grimoire.Server.Features.Accounts.Internal.Access;
using Grimoire.Server.Features.Accounts.Internal.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace Grimoire.Server.IntegrationTests.Accounts;

/// <summary>
/// The verifier spy (design Decision 7): it wraps the real framework hasher and records
/// each V3 verification, telling a dummy verification (the verifier's own blank user)
/// apart from a real one.
/// </summary>
internal sealed class CountingPasswordHasher : IPasswordHasher<AccountUser>
{
    private readonly PasswordHasher<AccountUser> _inner = new();
    private readonly ConcurrentQueue<(Guid UserId, string Hash)> _verifications = new();

    public IReadOnlyList<(Guid UserId, string Hash)> Verifications => [.. _verifications];

    public int DummyVerifications => Verifications.Count(static call => call.UserId == Guid.Empty);

    public int RealVerifications => Verifications.Count(static call => call.UserId != Guid.Empty);

    public string HashPassword(AccountUser user, string password) => _inner.HashPassword(user, password);

    public PasswordVerificationResult VerifyHashedPassword(AccountUser user, string hashedPassword, string providedPassword)
    {
        _verifications.Enqueue((user.Id, hashedPassword));
        return _inner.VerifyHashedPassword(user, hashedPassword, providedPassword);
    }

    public void Reset() => _verifications.Clear();
}

/// <summary>The composite verifier, the replacement rules, and the failure controls, without a database.</summary>
public sealed class AccountPasswordVerifierTests
{
    private static readonly AccountUser Owner = new() { Id = Guid.NewGuid(), Email = "owner@example.test" };

    [Theory]
    [MemberData(nameof(PhoenixBcryptVectors.All), MemberType = typeof(PhoenixBcryptVectors))]
    public void BcryptVectorsVerifyAndRehashToV3AndWrongPasswordsFail(string hash, string prefix, int cost)
    {
        Assert.StartsWith(prefix + cost.ToString("00", System.Globalization.CultureInfo.InvariantCulture) + "$", hash, StringComparison.Ordinal);
        var hasher = new CountingPasswordHasher();
        var verifier = new AccountPasswordVerifier(hasher);
        var user = UserWith(hash);

        var verified = verifier.Verify(user, PhoenixBcryptVectors.Password);
        var wrong = verifier.Verify(user, PhoenixBcryptVectors.Password + "x");

        Assert.True(verified.Verified);
        Assert.NotNull(verified.Rehash);
        Assert.Equal(0x01, Convert.FromBase64String(verified.Rehash)[0]);
        Assert.Equal(
            PasswordVerificationResult.Success,
            new PasswordHasher<AccountUser>().VerifyHashedPassword(user, verified.Rehash, PhoenixBcryptVectors.Password));
        Assert.Equal(PasswordCheck.Failed, wrong);
        // bcrypt hashes never touch the V3 hasher, so no dummy verification runs.
        Assert.Empty(hasher.Verifications);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("$2b$12$RedactionSentinelTruncated")]
    [InlineData("$2x$12$.wzO0ekKQ/EWyu1fGoF1SucNGlQNKZrImQYCLsQVMgf1lmLBWZHPS")]
    [InlineData("$2b$03$.wzO0ekKQ/EWyu1fGoF1SucNGlQNKZrImQYCLsQVMgf1lmLBWZHPS")]
    [InlineData("$2b$15$.wzO0ekKQ/EWyu1fGoF1SucNGlQNKZrImQYCLsQVMgf1lmLBWZHPS")]
    [InlineData("$2a$31$.wzO0ekKQ/EWyu1fGoF1SucNGlQNKZrImQYCLsQVMgf1lmLBWZHPS")]
    [InlineData("$pbkdf2-sha512$160000$RedactionSentinelSalt$RedactionSentinelHashE")]
    [InlineData("not base64 at all!")]
    [InlineData("AgAAAAEAACcQAAAAEA==")]
    public void UnusableHashesRunExactlyOneDummyVerificationAndFail(string? stored)
    {
        var hasher = new CountingPasswordHasher();
        var verifier = new AccountPasswordVerifier(hasher);

        var result = verifier.Verify(UserWith(stored), PhoenixBcryptVectors.Password);

        Assert.Equal(PasswordCheck.Failed, result);
        Assert.Equal(1, hasher.DummyVerifications);
        Assert.Equal(0, hasher.RealVerifications);
    }

    [Fact]
    public void UnknownEmailRunsExactlyOneDummyVerification()
    {
        var hasher = new CountingPasswordHasher();
        var verifier = new AccountPasswordVerifier(hasher);

        Assert.Equal(PasswordCheck.Failed, verifier.Verify(null, "anything at all"));
        Assert.Equal(1, hasher.DummyVerifications);
        Assert.Single(hasher.Verifications);
    }

    [Fact]
    public void CurrentV3HashVerifiesWithoutRehashAndAWrongPasswordIsOneRealVerification()
    {
        var hasher = new CountingPasswordHasher();
        var verifier = new AccountPasswordVerifier(hasher);
        var user = UserWith(new PasswordHasher<AccountUser>().HashPassword(Owner, "current v3 password"));

        Assert.Equal(new PasswordCheck(true, null), verifier.Verify(user, "current v3 password"));
        Assert.Equal(PasswordCheck.Failed, verifier.Verify(user, "wrong v3 password"));
        Assert.Equal(2, hasher.RealVerifications);
        Assert.Equal(0, hasher.DummyVerifications);
    }

    [Fact]
    public void LowIterationV3HashVerifiesAndAsksForARehash()
    {
        var verifier = new AccountPasswordVerifier(new CountingPasswordHasher());
        var lowIterations = new PasswordHasher<AccountUser>(Options.Create(new PasswordHasherOptions
        {
            IterationCount = 1_000
        })).HashPassword(Owner, "older format password");

        var result = verifier.Verify(UserWith(lowIterations), "older format password");

        Assert.True(result.Verified);
        Assert.NotNull(result.Rehash);
        Assert.Equal(0x01, Convert.FromBase64String(result.Rehash)[0]);
    }

    [Fact]
    public void V2FrameworkHashIsUnusableAndRunsOneDummyVerification()
    {
        var hasher = new CountingPasswordHasher();
        var verifier = new AccountPasswordVerifier(hasher);
        var v2 = new PasswordHasher<AccountUser>(Options.Create(new PasswordHasherOptions
        {
            CompatibilityMode = PasswordHasherCompatibilityMode.IdentityV2
        })).HashPassword(Owner, "older format password");

        // The correct password still fails: the format is refused, not verified.
        Assert.Equal(PasswordCheck.Failed, verifier.Verify(UserWith(v2), "older format password"));
        Assert.Equal(StoredHashKind.Unusable, AccountPasswordVerifier.Classify(v2));
        Assert.Equal(1, hasher.DummyVerifications);
        Assert.Equal(0, hasher.RealVerifications);
    }

    [Theory]
    [InlineData(4, true)]
    [InlineData(12, true)]
    [InlineData(14, true)]
    [InlineData(15, false)]
    [InlineData(31, false)]
    public void BcryptCostsAboveTheCapAreUnusable(int cost, bool usable)
    {
        var stored = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"$2b${cost:00}$") +
                     PhoenixBcryptVectors.PhoenixCost12[7..];

        Assert.Equal(
            usable ? StoredHashKind.Bcrypt : StoredHashKind.Unusable,
            AccountPasswordVerifier.Classify(stored));
    }

    [Theory]
    [InlineData(null, AccountPasswordRules.RequiredMessage)]
    [InlineData("", AccountPasswordRules.RequiredMessage)]
    [InlineData("elevenchars", AccountPasswordRules.TooShortMessage)]
    [InlineData("twelve chars", null)]
    [InlineData("é123456789ab", null)]
    public void ReplacementRulesFollowTheBaseline(string? password, string? expected)
    {
        Assert.Equal(expected, AccountPasswordRules.Validate(password));
    }

    [Fact]
    public void ReplacementRulesCountCharactersAndBytes()
    {
        Assert.Null(AccountPasswordRules.Validate(new string('a', 72)));
        Assert.Equal(AccountPasswordRules.TooLongMessage, AccountPasswordRules.Validate(new string('a', 73)));
        // 36 two-byte characters are 72 bytes; one more character is 74 bytes and 37 characters.
        Assert.Null(AccountPasswordRules.Validate(new string('é', 36)));
        Assert.Equal(AccountPasswordRules.TooManyBytesMessage, AccountPasswordRules.Validate(new string('é', 37)));
        // 20 four-byte characters are within 72 characters but 80 bytes.
        Assert.Equal(
            AccountPasswordRules.TooManyBytesMessage,
            AccountPasswordRules.Validate(string.Concat(Enumerable.Repeat("😀", 20))));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(9, 0)]
    [InlineData(10, 250)]
    [InlineData(11, 500)]
    [InlineData(12, 1000)]
    [InlineData(13, 2000)]
    [InlineData(14, 4000)]
    [InlineData(40, 4000)]
    public void PerEmailDelayDoublesFromTheThresholdUpToTheCap(int failures, int milliseconds)
    {
        Assert.Equal(
            TimeSpan.FromMilliseconds(milliseconds),
            PasswordFailureLimits.Delay(failures, new AccountRateLimitOptions()));
    }

    [Fact]
    public void FailureLimitsRefuseOnlyThePairAndDelayOnlyTheEmail()
    {
        var time = new ManualTimeProvider(new DateTimeOffset(2026, 11, 16, 12, 0, 0, TimeSpan.Zero));
        using var limits = new PasswordFailureLimits(new FixedOptions(new AccountsOptions()), time);

        for (var failure = 0; failure < 5; failure++)
        {
            Fail(limits, "203.0.113.1", "owner@example.test");
            time.Advance(TimeSpan.FromSeconds(10));
        }

        var (refused, retryAfter) = limits.Begin("203.0.113.1", "owner@example.test");
        Assert.Null(refused);
        Assert.Equal(TimeSpan.FromMinutes(15) - TimeSpan.FromSeconds(50), retryAfter);
        Assert.Equal(TimeSpan.Zero, limits.DelayFor("owner@example.test"));
        using (var otherAddress = limits.Begin("203.0.113.2", "owner@example.test").Attempt)
        {
            Assert.NotNull(otherAddress);
        }

        using (var otherEmail = limits.Begin("203.0.113.1", "other@example.test").Attempt)
        {
            Assert.NotNull(otherEmail);
        }

        for (var failure = 0; failure < 5; failure++)
        {
            Fail(limits, "203.0.113.2", "owner@example.test");
        }

        Assert.Equal(TimeSpan.FromMilliseconds(250), limits.DelayFor("owner@example.test"));
        Assert.Equal(TimeSpan.Zero, limits.DelayFor("other@example.test"));

        // Failures leave the window: the pair is accepted again and the delay ends.
        time.Advance(TimeSpan.FromMinutes(15));
        using (var again = limits.Begin("203.0.113.1", "owner@example.test").Attempt)
        {
            Assert.NotNull(again);
        }

        Assert.Equal(TimeSpan.Zero, limits.DelayFor("owner@example.test"));
    }

    /// <summary>
    /// The check and the reservation are one step: a burst of concurrent attempts that
    /// all begin before any finishes gets exactly the configured number of slots.
    /// Released attempts (successes) give their slot back; failed ones keep it.
    /// </summary>
    [Fact]
    public void ConcurrentAttemptsCannotPassThePairRefusal()
    {
        var time = new ManualTimeProvider(new DateTimeOffset(2026, 11, 16, 12, 0, 0, TimeSpan.Zero));
        using var limits = new PasswordFailureLimits(new FixedOptions(new AccountsOptions()), time);

        var attempts = new System.Collections.Concurrent.ConcurrentBag<PasswordAttempt>();
        Parallel.For(0, 64, _ =>
        {
            if (limits.Begin("203.0.113.9", "burst@example.test").Attempt is { } attempt)
            {
                attempts.Add(attempt);
            }
        });

        Assert.Equal(5, attempts.Count);

        // One success releases its slot, so exactly one more attempt may begin.
        var released = attempts.First();
        released.Dispose();
        released.Failed();
        foreach (var attempt in attempts.Where(attempt => !ReferenceEquals(attempt, released)))
        {
            attempt.Failed();
            attempt.Dispose();
        }

        var next = limits.Begin("203.0.113.9", "burst@example.test").Attempt;
        Assert.NotNull(next);
        Assert.Null(limits.Begin("203.0.113.9", "burst@example.test").Attempt);
        next.Dispose();
    }

    /// <summary>
    /// Pruning and writing never lose an entry: a write that races a prune of its key
    /// either lands in the list that stays mapped or retries into a fresh one.
    /// </summary>
    [Fact]
    public void PruningNeverDropsAConcurrentWrite()
    {
        var windows = new SlidingWindows<int>();
        var start = new DateTimeOffset(2026, 11, 16, 12, 0, 0, TimeSpan.Zero);
        var window = TimeSpan.FromMinutes(15);

        for (var round = 0; round < 200; round++)
        {
            var now = start + TimeSpan.FromHours(round);
            // Every key holds only an expired entry, so a prune at now would drop it.
            for (var key = 0; key < 32; key++)
            {
                windows.Add(key, window, now - TimeSpan.FromHours(1));
            }

            Parallel.Invoke(
                () => windows.Prune(now - window),
                () => Parallel.For(0, 32, key => windows.Add(key, window, now)));

            for (var key = 0; key < 32; key++)
            {
                Assert.Equal(1, windows.Count(key, window, now));
            }
        }
    }

    /// <summary>
    /// The access-request mail cap shares the same windows: a send that races a prune of
    /// its email is never lost, so the cap still allows exactly the configured number of
    /// mails per window afterwards.
    /// </summary>
    [Fact]
    public void AccessMailCapPruningNeverDropsAConcurrentSend()
    {
        var time = new ManualTimeProvider(new DateTimeOffset(2026, 11, 16, 12, 0, 0, TimeSpan.Zero));
        var options = new AccountsOptions();
        using var cap = new AccessMailCap(new FixedOptions(options), time);
        var emails = Enumerable.Range(0, 32).Select(static index => $"cap{index}@example.test").ToArray();

        for (var round = 0; round < 200; round++)
        {
            // Every email's earlier sends are now expired, so a prune would drop it.
            time.Advance(TimeSpan.FromHours(1));
            var now = time.GetUtcNow();
            var acquired = new bool[emails.Length];
            Parallel.Invoke(
                () => cap.Prune(now - options.RateLimits.AccessRequestMailWindow),
                () => Parallel.For(0, emails.Length, index => acquired[index] = cap.TryAcquire(emails[index])));

            Assert.All(acquired, Assert.True);
            foreach (var email in emails)
            {
                Assert.True(cap.TryAcquire(email));
                Assert.True(cap.TryAcquire(email));
                Assert.False(cap.TryAcquire(email));
            }
        }
    }

    [Fact]
    public void EmailChangeRequestsAreLimitedPerUserWithinTheWindow()
    {
        var time = new ManualTimeProvider(new DateTimeOffset(2026, 11, 16, 12, 0, 0, TimeSpan.Zero));
        var limits = new EmailChangeRequestLimits(new FixedOptions(new AccountsOptions()), time);
        var user = Guid.NewGuid();

        for (var request = 0; request < 3; request++)
        {
            Assert.Null(limits.TryAcquire(user));
            time.Advance(TimeSpan.FromMinutes(1));
        }

        Assert.Equal(TimeSpan.FromMinutes(12), limits.TryAcquire(user));
        Assert.Null(limits.TryAcquire(Guid.NewGuid()));

        // A refused request adds nothing: the first one leaving the window frees a slot.
        time.Advance(TimeSpan.FromMinutes(12));
        Assert.Null(limits.TryAcquire(user));
        Assert.NotNull(limits.TryAcquire(user));
    }

    private static void Fail(PasswordFailureLimits limits, string client, string email)
    {
        using var attempt = limits.Begin(client, email).Attempt;
        Assert.NotNull(attempt);
        attempt.Failed();
    }

    private static AccountUser UserWith(string? hash)
    {
        return new AccountUser { Id = Owner.Id, Email = Owner.Email, HashedPassword = hash };
    }

    private sealed class ManualTimeProvider(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }

    private sealed class FixedOptions(AccountsOptions value) : IOptionsMonitor<AccountsOptions>
    {
        public AccountsOptions CurrentValue => value;

        public AccountsOptions Get(string? name) => value;

        public IDisposable? OnChange(Action<AccountsOptions, string?> listener) => null;
    }
}
