using Grimoire.Server.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Grimoire.Server.Http;

/// <summary>
/// Endpoint metadata marking an endpoint as identity-gated: while the readiness gate is
/// closed it returns the <c>identity-unavailable</c> <c>503</c> instead of running.
/// Account endpoints attach it to their route groups through
/// <see cref="TargetIdentityGate.RequireIdentityGate{TBuilder}"/>.
/// </summary>
public sealed class TargetIdentityGateMetadata
{
    public static TargetIdentityGateMetadata Instance { get; } = new();

    private TargetIdentityGateMetadata()
    {
    }
}

/// <summary>
/// The structural readiness gate in the web pipeline (design Decision 4). The middleware
/// runs before authentication and returns a fixed <c>503</c> for every identity path
/// while the gate is closed, because OpenIddict's endpoints and the upstream callback
/// run inside authentication, where endpoint metadata could not stop them. Each path
/// family gets its own body:
/// <list type="bullet">
/// <item><c>/api/v1/**</c>: the public API <c>errors</c> envelope;</item>
/// <item>the JSON protocol endpoints: an OAuth-style <c>temporarily_unavailable</c> error
/// with <c>Cache-Control: no-store</c>;</item>
/// <item>every other <c>/oauth/**</c>, <c>/openid/**</c>, <c>/.well-known/**</c>, and
/// <c>/auth/**</c> path, and every endpoint carrying <see cref="TargetIdentityGateMetadata"/>:
/// <c>urn:grimoire:problem:identity-unavailable</c> Problem Details. The authorization
/// endpoints never redirect while the gate is closed, because a redirect needs a
/// validated client and redirect URI. The one exception is an endpoint carrying
/// <see cref="TargetIdentityGateRedirectMetadata"/>, a top-level browser form post whose
/// browser cannot show a Problem Details body: it gets <c>303</c> to its fixed local
/// page instead, with no body and no other effect.</item>
/// </list>
/// </summary>
public static class TargetIdentityGate
{
    public const string IdentityUnavailableType = "urn:grimoire:problem:identity-unavailable";
    public const string IdentityUnavailableInstance = "urn:grimoire:problem:identity";
    public const string IdentityUnavailableTitle = "Identity services are unavailable";
    public const string UnavailableDetail = "Identity services are temporarily unavailable.";

    private static readonly PathString[] JsonProtocolPaths =
    [
        "/oauth/token",
        "/oauth/introspect",
        "/oauth/revoke",
        "/openid/userinfo",
        "/openid/jwks",
        "/.well-known/openid-configuration"
    ];

    private static readonly PathString[] GatedRoots =
    [
        "/oauth",
        "/openid",
        "/.well-known",
        "/auth"
    ];

    internal enum GateFamily
    {
        None,
        PublicApi,
        JsonProtocol,
        ProblemDetails
    }

    /// <summary>
    /// Adds the gate middleware. Call it after routing has selected an endpoint (the
    /// default for <see cref="WebApplication"/>) and before authentication.
    /// </summary>
    public static IApplicationBuilder UseTargetIdentityGate(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var gate = app.ApplicationServices.GetRequiredService<ITargetReadinessGate>();
        return app.Use(async (context, next) =>
        {
            if (!gate.IsOpen)
            {
                var family = Classify(
                    context.Request.Path,
                    context.GetEndpoint()?.Metadata.GetMetadata<TargetIdentityGateMetadata>() is not null);
                if (family == GateFamily.ProblemDetails &&
                    context.GetEndpoint()?.Metadata.GetMetadata<TargetIdentityGateRedirectMetadata>() is { } redirect)
                {
                    context.Response.StatusCode = StatusCodes.Status303SeeOther;
                    context.Response.Headers.Location = redirect.LocationFor(context.Request);
                    return;
                }

                if (family != GateFamily.None)
                {
                    await WriteUnavailableAsync(context, family);
                    return;
                }
            }

            await next(context);
        });
    }

    /// <summary>
    /// Runs authentication only while the gate is open. With the gate closed every
    /// request stays anonymous and no authentication handler, OpenIddict's included, is
    /// initialized, so no options failure built before credentials exist is cached.
    /// </summary>
    public static IApplicationBuilder UseTargetAuthenticationWhenGateOpen(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var gate = app.ApplicationServices.GetRequiredService<ITargetReadinessGate>();

        // UseAuthentication inside the branch marks only the branch builder. Without the
        // same mark on this builder, WebApplication adds its own unconditional
        // UseAuthentication ahead of every middleware, which would run every handler,
        // OpenIddict's request handlers included, while the gate is closed.
        app.Properties[AuthenticationMiddlewareSetKey] = true;
        return app.UseWhen(_ => gate.IsOpen, static branch => branch.UseAuthentication());
    }

