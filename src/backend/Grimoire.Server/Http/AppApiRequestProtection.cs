using System.Security.Claims;
using Microsoft.AspNetCore.Antiforgery;

namespace Grimoire.Server.Http;

/// <summary>Claim types the target's own authentication issues.</summary>
public static class TargetClaimTypes
{
    /// <summary>The internal user identifier.</summary>
    public const string Subject = "sub";

    /// <summary>The browser session row identifier.</summary>
    public const string Session = "sid";

    /// <summary>The original authentication time, as Unix seconds.</summary>
    public const string AuthenticationTime = "auth_time";

    /// <summary>The authentication method recorded on the session.</summary>
    public const string AuthenticationMethod = "amr";

    /// <summary>The internal user identifier of an authenticated principal, or <c>null</c>.</summary>
    public static Guid? UserId(ClaimsPrincipal? principal)
    {
        if (principal?.Identity?.IsAuthenticated != true)
        {
            return null;
        }

        return Guid.TryParse(principal.FindFirstValue(Subject), out var userId) ? userId : null;
    }
}

/// <summary>
/// Marks an unsafe <c>/app-api</c> endpoint as exempt from the expected-user check
/// (design Decision 5). Exactly seven endpoints may carry it: access requests, password
/// sign-in, the three link consumptions, the approval preview, and logout.
/// </summary>
public sealed class ExpectedUserExemptionMetadata
{
    public static ExpectedUserExemptionMetadata Instance { get; } = new();

    private ExpectedUserExemptionMetadata()
    {
    }
}

/// <summary>Marks an endpoint whose unsafe requests pass the expected-user filter.</summary>
public sealed class ExpectedUserProtectionMetadata
{
    public static ExpectedUserProtectionMetadata Instance { get; } = new();

    private ExpectedUserProtectionMetadata()
    {
    }
}

/// <summary>Marks an endpoint whose unsafe requests pass the antiforgery filter.</summary>
public sealed class AntiforgeryProtectionMetadata
{
    public static AntiforgeryProtectionMetadata Instance { get; } = new();

    private AntiforgeryProtectionMetadata()
    {
    }
}

/// <summary>
/// The request protection every <c>/app-api</c> feature route group attaches (design
/// Decision 5). On an unsafe method it runs two endpoint filters in a fixed order:
/// <list type="number">
/// <item>the expected-user check: <c>X-Grimoire-Expected-User</c> must name the session
/// user, or the request gets <c>409</c> <c>principal-changed</c> and changes nothing.
/// Endpoints carrying <see cref="ExpectedUserExemptionMetadata"/> skip it;</item>
/// <item>antiforgery validation of the <c>X-XSRF-TOKEN</c> header (or the form field
/// on a form post), bound to the current user; a failure gets <c>400</c>
/// <c>antiforgery</c>.</item>
/// </list>
/// A principal switch therefore gets its <c>409</c> before any antiforgery rejection, so
/// the browser never retries it. The filters attach to feature route groups only, never
/// to the <c>/app-api/{**path}</c> boundary fallback, so an unknown path keeps its
/// redacted <c>404</c> for every method.
/// </summary>
public static class AppApiRequestProtection
{
    public const string ExpectedUserHeader = "X-Grimoire-Expected-User";
    public const string AntiforgeryHeader = "X-XSRF-TOKEN";
    public const string AntiforgeryFormField = "__RequestVerificationToken";
    public const string AntiforgeryCookie = "grimoire_antiforgery";

    public static IServiceCollection AddAppApiAntiforgery(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddAntiforgery(static options =>
        {
            options.HeaderName = AntiforgeryHeader;
            options.FormFieldName = AntiforgeryFormField;
            options.Cookie.Name = AntiforgeryCookie;
            options.Cookie.Path = "/";
            options.Cookie.HttpOnly = true;
            options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
            options.Cookie.SameSite = SameSiteMode.Strict;
            // Account and shell responses send frame-ancestors 'none' instead.
            options.SuppressXFrameOptionsHeader = true;
        });

        return services;
    }

    /// <summary>Attaches the expected-user and antiforgery filters, in that order.</summary>
    public static TBuilder RequireAppApiRequestProtection<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.Add(static endpoint =>
        {
            endpoint.Metadata.Add(ExpectedUserProtectionMetadata.Instance);
            endpoint.Metadata.Add(AntiforgeryProtectionMetadata.Instance);
        });
        builder.AddEndpointFilter(ExpectedUserFilterAsync);
        builder.AddEndpointFilter(AntiforgeryFilterAsync);

        return builder;
    }

    /// <summary>Declares this endpoint one of the seven expected-user exemptions.</summary>
    public static TBuilder AllowWithoutExpectedUser<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);

        return builder.WithMetadata(ExpectedUserExemptionMetadata.Instance);
    }

    public static bool IsUnsafe(string method)
    {
        return !(HttpMethods.IsGet(method) ||
                 HttpMethods.IsHead(method) ||
                 HttpMethods.IsOptions(method) ||
                 HttpMethods.IsTrace(method));
    }

    public static IResult PrincipalChanged()
    {
        return TargetProblemResults.Problem(
            StatusCodes.Status409Conflict,
            "The signed-in account changed.",
            ProblemTypes.PrincipalChanged,
            ProblemDetailsInstances.TargetApi);
    }

    public static IResult AntiforgeryRejected()
    {
        return TargetProblemResults.Problem(
            StatusCodes.Status400BadRequest,
            "The request could not be verified.",
            ProblemTypes.Antiforgery,
            ProblemDetailsInstances.TargetApi);
    }

    private static async ValueTask<object?> ExpectedUserFilterAsync(
        EndpointFilterInvocationContext context,
        EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        if (!IsUnsafe(http.Request.Method) ||
            http.GetEndpoint()?.Metadata.GetMetadata<ExpectedUserExemptionMetadata>() is not null)
        {
            return await next(context);
        }

        var sessionUser = TargetClaimTypes.UserId(http.User);
        var values = http.Request.Headers[ExpectedUserHeader];
        if (sessionUser is null ||
            values.Count != 1 ||
            !Guid.TryParse(values[0], out var expected) ||
            expected != sessionUser.Value)
        {
            return PrincipalChanged();
        }

        return await next(context);
    }

    private static async ValueTask<object?> AntiforgeryFilterAsync(
        EndpointFilterInvocationContext context,
        EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        if (!IsUnsafe(http.Request.Method))
        {
            return await next(context);
        }

        var antiforgery = http.RequestServices.GetRequiredService<IAntiforgery>();
        try
        {
            await antiforgery.ValidateRequestAsync(http);
        }
        catch (AntiforgeryValidationException)
        {
            return AntiforgeryRejected();
        }

        return await next(context);
    }
}
