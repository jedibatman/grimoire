using System.Security.Claims;
using Grimoire.Server.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication;

namespace Grimoire.Server.Http;

/// <summary>
/// The closed-gate guard around <see cref="IAuthenticationService"/> (the Slice 2 review
/// obligation for Tasks 3.2 and 6.1). Authorization calls authenticate, challenge, and
/// forbid through this service even though the pipeline skips authentication while the
/// gate is closed, so this keeps every handler, the Accounts session handler and
/// OpenIddict's included, unreached until the gate opens: authenticate answers no
/// result, and challenge and forbid answer the <c>identity-unavailable</c> <c>503</c>.
/// </summary>
internal sealed class GateAwareAuthenticationService(
    IAuthenticationService inner,
    ITargetReadinessGate gate) : IAuthenticationService
{
    public Task<AuthenticateResult> AuthenticateAsync(HttpContext context, string? scheme)
    {
        return gate.IsOpen
            ? inner.AuthenticateAsync(context, scheme)
            : Task.FromResult(AuthenticateResult.NoResult());
    }

    public Task ChallengeAsync(HttpContext context, string? scheme, AuthenticationProperties? properties)
    {
        return gate.IsOpen
            ? inner.ChallengeAsync(context, scheme, properties)
            : TargetIdentityGate.WriteProblemUnavailableAsync(context);
    }

    public Task ForbidAsync(HttpContext context, string? scheme, AuthenticationProperties? properties)
    {
        return gate.IsOpen
            ? inner.ForbidAsync(context, scheme, properties)
            : TargetIdentityGate.WriteProblemUnavailableAsync(context);
    }

    public Task SignInAsync(
        HttpContext context,
        string? scheme,
        ClaimsPrincipal principal,
        AuthenticationProperties? properties)
    {
        return gate.IsOpen
            ? inner.SignInAsync(context, scheme, principal, properties)
            : throw new InvalidOperationException("Sign-in is unavailable while the identity gate is closed.");
    }

    public Task SignOutAsync(HttpContext context, string? scheme, AuthenticationProperties? properties)
    {
        return gate.IsOpen
            ? inner.SignOutAsync(context, scheme, properties)
            : throw new InvalidOperationException("Sign-out is unavailable while the identity gate is closed.");
    }
}