    /// <summary>
    /// The builder property ASP.NET Core's <c>UseAuthentication</c> sets, and that
    /// <c>WebApplication</c> checks before adding authentication automatically. The web
    /// readiness tests fail if a framework change makes it stop suppressing that.
    /// </summary>
    internal const string AuthenticationMiddlewareSetKey = "__AuthenticationMiddlewareSet";

    /// <summary>
    /// Wraps the registered <see cref="IAuthenticationService"/> so that, while the gate
    /// is closed, an authorization-driven authenticate, challenge, or forbid reaches no
    /// handler: authenticate answers no result, and challenge and forbid answer the
    /// <c>identity-unavailable</c> <c>503</c>. Call after every authentication registration.
    /// </summary>
    public static IServiceCollection AddTargetIdentityGateAuthentication(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.Replace(ServiceDescriptor.Scoped<IAuthenticationService>(static serviceProvider =>
            new GateAwareAuthenticationService(
                ActivatorUtilities.CreateInstance<AuthenticationService>(serviceProvider),
                serviceProvider.GetRequiredService<ITargetReadinessGate>())));

        return services;
    }

    public static TBuilder RequireIdentityGate<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.Add(static endpoint => endpoint.Metadata.Add(TargetIdentityGateMetadata.Instance));
        return builder;
    }

    internal static GateFamily Classify(PathString path, bool hasGateMetadata)
    {
        if (path.StartsWithSegments("/api/v1", StringComparison.OrdinalIgnoreCase))
        {
            return GateFamily.PublicApi;
        }

        if (JsonProtocolPaths.Any(protocolPath => IsExactly(path, protocolPath)))
        {
            return GateFamily.JsonProtocol;
        }

        if (GatedRoots.Any(root => path.StartsWithSegments(root, StringComparison.OrdinalIgnoreCase)) ||
            hasGateMetadata)
        {
            return GateFamily.ProblemDetails;
        }

        return GateFamily.None;
    }

    private static bool IsExactly(PathString path, PathString expected)
    {
        return path.StartsWithSegments(expected, StringComparison.OrdinalIgnoreCase, out var remaining) &&
               (!remaining.HasValue || remaining.Value == "/");
    }

    internal static Task WriteProblemUnavailableAsync(HttpContext context)
    {
        return WriteUnavailableAsync(context, GateFamily.ProblemDetails);
    }

    private static Task WriteUnavailableAsync(HttpContext context, GateFamily family)
    {
        var response = context.Response;
        response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        response.Headers.CacheControl = "no-store";

        switch (family)
        {
            case GateFamily.PublicApi:
                return response.WriteAsJsonAsync(
                    new PublicApiUnavailable(new PublicApiError(UnavailableDetail)),
                    context.RequestAborted);
            case GateFamily.JsonProtocol:
                response.Headers.Pragma = "no-cache";
                return response.WriteAsJsonAsync(
                    new ProtocolUnavailable("temporarily_unavailable", UnavailableDetail),
                    context.RequestAborted);
            default:
                return TargetProblemResults
                    .Problem(
                        StatusCodes.Status503ServiceUnavailable,
                        IdentityUnavailableTitle,
                        IdentityUnavailableType,
                        IdentityUnavailableInstance)
                    .ExecuteAsync(context);
        }
    }

    private sealed record PublicApiUnavailable(PublicApiError Errors);

    private sealed record PublicApiError(string Detail);

    private sealed record ProtocolUnavailable(
        [property: System.Text.Json.Serialization.JsonPropertyName("error")] string Error,
        [property: System.Text.Json.Serialization.JsonPropertyName("error_description")] string ErrorDescription);
}

/// <summary>
/// The fixed local page a gated browser form-post endpoint redirects to with <c>303</c>
/// while the readiness gate is closed, in place of the <c>503</c> Problem Details body.
/// </summary>
public sealed record TargetIdentityGateRedirectMetadata(string Location)
{
    /// <summary>
    /// Optionally picks the page for one request from the endpoint's own fixed set, without
    /// reading the body; <see cref="Location"/> when unset.
    /// </summary>
    public Func<HttpRequest, string>? Select { get; init; }

    /// <summary>The page for <paramref name="request"/>.</summary>
    public string LocationFor(HttpRequest request)
    {
        return Select?.Invoke(request) ?? Location;
    }
}
