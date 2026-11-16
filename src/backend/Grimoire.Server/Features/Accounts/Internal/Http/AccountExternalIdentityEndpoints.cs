using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.Features.Accounts.Internal.Access;
using Grimoire.Server.Features.Accounts.Internal.External;
using Grimoire.Server.Features.Accounts.Internal.Sessions;
using Grimoire.Server.Http;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.Options;

namespace Grimoire.Server.Features.Accounts.Internal.Http;

/// <summary>
/// The external-identity JSON endpoints under <c>/app-api/account</c> (design Decision 9).
/// <list type="bullet">
/// <item><c>POST /app-api/account/external-approvals/preview</c>: anonymous, its own per-IP
/// rate limit, and exempt from the expected-user header. It returns only the provider
/// label of a valid approval link and consumes nothing; every failure is the one
/// <c>invalid-link</c> answer.</item>
/// <item><c>POST /app-api/account/external-approvals/consume</c>: anonymous and exempt from
/// the expected-user header, because the token alone names the account. It links the
/// identity and signs the browser in as the account the link was mailed to.</item>
/// <item><c>DELETE /app-api/account/external-identities/{id}</c>: the settings recency
/// check and the baseline last-method guard.</item>
/// </list>
/// All keep the group's antiforgery filter.
/// </summary>
internal static class AccountExternalIdentityEndpoints
{
    public const string ApprovalPreviewRateLimit = "identity-external-approval-previews";

