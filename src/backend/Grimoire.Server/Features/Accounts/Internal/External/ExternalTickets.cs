using System.Collections.Concurrent;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;

namespace Grimoire.Server.Features.Accounts.Internal.External;

/// <summary>The intent a ceremony started with: anonymous sign-in or authenticated linking.</summary>
internal static class ExternalIntents
{
    public const string SignIn = "login";
    public const string Link = "link";
}

/// <summary>
/// The protected authentication-property items an external ceremony carries. The start
/// sets the slug, intent, linking user, and local return path; they travel inside the
/// Data Protection–protected <c>state</c>. The callback events add the validated issuer,
/// the subject, and the claims map, which stay on the server with the ticket.
/// </summary>
internal static class ExternalItems
{
    public const string Slug = "grimoire.slug";
    public const string Intent = "grimoire.intent";
    public const string LinkingUser = "grimoire.user";
    public const string ReturnPath = "grimoire.return";
    public const string CeremonyId = "grimoire.ceremony";
    public const string StartedAt = "grimoire.started";
    public const string Issuer = "grimoire.issuer";
    public const string Subject = "grimoire.subject";
    public const string Claims = "grimoire.claims";
}

/// <summary>
/// A validated upstream callback, waiting for <c>/auth/{slug}/complete</c>. It never
/// carries an upstream token.
/// </summary>
internal sealed record ExternalCompletion(
    string Slug,
    string Intent,
    Guid? LinkingUserId,
    string ReturnPath,
    string Issuer,
    string Subject,
    string ClaimsJson)
{
    /// <summary>The completion a validated callback's properties describe, or <c>null</c> when an item is missing.</summary>
    public static ExternalCompletion? From(AuthenticationProperties? properties)
    {
        var items = properties?.Items ?? new Dictionary<string, string?>();
        string? Item(string name) => items.TryGetValue(name, out var value) ? value : null;

        var linkingUser = Guid.TryParse(Item(ExternalItems.LinkingUser), out var parsed) ? parsed : (Guid?)null;
        if (Item(ExternalItems.Slug) is not { } slug ||
            Item(ExternalItems.Intent) is not ({ } intent and (ExternalIntents.SignIn or ExternalIntents.Link)) ||
            Item(ExternalItems.Issuer) is not { } issuer ||
            Item(ExternalItems.Subject) is not { } subject ||
            Item(ExternalItems.Claims) is not { } claims ||
            (intent == ExternalIntents.Link && linkingUser is null))
        {
            return null;
        }

        return new ExternalCompletion(
            slug,
            intent,
            linkingUser,
            Grimoire.Server.Http.TargetReturnPaths.Sanitize(Item(ExternalItems.ReturnPath)),
            issuer,
            subject,
            claims);
    }
}

/// <summary>
/// The server-side half of the five-minute single-use external cookie (design Decision 9).
/// Each callback stores one completion under a random key; the cookie carries only that
/// key, Data Protection–protected. <see cref="Take"/> removes the entry atomically, so a
/// replayed cookie, a second concurrent completion, or one after a restart finds nothing.
/// </summary>
internal sealed class ExternalTicketStore(TimeProvider time)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);

    /// <summary>Bounds memory; starts are rate limited per client IP.</summary>
    public const int Capacity = 10_000;

    private readonly ConcurrentDictionary<string, (ExternalCompletion Completion, DateTimeOffset ExpiresAt)> _entries =
        new(StringComparer.Ordinal);

    /// <summary>The new entry's key, or <c>null</c> when the store is full.</summary>
    public byte[]? Store(ExternalCompletion completion)
    {
        ArgumentNullException.ThrowIfNull(completion);

        var now = time.GetUtcNow();
        Prune(now);
        if (_entries.Count >= Capacity)
        {
            return null;
        }

        var key = RandomNumberGenerator.GetBytes(32);
        _entries[Convert.ToHexString(key)] = (completion, now + Lifetime);
        return key;
    }

    /// <summary>The completion stored under <paramref name="key"/>, removed so it is never returned again; <c>null</c> when absent or expired.</summary>
    public ExternalCompletion? Take(byte[] key)
    {
        ArgumentNullException.ThrowIfNull(key);

        return _entries.TryRemove(Convert.ToHexString(key), out var entry) && entry.ExpiresAt > time.GetUtcNow()
            ? entry.Completion
            : null;
    }

    internal int Count => _entries.Count;

    private void Prune(DateTimeOffset now)
    {
        foreach (var (key, entry) in _entries)
        {
            if (entry.ExpiresAt <= now)
            {
                _entries.TryRemove(key, out _);
            }
        }
    }
}

internal enum ExternalStateUse
{
    First,
    Replayed,
    Expired,
    Full
}

/// <summary>
/// Makes each ceremony's <c>state</c> single-use and short-lived. The handler accepts any
/// callback whose protected state matches a correlation cookie, and never expires that
/// state itself, so a copied state, correlation cookie, and nonce cookie could otherwise
/// be presented again with a fresh code. Each start records a random ceremony identifier
/// and its start time in the protected properties. A state is accepted only within
/// <see cref="Lifetime"/> of its start, and only once: its identifier is kept for that
/// same lifetime.
/// </summary>
internal sealed class ExternalStateLedger(TimeProvider time)
{
    /// <summary>Also the handler's remote-authentication timeout, which bounds the correlation cookie.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(15);

    /// <summary>Bounds memory; starts are rate limited per client IP.</summary>
    public const int Capacity = 10_000;

