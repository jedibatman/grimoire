using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.Features.Accounts.Internal.Access;
using Grimoire.Server.Features.Accounts.Internal.External;
using Grimoire.Server.Features.Accounts.Internal.Sessions;
using Grimoire.Server.Http;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.Options;

namespace Grimoire.Server.Features.Accounts.Internal.Http;

/// <summary>
/// The settings endpoints (design Decisions 6 and 8). Each needs the
/// <see cref="AccountsPolicies.AuthenticatedUser"/> policy and an authentication no more
/// than ten minutes old; a stale session gets <c>403</c> <c>reauthentication-required</c>
/// and changes nothing.
/// <list type="bullet">
/// <item><c>GET /app-api/account/settings</c>: the email, resolved locale, linked identities, and linkable providers;</item>
/// <item><c>PUT /app-api/account/locale</c>: <c>en-US</c> or <c>en-GB</c>;</item>
/// <item><c>POST /app-api/account/email-changes</c>: mails a seven-day link to the proposed
/// address, with a per-user request limit (<c>429</c> beyond it);</item>
/// <item><c>POST /app-api/account/email-changes/consume</c>: confirms it. Exempt from the
/// expected-user header, because its lookup by digest, purpose, and session user
/// already makes a principal switch harmless; it keeps antiforgery.</item>
/// </list>
/// </summary>
internal static class AccountSettingsEndpoints
{
    public static void Map(RouteGroupBuilder group)
    {
        ArgumentNullException.ThrowIfNull(group);

        group
            .MapGet("/settings", ReadAsync)
            .WithName("GetAccountSettings")
            .WithSummary("Read the account settings")
            .RequireAuthorization(AccountsPolicies.AuthenticatedUser)
            .RequireRecentAuthentication(AccountSessionDefaults.RecentAuthentication)
            .Produces<AccountSettings>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized, AccountEndpoints.ProblemContentType)
            .ProducesProblem(StatusCodes.Status403Forbidden, AccountEndpoints.ProblemContentType)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable, AccountEndpoints.ProblemContentType)
            .WithProblemTypes(StatusCodes.Status401Unauthorized, ProblemTypes.Unauthenticated)
            .WithProblemTypes(StatusCodes.Status403Forbidden, ProblemTypes.ReauthenticationRequired)
            .WithProblemTypes(StatusCodes.Status503ServiceUnavailable, ProblemTypes.IdentityUnavailable);

        group
            .MapPut("/locale", SetLocaleAsync)
            .WithName("UpdateAccountLocale")
            .WithSummary("Save the account locale")
            .RequireAuthorization(AccountsPolicies.AuthenticatedUser)
            .RequireRecentAuthentication(AccountSessionDefaults.RecentAuthentication)
            .Accepts<AccountLocalePreference>("application/json")
            .Produces(StatusCodes.Status204NoContent)
            .WithMutationProblems();

        group
            .MapPost("/email-changes", RequestEmailChangeAsync)
            .WithName("CreateAccountEmailChange")
            .WithSummary("Send a confirmation link to a new email")
            .RequireAuthorization(AccountsPolicies.AuthenticatedUser)
            .RequireRecentAuthentication(AccountSessionDefaults.RecentAuthentication)
            .Accepts<AccountEmailChangeRequest>("application/json")
            .Produces(StatusCodes.Status202Accepted)
            .WithMutationProblems()
            .ProducesProblem(StatusCodes.Status429TooManyRequests, AccountEndpoints.ProblemContentType)
            .WithProblemTypes(StatusCodes.Status429TooManyRequests, ProblemTypes.RateLimited);

        group
            .MapPost("/email-changes/consume", ConsumeEmailChangeAsync)
            .WithName("ConsumeAccountEmailChange")
            .WithSummary("Confirm an email change with its link")
            .RequireAuthorization(AccountsPolicies.AuthenticatedUser)
            .AllowWithoutExpectedUser()
            .RequireRecentAuthentication(AccountSessionDefaults.RecentAuthentication)
            .Accepts<AccountEmailChangeConsumption>("application/json")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest, AccountEndpoints.ProblemContentType)
            .ProducesProblem(StatusCodes.Status401Unauthorized, AccountEndpoints.ProblemContentType)
            .ProducesProblem(StatusCodes.Status403Forbidden, AccountEndpoints.ProblemContentType)
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge, AccountEndpoints.ProblemContentType)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable, AccountEndpoints.ProblemContentType)
            .WithProblemTypes(StatusCodes.Status400BadRequest, ProblemTypes.InvalidLink, ProblemTypes.Antiforgery)
            .WithProblemTypes(StatusCodes.Status401Unauthorized, ProblemTypes.Unauthenticated)
            .WithProblemTypes(StatusCodes.Status403Forbidden, ProblemTypes.ReauthenticationRequired)
            .WithProblemTypes(StatusCodes.Status413PayloadTooLarge, ProblemTypes.PayloadTooLarge)
            .WithProblemTypes(StatusCodes.Status503ServiceUnavailable, ProblemTypes.IdentityUnavailable);
    }

    /// <summary>The problem responses every expected-user-protected settings mutation can return.</summary>
    private static RouteHandlerBuilder WithMutationProblems(this RouteHandlerBuilder builder)
    {
        return builder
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

    private static async Task<IResult> ReadAsync(
        HttpContext context,
        AccountSettingsService settings,
        ExternalProviderCatalog catalog,
        CancellationToken cancellationToken)
    {
        var session = AccountSettingsSession.Required(context);
        var view = await settings.ReadAsync(context.Request, session.UserId, cancellationToken);
        if (view is null)
        {
            return AccountPasswordEndpoints.AccountsAuthenticationProblem();
        }

        // A linked identity whose provider is no longer configured keeps its slug as its
        // label, so it can still be unlinked. A provider is linkable while configured and
        // not linked: an account holds at most one identity per provider.
        IReadOnlyList<AccountExternalProvider> linkable =
        [
            .. catalog.All()
                .Where(provider => !view.Identities.Any(identity =>
                    string.Equals(identity.Provider, provider.Slug, StringComparison.Ordinal)))
                .Select(static provider => new AccountExternalProvider(provider.Slug, provider.Label))
        ];
        return TypedResults.Ok(new AccountSettings(
            view.Email,
            view.Locale == AccountLocales.GreatBritain ? AccountLocale.EnGb : AccountLocale.EnUs,
            [.. view.Identities.Select(identity => new AccountLinkedIdentity(
                identity.Id,
                identity.Provider,
                catalog.LabelOf(identity.Provider) ?? identity.Provider,
                identity.Email))],
            linkable));
    }

    private static async Task<IResult> SetLocaleAsync(
        HttpContext context,
        AccountSettingsService settings,
        IOptions<JsonOptions> json,
        CancellationToken cancellationToken)
    {
        var (request, tooLarge) = await AccountEndpoints.ReadBodyAsync<AccountLocalePreference>(
            context,
            json.Value,
            cancellationToken);
        if (tooLarge)
        {
            return AccountEndpoints.PayloadTooLarge();
        }

        var session = AccountSettingsSession.Required(context);
        var error = await settings.SetLocaleAsync(session.UserId, request?.Locale, cancellationToken);
        return error is null
            ? TypedResults.NoContent()
            : AccountEndpoints.Invalid(AccountSettingsService.LocaleField, error);
    }

    private static async Task<IResult> RequestEmailChangeAsync(
        HttpContext context,
        AccountSettingsService settings,
        IOptions<JsonOptions> json,
        CancellationToken cancellationToken)
    {
        var (request, tooLarge) = await AccountEndpoints.ReadBodyAsync<AccountEmailChangeRequest>(
            context,
            json.Value,
            cancellationToken);
        if (tooLarge)
        {
            return AccountEndpoints.PayloadTooLarge();
        }

        var session = AccountSettingsSession.Required(context);
        var result = await settings.RequestEmailChangeAsync(session.UserId, request?.Email, cancellationToken);
        if (result.RetryAfter is { } retryAfter)
        {
            return AccountPasswordEndpoints.RateLimited(context, retryAfter);
        }

        return result.Error is null
            ? TypedResults.Accepted((string?)null)
            : AccountEndpoints.Invalid(AccountSettingsService.EmailField, result.Error);
    }

    private static async Task<IResult> ConsumeEmailChangeAsync(
        HttpContext context,
        AccountSettingsService settings,
        IOptions<JsonOptions> json,
        CancellationToken cancellationToken)
    {
        var (request, tooLarge) = await AccountEndpoints.ReadBodyAsync<AccountEmailChangeConsumption>(
            context,
            json.Value,
            cancellationToken);
        if (tooLarge)
        {
            return AccountEndpoints.PayloadTooLarge();
        }

        var session = AccountSettingsSession.Required(context);
        var outcome = await settings.ConsumeEmailChangeAsync(session, request?.Token, cancellationToken);
        return outcome switch
        {
            EmailChangeConsumption.Changed => TypedResults.NoContent(),
            EmailChangeConsumption.SessionGone => AccountPasswordEndpoints.AccountsAuthenticationProblem(),
            _ => AccountEndpoints.InvalidLink()
        };
    }
}
