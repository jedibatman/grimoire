using System.Security.Claims;
using Grimoire.Server.Features.Accounts.Internal.Persistence;
using Grimoire.Server.Features.Accounts.Internal.Provider;
using Grimoire.Server.Features.Accounts.Internal.Sessions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using OpenIddict.Abstractions;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Grimoire.Server.Features.Accounts.Internal.Authorization;

/// <summary>
/// The persisted user a request resolved, whichever scheme authenticated it (design
/// Decision 13). Administrator status, tier, and locale are the database's values at
/// resolution time, never a claim's.
/// </summary>
internal sealed record RequestUser(Guid UserId, bool IsAdministrator, string ProductTier, string? Locale);

/// <summary>
/// The one place the policies and the current-user contract read the caller from:
/// the browser session on <c>/app-api/**</c>, or the bearer token's user on
/// <c>/api/v1/**</c>. The two never overlap, because the session handler authenticates
/// only <c>/app-api/**</c> and <see cref="BearerUserResolution"/> resolves only
/// <c>/api/v1/**</c>.
/// </summary>
internal static class RequestUserContext
{
    /// <summary>The user already resolved for this request, without resolving one; <c>null</c> when there is none.</summary>
    public static RequestUser? Current(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        return AccountSessionContext.Current(context) is { } session
            ? FromSession(session)
            : BearerUserResolution.Resolved(context)?.User;
    }

    /// <summary>The request's persisted user, resolving a bearer token's user once if needed.</summary>
    public static async ValueTask<RequestUser?> ResolveAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        return AccountSessionContext.Current(context) is { } session
            ? FromSession(session)
            : (await BearerUserResolution.ResolveAsync(context)).User;
    }

    private static RequestUser FromSession(SessionPrincipal session)
    {
        return new RequestUser(session.UserId, session.IsAdministrator, session.ProductTier, session.Locale);
    }
}

/// <summary>
/// What bearer resolution found for this request: the user, or <c>null</c> when the token
/// was missing or invalid or its subject no longer exists, and the validated principal
/// whose scopes the <c>ApiScope</c> policies read.
/// </summary>
internal sealed record BearerUserFeature(RequestUser? User, ClaimsPrincipal? Principal);

/// <summary>
/// Resolves the persisted user behind a bearer access token once per request. Only
/// <c>/api/v1/**</c> resolves one, through the OpenIddict validation scheme named
/// directly, so neither a session nor any other scheme's principal can stand in for a
/// token. A token whose <c>sub</c> no longer names a user is unauthenticated.
/// </summary>
internal static class BearerUserResolution
{
    /// <summary>The only path space a bearer token authenticates.</summary>
    public static readonly PathString PublicApiPath = new("/api/v1");

    private static readonly BearerUserFeature None = new(null, null);

    public static bool IsPublicApi(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        return context.Request.Path.StartsWithSegments(PublicApiPath, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The cached resolution, or <c>null</c> when this request has not resolved one.</summary>
    public static BearerUserFeature? Resolved(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        return context.Features.Get<BearerUserFeature>();
    }

    public static async ValueTask<BearerUserFeature> ResolveAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (Resolved(context) is { } resolved)
        {
            return resolved;
        }

        var feature = IsPublicApi(context) ? await ResolveCoreAsync(context) : None;
        context.Features.Set(feature);
        return feature;
    }

    private static async Task<BearerUserFeature> ResolveCoreAsync(HttpContext context)
    {
        // The validation handler caches its result per request, so naming the scheme here
        // costs no second token validation.
        var result = await context.AuthenticateAsync(ProviderDefaults.ValidationScheme);
        if (!result.Succeeded ||
            result.Principal is not { } principal ||
            !Guid.TryParse(principal.GetClaim(Claims.Subject), out var userId))
        {
            return None;
        }

        var cancellationToken = context.RequestAborted;
        await using var db = await context.RequestServices
            .GetRequiredService<IDbContextFactory<AccountsDbContext>>()
            .CreateDbContextAsync(cancellationToken);
        var user = await db.Users
            .AsNoTracking()
            .Where(user => user.Id == userId)
            .Select(static user => new RequestUser(user.Id, user.IsAdmin, user.ProductTier, user.PreferredLocale))
            .SingleOrDefaultAsync(cancellationToken);

        return user is null ? None : new BearerUserFeature(user, principal);
    }
}
