using System.Security.Claims;
using System.Text.Encodings.Web;
using Grimoire.Server.Configuration;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace Grimoire.Server.Http;

/// <summary>
/// Registers the only bootstrap authenticator: a Development-only local principal
/// controlled by <c>Target:BootstrapPrincipal</c>. It reads no request material
/// and issues no cookies, tokens, or other identity material to the browser.
/// </summary>
internal static class BootstrapPrincipalAuthentication
{
    public const string SchemeName = "BootstrapPrincipal";

    public static IServiceCollection AddTargetAuthentication(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        // AddAuthenticationCore rather than AddAuthentication: the bootstrap scheme
        // protects no payload, so it needs neither Data Protection nor its key ring.
        services.AddWebEncoders();
        services.AddAuthenticationCore(static options =>
            options.DefaultScheme = SchemeName);
        new AuthenticationBuilder(services)
            .AddScheme<AuthenticationSchemeOptions, BootstrapPrincipalAuthenticationHandler>(
                SchemeName,
                configureOptions: null);
        services.AddAuthorization();

        return services;
    }
}

internal sealed class BootstrapPrincipalAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    IOptions<TargetOptions> targetOptions)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var bootstrap = targetOptions.Value.BootstrapPrincipal;
        if (!bootstrap.Enabled)
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        var identity = new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, bootstrap.Subject),
                new Claim(ClaimTypes.Name, bootstrap.DisplayName)
            ],
            BootstrapPrincipalAuthentication.SchemeName);
        var ticket = new AuthenticationTicket(
            new ClaimsPrincipal(identity),
            BootstrapPrincipalAuthentication.SchemeName);

        return Task.FromResult(AuthenticateResult.Success(ticket));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.Headers.WWWAuthenticate = BootstrapPrincipalAuthentication.SchemeName;

        var problemDetails = new ProblemDetails
        {
            Status = StatusCodes.Status401Unauthorized,
            Title = "Authentication is required.",
            Type = ProblemTypes.Unauthenticated,
            Instance = ProblemDetailsInstances.TargetApi
        };
        // Never throws for an unacceptable Accept header (for example text/html), so the
        // challenge cannot fail into the exception pipeline.
        return TargetProblemResults.WriteAsync(Context, problemDetails);
    }
}
