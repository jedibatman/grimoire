using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;

namespace Grimoire.Server.Features.Accounts.Internal.Access;

/// <summary>The baseline email rules: trimmed, lower-cased, an <c>@</c> with no spaces, at most 160 characters.</summary>
internal static partial class AccountEmails
{
    public const int MaxLength = 160;

    public const string FormatMessage = "must have the @ sign and no spaces";
    public const string LengthMessage = "should be at most 160 character(s)";
    public const string RequiredMessage = "can't be blank";

    /// <summary>The normalized email, or the field error that refuses it.</summary>
    public static (string? Email, string? Error) Normalize(string? value)
    {
        var normalized = value?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(normalized))
        {
            return (null, RequiredMessage);
        }

        if (!Format().IsMatch(normalized))
        {
            return (null, FormatMessage);
        }

        return normalized.Length > MaxLength ? (null, LengthMessage) : (normalized, null);
    }

    [GeneratedRegex(@"^[^@,;\s]+@[^@,;\s]+$", RegexOptions.CultureInvariant)]
    private static partial Regex Format();
}

/// <summary>
/// <c>en-US</c> and <c>en-GB</c> only. A blank saved locale is seeded at sign-in from
/// <c>Accept-Language</c>, falling back to <c>en-US</c>.
/// </summary>
internal static class AccountLocales
{
    public const string UnitedStates = "en-US";
    public const string GreatBritain = "en-GB";

    public static string FromRequest(HttpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (StringWithQualityHeaderValue.TryParseList(request.Headers.AcceptLanguage, out var languages))
        {
            foreach (var language in languages
                         .Where(static language => language.Quality is null or > 0)
                         .OrderByDescending(static language => language.Quality ?? 1))
            {
                if (Supported(language.Value.Value) is { } supported)
                {
                    return supported;
                }
            }
        }

        return UnitedStates;
    }

    public static string? Supported(string? value)
    {
        return value switch
        {
            _ when string.Equals(value, UnitedStates, StringComparison.OrdinalIgnoreCase) => UnitedStates,
            _ when string.Equals(value, GreatBritain, StringComparison.OrdinalIgnoreCase) => GreatBritain,
            _ => null
        };
    }
}

/// <summary>
/// The silent per-email mail cap (design Decision 17): at most N mails per normalized
/// email per window. Emails are keyed by a keyed digest under a per-process random key,
/// so the table holds no address. Known and unknown emails are counted alike. A
/// refused send changes nothing, so every earlier unexpired link stays valid.
/// </summary>
internal sealed class AccessMailCap(IOptionsMonitor<AccountsOptions> options, TimeProvider time) : IDisposable
{
    private readonly ConcurrentDictionary<string, Queue<DateTimeOffset>> _sends = new(StringComparer.Ordinal);
    private readonly HMACSHA256 _keyed = new(RandomNumberGenerator.GetBytes(32));
    private readonly Lock _keyedLock = new();
    private long _calls;

    public bool TryAcquire(string normalizedEmail)
    {
        var limits = options.CurrentValue.RateLimits;
        var now = time.GetUtcNow();
        var cutoff = now - limits.AccessRequestMailWindow;
        var key = Key(normalizedEmail);
        var sends = _sends.GetOrAdd(key, static _ => new Queue<DateTimeOffset>());

        bool acquired;
        lock (sends)
        {
            while (sends.Count > 0 && sends.Peek() <= cutoff)
            {
                sends.Dequeue();
            }

            acquired = sends.Count < limits.AccessRequestMailsPerEmail;
            if (acquired)
            {
                sends.Enqueue(now);
            }
        }

        if (Interlocked.Increment(ref _calls) % 256 == 0)
        {
            Prune(cutoff);
        }

        return acquired;
    }

    public void Dispose() => _keyed.Dispose();

    private string Key(string normalizedEmail)
    {
        var bytes = Encoding.UTF8.GetBytes(normalizedEmail);
        lock (_keyedLock)
        {
            return Convert.ToHexString(_keyed.ComputeHash(bytes));
        }
    }

    private void Prune(DateTimeOffset cutoff)
    {
        foreach (var (key, sends) in _sends)
        {
            lock (sends)
            {
                if (sends.Count == 0 || sends.Last() <= cutoff)
                {
                    _sends.TryRemove(key, out _);
                }
            }
        }
    }
}
