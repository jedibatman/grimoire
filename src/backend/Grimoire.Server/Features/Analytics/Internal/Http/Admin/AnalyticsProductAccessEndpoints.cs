using System.Text.Json;
using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.Features.Analytics.Internal.Entitlement;
using Grimoire.Server.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.OpenApi;

namespace Grimoire.Server.Features.Analytics.Internal.Http.Admin;

/// <summary>
/// The console's product-access routes under <c>/app-api/admin/product-access</c>:
/// <list type="bullet">
/// <item><b>Pipeline.</b> Session only, through <see cref="AccountsPolicies.InternalAdministrator"/>,
/// which reads administrator status from the persisted user on every request, so a bearer
/// token gets <c>401</c>, a non-administrator <c>403</c>, and a demoted administrator is
/// refused on the next request. Both routes are unsafe, so the expected-user (<c>409</c>
/// <c>principal-changed</c>) and antiforgery (<c>400</c>) filters run before the handler.
/// Neither uses the analytics capability policy or the analytics shape gate: they touch
/// only users, through the Accounts contracts.</item>
/// <item><b>Body.</b> At most <see cref="MaxBodyBytes"/>, or <c>413</c>. A missing,
/// malformed, or non-JSON body reads as an empty one, so it fails validation under its
/// required members.</item>
/// <item><b>Redaction.</b> The email travels only in the lookup body and is never echoed on
/// a miss; the service logs outcomes by internal identifier only.</item>
/// </list>
/// Both routes are literal under the prefix, so they outrank the <c>/app-api/{**path}</c>
/// fallback; the user identifier binds as a string, so a malformed one is answered here as
/// <c>account-not-found</c>.
/// </summary>
internal static class AnalyticsProductAccessEndpoints
{
    public const string Prefix = "/app-api/admin/product-access";
    public const string LookupPath = Prefix + "/lookup";
    public const string UpdatePath = Prefix + "/users/{userId}";

    /// <summary>The largest accepted body: 16 KiB, as the other console and account routes.</summary>
    public const int MaxBodyBytes = 16 * 1024;

    private const string JsonContentType = "application/json";
    private const string ProblemContentType = "application/problem+json";
    private const string ValidationTitle = "The product-access request is invalid.";

    private const string UserIdDescription =
        "User UUID, in its 36-character hyphenated form. Any other value is account-not-found.";

    /// <summary>Maps both routes; the analytics module calls this from its endpoint mapping.</summary>
    public static void Map(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var group = endpoints
            .MapGroup(Prefix)
            .RequireAuthorization(AccountsPolicies.InternalAdministrator)
            .RequireAppApiRequestProtection()
            .WithTags(OpenApiDocuments.AdminTag)
            .WithMetadata(new RequestSizeLimitAttribute(MaxBodyBytes));

        group
            .MapPost("/lookup", LookupAsync)
            .WithName("LookupAdminProductAccess")
            .WithSummary("Find an account's product access by email")
            .DescribesJsonBody<AnalyticsProductAccessLookupRequest>()
            .Produces<AnalyticsProductAccessSubject>(StatusCodes.Status200OK)
            .ProducesFailures();

        group
            .MapPatch("/users/{userId}", UpdateAsync)
            .WithName("UpdateAdminProductAccess")
            .WithSummary("Set an account's product tier and internal-administrator status")
            .DescribesJsonBody<AnalyticsProductAccessUpdateRequest>()
            .DescribesUserId()
            .Produces<AnalyticsProductAccessUpdateResponse>(StatusCodes.Status200OK)
            .ProducesFailures();
    }