    public static void Map(RouteGroupBuilder group)
    {
        ArgumentNullException.ThrowIfNull(group);

        group
            .MapPost("/external-approvals/preview", PreviewApprovalAsync)
            .WithName("PreviewAccountExternalApproval")
            .WithSummary("Read the provider label of an external sign-in approval link without using it")
            .AllowAnonymous()
            .AllowWithoutExpectedUser()
            .RequireRateLimiting(ApprovalPreviewRateLimit)
            .Accepts<AccountExternalApprovalToken>("application/json")
            .Produces<AccountExternalApprovalPreview>(StatusCodes.Status200OK)
            .WithApprovalProblems()
            .ProducesProblem(StatusCodes.Status429TooManyRequests, AccountEndpoints.ProblemContentType)
            .WithProblemTypes(StatusCodes.Status429TooManyRequests, ProblemTypes.RateLimited);

        group
            .MapPost("/external-approvals/consume", ConsumeApprovalAsync)
            .WithName("ConsumeAccountExternalApproval")
            .WithSummary("Approve an external sign-in with its link and sign in")
            .AllowAnonymous()
            .AllowWithoutExpectedUser()
            .Accepts<AccountExternalApprovalToken>("application/json")
            .Produces<AccountSignIn>(StatusCodes.Status200OK)
            .WithApprovalProblems()
            .ProducesProblem(StatusCodes.Status409Conflict, AccountEndpoints.ProblemContentType)
            .WithProblemTypes(StatusCodes.Status409Conflict, ProblemTypes.ExternalIdentityUnavailable);

        group
            .MapDelete("/external-identities/{id:guid}", UnlinkAsync)
            .WithName("DeleteAccountExternalIdentity")
            .WithSummary("Unlink an external identity from the signed-in account")
            .RequireAuthorization(AccountsPolicies.AuthenticatedUser)
            .RequireRecentAuthentication(AccountSessionDefaults.RecentAuthentication)
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest, AccountEndpoints.ProblemContentType)
            .ProducesProblem(StatusCodes.Status401Unauthorized, AccountEndpoints.ProblemContentType)
            .ProducesProblem(StatusCodes.Status403Forbidden, AccountEndpoints.ProblemContentType)
            .ProducesProblem(StatusCodes.Status404NotFound, AccountEndpoints.ProblemContentType)
            .ProducesProblem(StatusCodes.Status409Conflict, AccountEndpoints.ProblemContentType)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable, AccountEndpoints.ProblemContentType)
            .WithProblemTypes(StatusCodes.Status400BadRequest, ProblemTypes.Antiforgery)
            .WithProblemTypes(StatusCodes.Status401Unauthorized, ProblemTypes.Unauthenticated)
            .WithProblemTypes(StatusCodes.Status403Forbidden, ProblemTypes.ReauthenticationRequired)
            .WithProblemTypes(StatusCodes.Status404NotFound, ProblemTypes.ExternalIdentityNotFound)
            .WithProblemTypes(StatusCodes.Status409Conflict, ProblemTypes.PrincipalChanged, ProblemTypes.LastSignInMethod)
            .WithProblemTypes(StatusCodes.Status503ServiceUnavailable, ProblemTypes.IdentityUnavailable);
    }

    private static RouteHandlerBuilder WithApprovalProblems(this RouteHandlerBuilder builder)
    {
        return builder
            .ProducesProblem(StatusCodes.Status400BadRequest, AccountEndpoints.ProblemContentType)
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge, AccountEndpoints.ProblemContentType)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable, AccountEndpoints.ProblemContentType)
            .WithProblemTypes(StatusCodes.Status400BadRequest, ProblemTypes.InvalidLink, ProblemTypes.Antiforgery)
            .WithProblemTypes(StatusCodes.Status413PayloadTooLarge, ProblemTypes.PayloadTooLarge)
            .WithProblemTypes(StatusCodes.Status503ServiceUnavailable, ProblemTypes.IdentityUnavailable);
    }

    private static async Task<IResult> PreviewApprovalAsync(
        HttpContext context,
        ExternalIdentityService identities,
        IOptions<JsonOptions> json,
        CancellationToken cancellationToken)
    {
        var (request, tooLarge) = await AccountEndpoints.ReadBodyAsync<AccountExternalApprovalToken>(
            context,
            json.Value,
            cancellationToken);
        if (tooLarge)
        {
            return AccountEndpoints.PayloadTooLarge();
        }

        var label = request is null ? null : await identities.PreviewApprovalAsync(request.Token, cancellationToken);
        return label is null
            ? AccountEndpoints.InvalidLink()
            : TypedResults.Ok(new AccountExternalApprovalPreview(label));
    }

    private static async Task<IResult> ConsumeApprovalAsync(
        HttpContext context,
        ExternalIdentityService identities,
        IOptions<JsonOptions> json,
        CancellationToken cancellationToken)
    {
        var (request, tooLarge) = await AccountEndpoints.ReadBodyAsync<AccountExternalApprovalToken>(
            context,
            json.Value,
            cancellationToken);
        if (tooLarge)
        {
            return AccountEndpoints.PayloadTooLarge();
        }

        if (request is null)
        {
            return AccountEndpoints.InvalidLink();
        }

        var result = await identities.ConsumeApprovalAsync(context, request.Token, cancellationToken);
        return result.Outcome switch
        {
            ExternalApprovalConsumption.SignedIn when result.UserId is { } userId && result.Next is { } next =>
                TypedResults.Ok(new AccountSignIn(userId, next)),
            ExternalApprovalConsumption.IdentityUnavailable => TargetProblemResults.Problem(
                StatusCodes.Status409Conflict,
                "This external identity can no longer be linked to the account.",
                ProblemTypes.ExternalIdentityUnavailable,
                ProblemDetailsInstances.TargetApi),
            _ => AccountEndpoints.InvalidLink()
        };
    }

    private static async Task<IResult> UnlinkAsync(
        Guid id,
        HttpContext context,
        ExternalIdentityService identities,
        CancellationToken cancellationToken)
    {
        var session = AccountSettingsSession.Required(context);
        var outcome = await identities.UnlinkAsync(session, id, cancellationToken);
        return outcome switch
        {
            ExternalUnlinkOutcome.Unlinked => TypedResults.NoContent(),
            ExternalUnlinkOutcome.SessionGone => AccountPasswordEndpoints.AccountsAuthenticationProblem(),
            ExternalUnlinkOutcome.LastSignInMethod => TargetProblemResults.Problem(
                StatusCodes.Status409Conflict,
                "Add another way to sign in before removing this one.",
                ProblemTypes.LastSignInMethod,
                ProblemDetailsInstances.TargetApi),
            _ => TargetProblemResults.Problem(
                StatusCodes.Status404NotFound,
                "The external identity was not found.",
                ProblemTypes.ExternalIdentityNotFound,
                ProblemDetailsInstances.TargetApi)
        };
    }
}
