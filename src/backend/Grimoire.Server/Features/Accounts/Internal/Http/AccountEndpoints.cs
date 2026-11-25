using System.Text.Json;
using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.Features.Accounts.Internal.Access;
using Grimoire.Server.Features.Accounts.Internal.Authorization;
using Grimoire.Server.Features.Accounts.Internal.External;
using Grimoire.Server.Features.Accounts.Internal.Sessions;
using Grimoire.Server.Http;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.Options;

namespace Grimoire.Server.Features.Accounts.Internal.Http;

/// <summary>
/// The account JSON endpoints under <c>/app-api/account</c>.
/// The group is identity-gated (a closed readiness gate answers <c>503</c>
/// <c>identity-unavailable</c>), and its unsafe endpoints run the expected-user and
/// antiforgery filters. Every response is <c>no-store</c> with
/// <c>frame-ancestors 'none'</c> and <c>nosniff</c> (see <see cref="ResponseSecurity"/>).
/// A JSON body above <see cref="MaxBodyBytes"/> is refused with <c>413</c>: the server
/// limit stops reading it, and the bounded read below enforces the same limit where no
/// server limit applies.
/// </summary>
internal static class AccountEndpoints
{
    public const string RoutePrefix = "/app-api/account";
    public const string AccessRequestRateLimit = "identity-access-requests";
    public const string PasswordSessionRateLimit = "identity-password-sessions";

    /// <summary>The largest accepted account request body: 16 KiB.</summary>
    public const int MaxBodyBytes = 16 * 1024;

    internal const string ProblemContentType = "application/problem+json";
    private const string EmailField = "email";

    public static void Map(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var group = endpoints
            .MapGroup(RoutePrefix)
            .WithTags(OpenApiDocuments.AccountTag)
            .RequireIdentityGate()
            .RequireAppApiRequestProtection()
            .WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(MaxBodyBytes));