    private static async Task<IResult> LookupAsync(
        HttpContext context,
        ProductAccessService access,
        CancellationToken cancellationToken)
    {
        var (root, tooLarge) = await ReadBodyAsync(context, cancellationToken);
        if (tooLarge)
        {
            return PayloadTooLarge();
        }

        var email = Member(root, ProductAccessService.EmailMember) is { ValueKind: JsonValueKind.String } value
            ? value.GetString()
            : null;
        var result = await access.LookupAsync(email, cancellationToken);
        if (result.EmailError is { } error)
        {
            return Invalid(new Dictionary<string, string[]>(StringComparer.Ordinal)
            {
                [ProductAccessService.EmailMember] = [error]
            });
        }

        return result.Subject is { } subject
            ? TypedResults.Ok(new AnalyticsProductAccessSubject(
                subject.UserId,
                subject.Email,
                subject.ProductTier,
                ProductAccessService.CapabilitiesFor(subject.ProductTier),
                subject.IsAdministrator))
            : AnalyticsProblems.AccountNotFound();
    }

    private static async Task<IResult> UpdateAsync(
        HttpContext context,
        string userId,
        ProductAccessService access,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        var (root, tooLarge) = await ReadBodyAsync(context, cancellationToken);
        if (tooLarge)
        {
            return PayloadTooLarge();
        }

        var result = await access.UpdateAsync(
            currentUser.GetRequired().UserId,
            userId,
            ParseUpdate(root),
            cancellationToken);
        return result switch
        {
            { Status: ProductAccessUpdateStatus.Succeeded, Subject: { } subject } => TypedResults.Ok(
                new AnalyticsProductAccessUpdateResponse(
                    subject.UserId,
                    subject.Email,
                    subject.ProductTier,
                    ProductAccessService.CapabilitiesFor(subject.ProductTier),
                    subject.IsAdministrator,
                    result.ActorAdministratorRemoved)),
            { Status: ProductAccessUpdateStatus.Invalid } => Invalid(result.Errors),
            _ => AnalyticsProblems.AccountNotFound()
        };
    }

