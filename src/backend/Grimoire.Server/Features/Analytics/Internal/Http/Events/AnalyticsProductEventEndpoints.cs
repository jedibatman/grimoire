using System.Text.Json;
using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.Features.Analytics.Internal.Events;
using Grimoire.Server.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.OpenApi;

namespace Grimoire.Server.Features.Analytics.Internal.Http.Events;

/// <summary>
/// <c>POST /app-api/analytics/events</c>, the browser's product-event route:
/// <list type="bullet">
/// <item><b>Pipeline.</b> Session only, through <see cref="AccountsPolicies.AuthenticatedUser"/>,
/// so an anonymous caller or a bearer token gets <c>401</c>; no capability is needed. The
/// expected-user (<c>409</c> <c>principal-changed</c>) and antiforgery (<c>400</c>) filters
/// run before the handler. The handler then consults the analytics gate (<c>503</c>
/// <c>analytics-unavailable</c> with <c>analyticsState</c> <c>absent</c> or
/// <c>incompatible</c>), reads at most <see cref="MaxBodyBytes"/> (<c>413</c> above it), and
/// validates (<c>400</c> validation naming each failing wire member); an accepted event is
/// stored under the current user and answers <c>204</c>.</item>
/// <item><b>Redaction.</b> Nothing echoes the body. The recorded event carries the categorical
/// fields only; a refusal logs its field keys only.</item>
/// </list>
/// The route is literal, so it outranks the <c>/app-api/{**path}</c> fallback.
/// </summary>
internal static class AnalyticsProductEventEndpoints
{
    public const string Path = "/app-api/analytics/events";

    /// <summary>The largest accepted body: 4 KiB.</summary>
    public const int MaxBodyBytes = 4 * 1024;

    private const string JsonContentType = "application/json";
    private const string ProblemContentType = "application/problem+json";
    private const string ValidationTitle = "The product event is invalid.";