    private readonly ConcurrentDictionary<string, DateTimeOffset> _used = new(StringComparer.Ordinal);

    /// <summary>Records a new ceremony's identifier and start time in its properties.</summary>
    public void Stamp(AuthenticationProperties properties)
    {
        ArgumentNullException.ThrowIfNull(properties);

        properties.Items[ExternalItems.CeremonyId] = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        properties.Items[ExternalItems.StartedAt] = Stamp();
    }

    /// <summary>The current time as <see cref="ExternalItems.StartedAt"/> records it.</summary>
    public string Stamp() => time.GetUtcNow().ToUnixTimeMilliseconds().ToString(System.Globalization.CultureInfo.InvariantCulture);

    public ExternalStateUse Use(string? ceremonyId, string? startedAt)
    {
        var now = time.GetUtcNow();
        if (string.IsNullOrEmpty(ceremonyId))
        {
            return ExternalStateUse.Replayed;
        }

        if (!long.TryParse(startedAt, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var started) ||
            started > now.ToUnixTimeMilliseconds() ||
            now.ToUnixTimeMilliseconds() - started > (long)Lifetime.TotalMilliseconds)
        {
            return ExternalStateUse.Expired;
        }

        foreach (var (key, expiresAt) in _used)
        {
            if (expiresAt <= now)
            {
                _used.TryRemove(key, out _);
            }
        }

        if (_used.ContainsKey(ceremonyId))
        {
            return ExternalStateUse.Replayed;
        }

        if (_used.Count >= Capacity)
        {
            return ExternalStateUse.Full;
        }

        return _used.TryAdd(ceremonyId, now + Lifetime) ? ExternalStateUse.First : ExternalStateUse.Replayed;
    }

    internal int Count => _used.Count;
}

/// <summary>
/// The sign-in scheme every upstream OpenID Connect scheme names. It never authenticates
/// a request and never signs one in: the <c>TicketReceived</c> event stores each validated
/// callback through <see cref="ExternalTicketCookie.Write"/> and ends the request, and
/// <c>/auth/{slug}/complete</c> takes the stored completion through
/// <see cref="ExternalTicketCookie.Take"/>.
/// </summary>
internal sealed class ExternalTicketHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory loggerFactory,
    UrlEncoder encoder)
    : SignInAuthenticationHandler<AuthenticationSchemeOptions>(options, loggerFactory, encoder)
{
    public const string SchemeName = "GrimoireExternal";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        return Task.FromResult(AuthenticateResult.NoResult());
    }

    protected override Task HandleSignInAsync(ClaimsPrincipal user, AuthenticationProperties? properties)
    {
        throw new InvalidOperationException("External callbacks complete in the TicketReceived event, never through sign-in.");
    }

    protected override Task HandleSignOutAsync(AuthenticationProperties? properties)
    {
        ExternalTicketCookie.Clear(Context);
        return Task.CompletedTask;
    }
}

/// <summary>
/// Writes, takes, and clears the external cookie: <c>grimoire_external</c>, HttpOnly,
/// <c>SameSite=Lax</c>, path <c>/auth</c>, <c>Secure</c> on HTTPS, expiring with the
/// stored entry.
/// </summary>
internal sealed class ExternalTicketCookie(
    ExternalTicketStore store,
    IDataProtectionProvider dataProtection,
    TimeProvider time)
{
    public const string CookieName = "grimoire_external";
    public const string ProtectorPurpose = "Grimoire.Accounts.ExternalTicket.v1";
    public static readonly PathString CookiePath = new("/auth");

    private readonly IDataProtector _protector = dataProtection.CreateProtector(ProtectorPurpose);

    /// <summary>Stores the completion and writes its cookie; <c>false</c>, with nothing written, when the store is full.</summary>
    public bool Write(HttpContext context, ExternalCompletion completion)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (store.Store(completion) is not { } key)
        {
            return false;
        }

        context.Response.Cookies.Append(
            CookieName,
            WebEncoders.Base64UrlEncode(_protector.Protect(key)),
            Options(context, time.GetUtcNow() + ExternalTicketStore.Lifetime));
        return true;
    }

    /// <summary>
    /// Clears the cookie and returns its completion once, or <c>null</c> for a missing,
    /// tampered, expired, replayed, or other-provider cookie.
    /// </summary>
    public ExternalCompletion? Take(HttpContext context, string slug)
    {
        ArgumentNullException.ThrowIfNull(context);

        var present = context.Request.Cookies.TryGetValue(CookieName, out var value);
        if (present)
        {
            Clear(context);
        }

        if (!present || string.IsNullOrEmpty(value) || value.Length > 1024)
        {
            return null;
        }

        byte[] key;
        try
        {
            key = _protector.Unprotect(WebEncoders.Base64UrlDecode(value));
        }
        catch (Exception exception) when (exception is CryptographicException or FormatException)
        {
            return null;
        }

        var completion = store.Take(key);
        return completion is not null && string.Equals(completion.Slug, slug, StringComparison.Ordinal)
            ? completion
            : null;
    }

    public static void Clear(HttpContext context)
    {
        context.Response.Cookies.Delete(CookieName, Options(context, expires: null));
    }

    private static CookieOptions Options(HttpContext context, DateTimeOffset? expires)
    {
        return new CookieOptions
        {
            HttpOnly = true,
            SameSite = SameSiteMode.Lax,
            Secure = context.Request.IsHttps,
            Path = CookiePath,
            IsEssential = true,
            Expires = expires
        };
    }
}
