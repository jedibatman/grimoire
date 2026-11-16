using System.Globalization;
using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.Features.Accounts.Internal.Access;
using Grimoire.Server.Http;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.Options;

namespace Grimoire.Server.Features.Accounts.Internal.Http;

/// <summary>
/// The password compatibility endpoints (design Decision 7, OD-6): sign-in and
/// replacement. There is no browser password form.
/// <list type="bullet">
/// <item><c>POST /app-api/account/password-sessions</c> is anonymous and exempt from the
/// expected-user header, keeps antiforgery, and runs the per-client-IP rate limit
/// before any per-email work;</item>
/// <item><c>POST /app-api/account/password</c> needs a session authenticated in the
/// preceding 20 minutes.</item>
/// </list>
/// </summary>
internal static class AccountPasswordEndpoints
{
    public static void Map(RouteGroupBuilder group)
    {
        ArgumentNullException.ThrowIfNull(group);

        group
            .MapPost("/password-sessions", SignInAsync)
            .WithName("CreateAccountPasswordSession")
            .WithSummary("Sign in with an email and password")
            .AllowAnonymous()
            .AllowWithoutExpectedUser()
            .RequireRateLimiting(AccountEndpoints.PasswordSessionRateLimit)
            .Accepts<AccountPasswordSessionRequest>("application/json")
            .Produces<AccountSignIn>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest, AccountEndpoints.ProblemContentType)
            .ProducesProblem(StatusCodes.Status401Unauthorized, AccountEndpoints.ProblemContentType)
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge, AccountEndpoints.ProblemContentType)
            .ProducesProblem(StatusCodes.Status429TooManyRequests, AccountEndpoints.ProblemContentType)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable, AccountEndpoints.ProblemContentType)
            .WithProblemTypes(StatusCodes.Status400BadRequest, ProblemTypes.Antiforgery)
            .WithProblemTypes(StatusCodes.Status401Unauthorized, ProblemTypes.InvalidCredentials)
            .WithProblemTypes(StatusCodes.Status413PayloadTooLarge, ProblemTypes.PayloadTooLarge)
            .WithProblemTypes(StatusCodes.Status429TooManyRequests, ProblemTypes.RateLimited)
            .WithProblemTypes(StatusCodes.Status503ServiceUnavailable, ProblemTypes.IdentityUnavailable);

        group
            .MapPost("/password", ReplaceAsync)
            .WithName("ReplaceAccountPassword")
            .WithSummary("Replace the password after a recent sign-in")
            .RequireAuthorization(AccountsPolicies.AuthenticatedUser)
            .RequireRecentAuthentication(RecentAuthentication.PasswordWindow)
            .Accepts<AccountPasswordReplacement>("application/json")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized, AccountEndpoints.ProblemContentType)
            .ProducesProblem(StatusCodes.Status403Forbidden, AccountEndpoints.ProblemContentType)
            .ProducesProblem(StatusCodes.Status409Conflict, AccountEndpoints.ProblemContentType)
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge, AccountEndpoints.ProblemContentType)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable, AccountEndpoints.ProblemContentType)
            .WithProblemTypes(StatusCodes.Status400BadRequest, ProblemTypes.Validation, ProblemTypes.Antiforgery)
            .WithProblemTypes(StatusCodes.Status401Unauthorized, ProblemTypes.Unauthenticated)
            .WithProblemTypes(StatusCodes.Status403Forbidden, ProblemTypes.ReauthenticationRequired)
            .WithProblemTypes(StatusCodes.Status409Conflict, ProblemTypes.PrincipalChanged)
            .WithProblemTypes(StatusCodes.Status413PayloadTooLarge, ProblemTypes.PayloadTooLarge)
            .WithProblemTypes(StatusCodes.Status503ServiceUnavailable, ProblemTypes.IdentityUnavailable);
    }

    public static IResult InvalidCredentials()
    {
        return TargetProblemResults.Problem(
            StatusCodes.Status401Unauthorized,
            "Invalid email or password.",
            ProblemTypes.InvalidCredentials,
            ProblemDetailsInstances.TargetApi);
    }

    private static async Task<IResult> SignInAsync(
        HttpContext context,
        PasswordSessionService passwords,
        IOptions<JsonOptions> json,
        CancellationToken cancellationToken)
    {
        var (request, tooLarge) = await AccountEndpoints.ReadBodyAsync<AccountPasswordSessionRequest>(
            context,
            json.Value,
            cancellationToken);
        if (tooLarge)
        {
            return AccountEndpoints.PayloadTooLarge();
        }

        var result = await passwords.SignInAsync(
            context,
            request?.Email,
            request?.Password,
            request?.Remember ?? false,
            request?.ReturnUrl,
            cancellationToken);

        switch (result.Outcome)
        {
            case PasswordSignInOutcome.SignedIn:
                return TypedResults.Ok(new AccountSignIn(result.UserId!.Value, result.Next!));
            case PasswordSignInOutcome.RateLimited:
                return RateLimited(context, result.RetryAfter!.Value);
            default:
                return InvalidCredentials();
        }
    }

    /// <summary>A service-level limit's <c>429</c> <c>rate-limited</c>, with <c>Retry-After</c> in whole seconds.</summary>
    internal static IResult RateLimited(HttpContext context, TimeSpan retryAfter)
    {
        var seconds = Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds));
        context.Response.Headers.RetryAfter = seconds.ToString(CultureInfo.InvariantCulture);
        return TargetProblemResults.Problem(
            StatusCodes.Status429TooManyRequests,
            "Too many requests. Try again later.",
            ProblemTypes.RateLimited,
            ProblemDetailsInstances.TargetApi);
    }

    private static async Task<IResult> ReplaceAsync(
        HttpContext context,
        PasswordReplacementService passwords,
        IOptions<JsonOptions> json,
        CancellationToken cancellationToken)
    {
        var (request, tooLarge) = await AccountEndpoints.ReadBodyAsync<AccountPasswordReplacement>(
            context,
            json.Value,
            cancellationToken);
        if (tooLarge)
        {
            return AccountEndpoints.PayloadTooLarge();
        }

        var result = await passwords.ReplaceAsync(
            context,
            AccountSettingsSession.Required(context),
            request?.Password,
            request?.PasswordConfirmation,
            cancellationToken);

        return result.Outcome switch
        {
            PasswordReplacementOutcome.Replaced => TypedResults.NoContent(),
            PasswordReplacementOutcome.Invalid => AccountEndpoints.Invalid(result.Errors!),
            _ => AccountsAuthenticationProblem()
        };
    }

    /// <summary>The session's user no longer exists: the same <c>401</c> as an absent session.</summary>
    internal static IResult AccountsAuthenticationProblem()
    {
        return TargetProblemResults.Problem(
            StatusCodes.Status401Unauthorized,
            "Authentication is required.",
            ProblemTypes.Unauthenticated,
            ProblemDetailsInstances.TargetApi);
    }
}