        group
            .MapGet("/session", GetSessionStatus)
            .WithName("GetAccountSession")
            .WithSummary("Read the browser session status")
            .AllowAnonymous()
            .Produces<AccountSessionStatus>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable, ProblemContentType)
            .WithProblemTypes(StatusCodes.Status503ServiceUnavailable, ProblemTypes.IdentityUnavailable);

        group
            .MapDelete("/session", EndSessionAsync)
            .WithName("DeleteAccountSession")
            .WithSummary("Sign out of this browser session")
            .AllowAnonymous()
            .AllowWithoutExpectedUser()
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest, ProblemContentType)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable, ProblemContentType)
            .WithProblemTypes(StatusCodes.Status400BadRequest, ProblemTypes.Antiforgery)
            .WithProblemTypes(StatusCodes.Status503ServiceUnavailable, ProblemTypes.IdentityUnavailable);

        group
            .MapGet("/antiforgery", GetAntiforgeryToken)
            .WithName("GetAccountAntiforgeryToken")
            .WithSummary("Issue an antiforgery token bound to the current user")
            .AllowAnonymous()
            .Produces<AccountAntiforgeryToken>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable, ProblemContentType)
            .WithProblemTypes(StatusCodes.Status503ServiceUnavailable, ProblemTypes.IdentityUnavailable);

        group
            .MapPost("/access-requests", RequestAccessAsync)
            .WithName("CreateAccountAccessRequest")
            .WithSummary("Request a sign-in link by email")
            .AllowAnonymous()
            .AllowWithoutExpectedUser()
            .RequireRateLimiting(AccessRequestRateLimit)
            .Accepts<AccountAccessRequest>("application/json")
            .Produces(StatusCodes.Status202Accepted)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge, ProblemContentType)
            .ProducesProblem(StatusCodes.Status429TooManyRequests, ProblemContentType)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable, ProblemContentType)
            .WithProblemTypes(StatusCodes.Status400BadRequest, ProblemTypes.Validation, ProblemTypes.Antiforgery)
            .WithProblemTypes(StatusCodes.Status413PayloadTooLarge, ProblemTypes.PayloadTooLarge)
            .WithProblemTypes(StatusCodes.Status429TooManyRequests, ProblemTypes.RateLimited)
            .WithProblemTypes(StatusCodes.Status503ServiceUnavailable, ProblemTypes.IdentityUnavailable);

        group
            .MapPost("/magic-links/consume", ConsumeMagicLinkAsync)
            .WithName("ConsumeAccountMagicLink")
            .WithSummary("Sign in with a magic link")
            .AllowAnonymous()
            .AllowWithoutExpectedUser()
            .Accepts<AccountMagicLinkConsumption>("application/json")
            .Produces<AccountSignIn>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest, ProblemContentType)
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge, ProblemContentType)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable, ProblemContentType)
            .WithProblemTypes(StatusCodes.Status400BadRequest, ProblemTypes.InvalidLink, ProblemTypes.Antiforgery)
            .WithProblemTypes(StatusCodes.Status413PayloadTooLarge, ProblemTypes.PayloadTooLarge)
            .WithProblemTypes(StatusCodes.Status503ServiceUnavailable, ProblemTypes.IdentityUnavailable);

        AccountPasswordEndpoints.Map(group);
        AccountSettingsEndpoints.Map(group);
        AccountExternalIdentityEndpoints.Map(group);
    }

    private static AccountSessionStatus GetSessionStatus(HttpContext context, ExternalProviderCatalog catalog)
    {
        IReadOnlyList<AccountExternalProvider> providers =
            [.. catalog.All().Select(static provider => new AccountExternalProvider(provider.Slug, provider.Label))];
        var session = AccountSessionContext.Current(context);

        return session is null
            ? new AccountSessionStatus(false, false, false, null, null, null, providers)
            : new AccountSessionStatus(
                true,
                session.IsAdministrator,
                string.Equals(
                    session.ProductTier,
                    ProductCapabilityRequirement.Analytics.RequiredTier,
                    StringComparison.Ordinal),
                session.UserId,
                session.Email,
                session.AuthenticatedAt + AccountSessionDefaults.RecentAuthentication,
                providers);
    }

    private static async Task<IResult> EndSessionAsync(
        HttpContext context,
        SessionEndService sessions,
        CancellationToken cancellationToken)
    {
        await sessions.EndAsync(context, cancellationToken);
        return TypedResults.NoContent();
    }

    private static AccountAntiforgeryToken GetAntiforgeryToken(HttpContext context, IAntiforgery antiforgery)
    {
        var tokens = antiforgery.GetAndStoreTokens(context);

        return new AccountAntiforgeryToken(
            tokens.RequestToken!,
            AppApiRequestProtection.AntiforgeryHeader,
            AppApiRequestProtection.AntiforgeryFormField);
    }

    private static async Task<IResult> RequestAccessAsync(
        HttpContext context,
        AccessRequestService access,
        IOptions<JsonOptions> json,
        CancellationToken cancellationToken)
    {
        var (request, tooLarge) = await ReadBodyAsync<AccountAccessRequest>(context, json.Value, cancellationToken);
        if (tooLarge)
        {
            return PayloadTooLarge();
        }

        if (request is null)
        {
            return Invalid(EmailField, AccountEmails.RequiredMessage);
        }

        var error = await access.RequestAsync(request.Email, request.ReturnUrl, cancellationToken);
        return error is null ? TypedResults.Accepted((string?)null) : Invalid(EmailField, error);
    }

    private static async Task<IResult> ConsumeMagicLinkAsync(
        HttpContext context,
        MagicLinkService magicLinks,
        IOptions<JsonOptions> json,
        CancellationToken cancellationToken)
    {
        var (request, tooLarge) = await ReadBodyAsync<AccountMagicLinkConsumption>(
            context,
            json.Value,
            cancellationToken);
        if (tooLarge)
        {
            return PayloadTooLarge();
        }

        var signIn = request is null
            ? null
            : await magicLinks.ConsumeAsync(context, request.Token, request.Remember, cancellationToken);

        return signIn is null
            ? InvalidLink()
            : TypedResults.Ok(new AccountSignIn(signIn.UserId, signIn.Next));
    }

    public static IResult InvalidLink()
    {
        return ProblemResults.Problem(
            StatusCodes.Status400BadRequest,
            "This link is invalid or it has expired.",
            ProblemTypes.InvalidLink,
            ProblemDetailsInstances.AppApi);
    }

    internal static IResult PayloadTooLarge()
    {
        return ProblemResults.Problem(
            StatusCodes.Status413PayloadTooLarge,
            "The request body is too large.",
            ProblemTypes.PayloadTooLarge,
            ProblemDetailsInstances.AppApi);
    }

    internal static IResult Invalid(string field, string message)
    {
        return Invalid(new Dictionary<string, string[]>(StringComparer.Ordinal) { [field] = [message] });
    }

    internal static IResult Invalid(IReadOnlyDictionary<string, string[]> errors)
    {
        return ProblemResults.ValidationProblem(
            new Dictionary<string, string[]>(errors, StringComparer.Ordinal),
            "The account request is invalid.",
            ProblemTypes.Validation,
            ProblemDetailsInstances.AppApi);
    }

    /// <summary>
    /// Reads the JSON body after the filters ran, so a principal switch or a missing
    /// antiforgery token is answered before any body is parsed. A missing, malformed,
    /// or non-JSON body is <c>null</c>; a body above <see cref="MaxBodyBytes"/>, by its
    /// declared length or by what is actually read, is too large and is never parsed.
    /// </summary>
    internal static async Task<(T? Body, bool TooLarge)> ReadBodyAsync<T>(
        HttpContext context,
        JsonOptions json,
        CancellationToken cancellationToken)
        where T : class
    {
        if (context.Request.ContentLength > MaxBodyBytes)
        {
            return (null, true);
        }

        if (!context.Request.HasJsonContentType())
        {
            return (null, false);
        }

        var buffer = new byte[MaxBodyBytes + 1];
        var length = 0;
        try
        {
            int read;
            while (length < buffer.Length &&
                   (read = await context.Request.Body.ReadAsync(buffer.AsMemory(length), cancellationToken)) > 0)
            {
                length += read;
            }
        }
        catch (BadHttpRequestException exception) when (exception.StatusCode == StatusCodes.Status413PayloadTooLarge)
        {
            return (null, true);
        }

        if (length > MaxBodyBytes)
        {
            return (null, true);
        }

        try
        {
            return (JsonSerializer.Deserialize<T>(buffer.AsSpan(0, length), json.SerializerOptions), false);
        }
        catch (JsonException)
        {
            return (null, false);
        }
    }
}
