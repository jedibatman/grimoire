using System.Security.Cryptography;
using Grimoire.Server.Features.Accounts.Internal.Access;
using Grimoire.Server.Features.Accounts.Internal.Persistence;
using Grimoire.Server.Http;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;

namespace Grimoire.Server.Features.Accounts.Internal.Sessions;

/// <summary>A new session row and the opaque key only its cookie carries.</summary>
internal sealed record IssuedSession(BrowserSession Row, byte[] Key);

/// <summary>
/// The Accounts session issuer (design Decision 5). It creates each random key, adds
/// the digest row, deletes the presented session's reissue lineage, and writes the
/// Data Protection–protected cookie itself. <c>CookieAuthenticationHandler</c> with an
/// <c>ITicketStore</c> was
/// rejected because it renews the presented key on sign-in.
/// </summary>
internal sealed class BrowserSessionIssuer(IDataProtectionProvider dataProtection, TimeProvider time)
{
    private readonly IDataProtector _protector = dataProtection.CreateProtector(AccountSessionDefaults.ProtectorPurpose);

    public static byte[] Digest(byte[] key) => SHA256.HashData(key);

    /// <summary>
    /// Adds a new session row for <paramref name="user"/> to <paramref name="db"/> and
    /// deletes the whole reissue lineage of the presented session (the presented row,
    /// its predecessor, and any replacement), so every successful authentication, a
    /// same-user reauthentication or a principal switch included, leaves no earlier key
    /// of that browser usable. The caller runs this inside the transaction that saves
    /// the new row, commits, then calls <see cref="WriteCookie"/>.
    /// </summary>
    /// <param name="presented">The request's valid session, if any.</param>
    public async Task<IssuedSession> SignInAsync(
        AccountsDbContext db,
        AccountUser user,
        string authenticationMethod,
        bool remember,
        SessionPrincipal? presented,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(user);

        if (presented is not null)
        {
            await AccountRevocation.RevokeLineageAsync(db, presented.LineageId, cancellationToken);
        }

        var now = time.GetUtcNow();

        // A same-user reauthentication keeps a remembered device remembered; its single
        // "Sign in" button offers no remember choice.
        var keepRemember = remember || (presented?.UserId == user.Id && presented.Remember);
        var issued = NewSession(user.Id, authenticationMethod, keepRemember, now, now, lineageId: null);
        db.BrowserSessions.Add(issued.Row);

        user.LastLoginAt = now.UtcDateTime;
        user.UpdatedAt = now.UtcDateTime;
        return issued;
    }

    /// <summary>
    /// A replacement row for a reissue: its own 14-day expiry, the original
    /// authentication time, and the prior row's lineage.
    /// </summary>
    public IssuedSession Reissue(SessionPrincipal prior)
    {
        ArgumentNullException.ThrowIfNull(prior);

        return NewSession(
            prior.UserId,
            prior.AuthenticationMethod,
            prior.Remember,
            time.GetUtcNow(),
            prior.AuthenticatedAt,
            prior.LineageId);
    }

    public void WriteCookie(HttpContext context, IssuedSession issued)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(issued);

        var value = WebEncoders.Base64UrlEncode(_protector.Protect(issued.Key));
        context.Response.Cookies.Append(
            AccountSessionDefaults.CookieName,
            value,
            CookieOptions(context, issued.Row.Remember ? issued.Row.ExpiresAt : null));
    }

    public static void ClearCookie(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        context.Response.Cookies.Delete(AccountSessionDefaults.CookieName, CookieOptions(context, null));
    }

    /// <summary>The key a presented cookie protects, or <c>null</c> for a tampered or foreign value.</summary>
    public byte[]? ReadKey(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (!context.Request.Cookies.TryGetValue(AccountSessionDefaults.CookieName, out var value) ||
            string.IsNullOrEmpty(value) ||
            value.Length > 1024)
        {
            return null;
        }

        try
        {
            var key = _protector.Unprotect(WebEncoders.Base64UrlDecode(value));
            return key.Length == AccountSessionDefaults.KeyBytes ? key : null;
        }
        catch (Exception exception) when (exception is CryptographicException or FormatException)
        {
            // Tampered, foreign, or from a key ring that no longer exists: anonymous.
            return null;
        }
    }

    private static IssuedSession NewSession(
        Guid userId,
        string authenticationMethod,
        bool remember,
        DateTimeOffset now,
        DateTimeOffset authenticatedAt,
        Guid? lineageId)
    {
        var key = RandomNumberGenerator.GetBytes(AccountSessionDefaults.KeyBytes);
        var id = Guid.CreateVersion7(now);
        var row = new BrowserSession
        {
            Id = id,
            LineageId = lineageId ?? id,
            KeyDigest = Digest(key),
            UserId = userId,
            CreatedAt = now,
            AuthenticatedAt = authenticatedAt,
            AuthenticationMethod = authenticationMethod,
            ExpiresAt = now + AccountSessionDefaults.Lifetime,
            Remember = remember
        };

        return new IssuedSession(row, key);
    }

    private static CookieOptions CookieOptions(HttpContext context, DateTimeOffset? expires)
    {
        return new CookieOptions
        {
            HttpOnly = true,
            SameSite = SameSiteMode.Lax,
            Secure = context.Request.IsHttps,
            Path = "/",
            IsEssential = true,
            Expires = expires
        };
    }
}

/// <summary>The request's authenticated session, set by the session handler.</summary>
internal sealed record AccountSessionFeature(SessionPrincipal Session);

internal static class AccountSessionContext
{
    public static SessionPrincipal? Current(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        return GrimoireClaimTypes.UserId(context.User) is { } userId &&
               context.Features.Get<AccountSessionFeature>() is { } feature &&
               feature.Session.UserId == userId
            ? feature.Session
            : null;
    }
}