    /// <summary>Maps the route; the analytics module calls this from its endpoint mapping.</summary>
    public static void Map(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints
            .MapPost(Path, RecordAsync)
            .RequireAuthorization(AccountsPolicies.AuthenticatedUser)
            .RequireAppApiRequestProtection()
            .WithTags(OpenApiDocuments.AnalyticsTag)
            .WithMetadata(new RequestSizeLimitAttribute(MaxBodyBytes))
            .WithName("RecordAnalyticsProductEvent")
            .WithSummary("Record a product event for the signed-in user")
            .DescribesJsonBody()
            .Produces(StatusCodes.Status204NoContent)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status400BadRequest, ProblemContentType)
            .ProducesProblem(StatusCodes.Status401Unauthorized, ProblemContentType)
            .ProducesProblem(StatusCodes.Status409Conflict, ProblemContentType)
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge, ProblemContentType)
            .Produces<AnalyticsUnavailableProblem>(StatusCodes.Status503ServiceUnavailable, ProblemContentType)
            .WithProblemTypes(StatusCodes.Status400BadRequest, ProblemTypes.Validation, ProblemTypes.Antiforgery)
            .WithProblemTypes(StatusCodes.Status401Unauthorized, ProblemTypes.Unauthenticated)
            .WithProblemTypes(StatusCodes.Status409Conflict, ProblemTypes.PrincipalChanged)
            .WithProblemTypes(StatusCodes.Status413PayloadTooLarge, ProblemTypes.PayloadTooLarge)
            .WithProblemTypes(
                StatusCodes.Status503ServiceUnavailable,
                AnalyticsProblemTypes.Unavailable,
                ProblemTypes.IdentityUnavailable);
    }

    private static async Task<IResult> RecordAsync(
        HttpContext context,
        AnalyticsProductEventRecorder recorder,
        ICurrentUserAccessor currentUser,
        CancellationToken cancellationToken)
    {
        var outcome = await recorder.RecordAsync(
            currentUser.GetRequired().UserId,
            token => ReadPayloadAsync(context.Request, token),
            cancellationToken);

        return outcome switch
        {
            AnalyticsProductEventOutcome.Recorded => TypedResults.NoContent(),
            AnalyticsProductEventOutcome.Unavailable { State: var state } => AnalyticsProblems.Unavailable(state),
            AnalyticsProductEventOutcome.TooLarge => ProblemResults.Problem(
                StatusCodes.Status413PayloadTooLarge,
                "The request body is too large.",
                ProblemTypes.PayloadTooLarge,
                ProblemDetailsInstances.AppApi),
            AnalyticsProductEventOutcome.Invalid { Errors: var errors } => ProblemResults.ValidationProblem(
                new Dictionary<string, string[]>(errors, StringComparer.Ordinal),
                ValidationTitle,
                ProblemTypes.Validation,
                ProblemDetailsInstances.AppApi),
            _ => throw new InvalidOperationException("Unknown product-event outcome.")
        };
    }

    /// <summary>
    /// Reads at most <see cref="MaxBodyBytes"/>, refusing a larger body by its declared length
    /// or by what is read. A missing, empty, non-JSON, or malformed body, or one whose root is
    /// not an object, is unreadable.
    /// </summary>
    private static async Task<AnalyticsProductEventPayload> ReadPayloadAsync(
        HttpRequest request,
        CancellationToken cancellationToken)
    {
        if (request.ContentLength > MaxBodyBytes)
        {
            return new AnalyticsProductEventPayload.TooLarge();
        }

        if (!request.HasJsonContentType())
        {
            return new AnalyticsProductEventPayload.Unreadable();
        }

        var buffer = new byte[MaxBodyBytes + 1];
        var length = 0;
        try
        {
            int read;
            while (length < buffer.Length &&
                   (read = await request.Body.ReadAsync(buffer.AsMemory(length), cancellationToken)) > 0)
            {
                length += read;
            }
        }
        catch (BadHttpRequestException exception) when (exception.StatusCode == StatusCodes.Status413PayloadTooLarge)
        {
            return new AnalyticsProductEventPayload.TooLarge();
        }

        if (length > MaxBodyBytes)
        {
            return new AnalyticsProductEventPayload.TooLarge();
        }

        try
        {
            using var document = JsonDocument.Parse(buffer.AsMemory(0, length));
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return new AnalyticsProductEventPayload.Unreadable();
            }

            DecodeStrings(document.RootElement);
            return new AnalyticsProductEventPayload.Document(document.RootElement.Clone());
        }
        catch (JsonException)
        {
            return new AnalyticsProductEventPayload.Unreadable();
        }
        catch (InvalidOperationException)
        {
            // A lone surrogate escape or invalid UTF-8 inside a string.
            return new AnalyticsProductEventPayload.Unreadable();
        }
    }

    /// <summary>
    /// Decodes every property name and string value once. <see cref="JsonDocument"/> decodes
    /// strings only when read, so a string that cannot become UTF-16 would otherwise fail
    /// later, outside this method.
    /// </summary>
    private static void DecodeStrings(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject())
                {
                    _ = property.Name;
                    DecodeStrings(property.Value);
                }

                break;

            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                {
                    DecodeStrings(item);
                }

                break;

            case JsonValueKind.String:
                _ = element.GetString();
                break;
        }
    }

    /// <summary>
    /// Documents the required JSON body as <see cref="AnalyticsProductEventRequest"/> without
    /// <c>Accepts</c> metadata, which would also make routing match only JSON requests, so a
    /// request with another media type would reach the fallback instead of the handler that
    /// answers it.
    /// </summary>
    private static RouteHandlerBuilder DescribesJsonBody(this RouteHandlerBuilder builder) =>
        builder.AddOpenApiOperationTransformer(static async (operation, context, cancellationToken) =>
        {
            var document = context.Document ?? throw new InvalidOperationException("The operation has no document.");
            var id = nameof(AnalyticsProductEventRequest);
            var schema = await context.GetOrCreateSchemaAsync(typeof(AnalyticsProductEventRequest), null, cancellationToken);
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