    /// <summary>
    /// Both members are required: an absent or <c>null</c> one is blank, and one of the wrong
    /// JSON type is invalid. A string tier is passed on as given; the access service decides
    /// whether it is a known tier.
    /// </summary>
    private static ProductAccessUpdateInput ParseUpdate(JsonElement? root)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);

        string? productTier = null;
        switch (Member(root, ProductAccessService.ProductTierMember))
        {
            case { ValueKind: JsonValueKind.String } tier:
                productTier = tier.GetString();
                break;
            case null or { ValueKind: JsonValueKind.Null }:
                errors[ProductAccessService.ProductTierMember] = [ProductAccessService.RequiredMessage];
                break;
            default:
                errors[ProductAccessService.ProductTierMember] = [ProductAccessService.InvalidMessage];
                break;
        }

        bool? isAdministrator = null;
        switch (Member(root, ProductAccessService.IsAdministratorMember))
        {
            case { ValueKind: JsonValueKind.True or JsonValueKind.False } flag:
                isAdministrator = flag.GetBoolean();
                break;
            case null or { ValueKind: JsonValueKind.Null }:
                errors[ProductAccessService.IsAdministratorMember] = [ProductAccessService.RequiredMessage];
                break;
            default:
                errors[ProductAccessService.IsAdministratorMember] = [ProductAccessService.InvalidMessage];
                break;
        }

        return new ProductAccessUpdateInput(productTier, isAdministrator, errors);
    }

    private static JsonElement? Member(JsonElement? root, string name) =>
        root is { ValueKind: JsonValueKind.Object } body && body.TryGetProperty(name, out var value) ? value : null;

    private static IResult Invalid(IReadOnlyDictionary<string, string[]> errors) =>
        ProblemResults.ValidationProblem(
            new Dictionary<string, string[]>(errors, StringComparer.Ordinal),
            ValidationTitle,
            ProblemTypes.Validation,
            ProblemDetailsInstances.AppApi);

    private static IResult PayloadTooLarge() =>
        ProblemResults.Problem(
            StatusCodes.Status413PayloadTooLarge,
            "The request body is too large.",
            ProblemTypes.PayloadTooLarge,
            ProblemDetailsInstances.AppApi);

    /// <summary>
    /// Reads at most <see cref="MaxBodyBytes"/> after the filters ran, refusing a larger body
    /// by its declared length or by what is read. A missing, empty, malformed, or non-JSON body
    /// has no root.
    /// </summary>
    private static async Task<(JsonElement? Root, bool TooLarge)> ReadBodyAsync(
        HttpContext context,
        CancellationToken cancellationToken)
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

        if (length == 0)
        {
            return (null, false);
        }

        try
        {
            using var document = JsonDocument.Parse(buffer.AsMemory(0, length));
            return (document.RootElement.Clone(), false);
        }
        catch (JsonException)
        {
            return (null, false);
        }
    }

    /// <summary>
    /// The validation and antiforgery <c>400</c>, the session <c>401</c>, the administrator
    /// <c>403</c>, <c>account-not-found</c>, the principal-changed <c>409</c>, the body
    /// <c>413</c>, and the identity <c>503</c>.
    /// </summary>
    private static RouteHandlerBuilder ProducesFailures(this RouteHandlerBuilder builder)
    {
        return builder
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status400BadRequest, ProblemContentType)
            .ProducesProblem(StatusCodes.Status401Unauthorized, ProblemContentType)
            .ProducesProblem(StatusCodes.Status403Forbidden, ProblemContentType)
            .ProducesProblem(StatusCodes.Status404NotFound, ProblemContentType)
            .ProducesProblem(StatusCodes.Status409Conflict, ProblemContentType)
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge, ProblemContentType)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable, ProblemContentType)
            .WithProblemTypes(StatusCodes.Status400BadRequest, ProblemTypes.Validation, ProblemTypes.Antiforgery)
            .WithProblemTypes(StatusCodes.Status401Unauthorized, ProblemTypes.Unauthenticated)
            .WithProblemTypes(StatusCodes.Status403Forbidden, ProblemTypes.Forbidden)
            .WithProblemTypes(StatusCodes.Status404NotFound, AnalyticsProblemTypes.AccountNotFound)
            .WithProblemTypes(StatusCodes.Status409Conflict, ProblemTypes.PrincipalChanged)
            .WithProblemTypes(StatusCodes.Status413PayloadTooLarge, ProblemTypes.PayloadTooLarge)
            .WithProblemTypes(StatusCodes.Status503ServiceUnavailable, ProblemTypes.IdentityUnavailable);
    }

    private static RouteHandlerBuilder DescribesUserId(this RouteHandlerBuilder builder) =>
        builder.AddOpenApiOperationTransformer(static (operation, _, _) =>
        {
            foreach (var parameter in (operation.Parameters ?? []).OfType<OpenApiParameter>())
            {
                if (parameter.Name == "userId")
                {
                    parameter.Description = UserIdDescription;
                }
            }

            return Task.CompletedTask;
        });

    /// <summary>
    /// Documents a required JSON body of <typeparamref name="TBody"/> without <c>Accepts</c>
    /// metadata, which would also make routing match only JSON requests, so a request with
    /// another media type would reach the fallback instead of the handler that answers it.
    /// </summary>
    private static RouteHandlerBuilder DescribesJsonBody<TBody>(this RouteHandlerBuilder builder) =>
        builder.AddOpenApiOperationTransformer(static async (operation, context, cancellationToken) =>
        {
            var document = context.Document ?? throw new InvalidOperationException("The operation has no document.");
            var id = typeof(TBody).Name;
            var schema = await context.GetOrCreateSchemaAsync(typeof(TBody), null, cancellationToken);
            document.AddComponent<IOpenApiSchema>(id, schema);
            operation.RequestBody = new OpenApiRequestBody
            {
                Required = true,
                Content = new Dictionary<string, IOpenApiMediaType>(StringComparer.Ordinal)
                {
                    [JsonContentType] = new OpenApiMediaType { Schema = new OpenApiSchemaReference(id, document) }
                }
            };
        });
}
