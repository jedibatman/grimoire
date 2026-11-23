using System.Text.Json;
using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Collection.Contracts;
using Grimoire.Server.Features.Collection.Internal.Mutation;
using Grimoire.Server.Features.Collection.Internal.Persistence;
using Grimoire.Server.Features.Collection.Internal.Reading;
using Grimoire.Server.Http;
using Grimoire.Server.Infrastructure.Diagnostics;
using Microsoft.Extensions.Primitives;
using Microsoft.OpenApi;

namespace Grimoire.Server.Features.Collection.Internal.Http;

/// <summary>
/// The two collection transports over one read service and one mutation service (design
/// Decision 7):
/// <list type="bullet">
/// <item><c>/api/v1/cards/**</c> for bearer clients, through the <c>ApiScope:cards:read</c>
/// and <c>ApiScope:cards:write</c> policies and the public <c>errors</c> envelope, in the
/// public OpenAPI document.</item>
/// <item><c>/app-api/collection/cards/**</c> for the browser, through the
/// <see cref="AccountsPolicies.AuthenticatedUser"/> session policy, request protection on
/// every unsafe method, and Problem Details, in the application document.</item>
/// </list>
/// Every operation checks scope (by policy), then the collection gate, then, for create
/// and update, the media type and the body envelope, then the identifier; the services
/// decide ownership, the <c>card</c> member's type on update, and validation. All routes
/// are literal, so they outrank the <c>/api/v1/{**path}</c> and <c>/app-api/{**path}</c>
/// fallbacks, and identifiers bind as strings, so a malformed one is answered here. The
/// request completion event carries the collection state; nothing logs a card field, an
/// identifier, or a body.
/// </summary>
internal static class CollectionEndpoints
{
    public const string PublicPrefix = "/api/v1/cards";
    public const string BrowserPrefix = "/app-api/collection/cards";
    public const string IdentifierRouteValue = "id";
    public const string SortQueryKey = "sort";

    private const int UuidLength = 36;
    private const string JsonContentType = "application/json";
    private const string ProblemContentType = "application/problem+json";

    public static void Map(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        MapPublic(endpoints);
        MapBrowser(endpoints);
    }

    private static void MapPublic(IEndpointRouteBuilder endpoints)
    {
        var group = endpoints
            .MapGroup(PublicPrefix)
            .WithGroupName(TargetOpenApi.PublicDocumentName)
            .WithTags(TargetOpenApi.CollectionTag);
        var transport = CollectionTransport.Public;

        group
            .MapGet("", (HttpContext context, CancellationToken cancellationToken) =>
                ListPublicAsync(context, cancellationToken))
            .RequireAuthorization(AccountsPolicies.ForApiScope(ApiScopes.CardsRead))
            .WithSummary("List collection cards")
            .WithPublicOperationId("listCards")
            .Produces<CollectionCardListResponse>(StatusCodes.Status200OK)
            .ProducesPublicFailures(StatusCodes.Status503ServiceUnavailable);

        group
            .MapPost("", (HttpContext context, CancellationToken cancellationToken) =>
                CreateAsync(context, transport, cancellationToken))
            .RequireAuthorization(AccountsPolicies.ForApiScope(ApiScopes.CardsWrite))
            .WithSummary("Create a collection card")
            .WithPublicOperationId("createCard")
            .DescribesJsonBody<CollectionCardCreateRequest>()
            .Produces<CollectionCardResponse>(StatusCodes.Status201Created)
            .Produces<PublicApiValidationErrorResponse>(StatusCodes.Status422UnprocessableEntity, JsonContentType)
            .ProducesPublicFailures(
                StatusCodes.Status400BadRequest,
                StatusCodes.Status404NotFound,
                StatusCodes.Status409Conflict,
                StatusCodes.Status415UnsupportedMediaType,
                StatusCodes.Status503ServiceUnavailable);

        group
            .MapGet("/{id}", (HttpContext context, string id, CancellationToken cancellationToken) =>
                GetPublicAsync(context, id, cancellationToken))
            .RequireAuthorization(AccountsPolicies.ForApiScope(ApiScopes.CardsRead))
            .WithSummary("Fetch a single collection card")
            .WithPublicOperationId("getCard")
            .Produces<CollectionCardResponse>(StatusCodes.Status200OK)
            .ProducesPublicFailures(
                StatusCodes.Status400BadRequest,
                StatusCodes.Status404NotFound,
                StatusCodes.Status503ServiceUnavailable)
            .DescribesIdentifier(transport);

        foreach (var (method, operationId) in new[] { (HttpMethods.Patch, "updateCardPatch"), (HttpMethods.Put, "updateCardPut") })
        {
            group
                .MapMethods("/{id}", [method], (HttpContext context, string id, CancellationToken cancellationToken) =>
                    UpdateAsync(context, transport, id, cancellationToken))
                .RequireAuthorization(AccountsPolicies.ForApiScope(ApiScopes.CardsWrite))
                .WithSummary("Update a collection card")
                .WithPublicOperationId(operationId)
                .DescribesJsonBody<CollectionCardUpdateRequest>()
                .Produces<CollectionCardResponse>(StatusCodes.Status200OK)
                .Produces<PublicApiValidationErrorResponse>(StatusCodes.Status422UnprocessableEntity, JsonContentType)
                .ProducesPublicFailures(
                    StatusCodes.Status400BadRequest,
                    StatusCodes.Status404NotFound,
                    StatusCodes.Status409Conflict,
                    StatusCodes.Status415UnsupportedMediaType,
                    StatusCodes.Status503ServiceUnavailable)
                .DescribesIdentifier(transport);
        }

        group
            .MapDelete("/{id}", (HttpContext context, string id, CancellationToken cancellationToken) =>
                DeleteAsync(context, transport, id, cancellationToken))
            .RequireAuthorization(AccountsPolicies.ForApiScope(ApiScopes.CardsWrite))
            .WithSummary("Delete a collection card")
            .WithPublicOperationId("deleteCard")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesPublicFailures(
                StatusCodes.Status400BadRequest,
                StatusCodes.Status404NotFound,
                StatusCodes.Status409Conflict,
                StatusCodes.Status503ServiceUnavailable)
            .DescribesIdentifier(transport);
    }

    private static void MapBrowser(IEndpointRouteBuilder endpoints)
    {
        var group = endpoints
            .MapGroup(BrowserPrefix)
            .RequireAuthorization(AccountsPolicies.AuthenticatedUser)
            .WithTags(TargetOpenApi.CollectionTag);
        var transport = CollectionTransport.Browser;

        group
            .MapGet("", (HttpContext context, CancellationToken cancellationToken) =>
                ListBrowserAsync(context, cancellationToken))
            .WithName("ListCollectionCards")
            .WithSummary("List the signed-in user's collection groups")
            .Produces<CollectionBrowserListResponse>(StatusCodes.Status200OK)
            .ProducesBrowserFailures()
            .AddOpenApiOperationTransformer(static (operation, _, _) =>
            {
                operation.Parameters =
                [
                    new OpenApiParameter
                    {
                        Name = SortQueryKey,
                        In = ParameterLocation.Query,
                        Description = "name_identity (the default) or value_desc. Any other value selects name_identity.",
                        Schema = new OpenApiSchema { Type = JsonSchemaType.String }
                    }
                ];
                return Task.CompletedTask;
            });

        group
            .MapPost("", (HttpContext context, CancellationToken cancellationToken) =>
                CreateAsync(context, transport, cancellationToken))
            .RequireAppApiRequestProtection()
            .WithName("CreateCollectionCard")
            .WithSummary("Add copies to the signed-in user's collection")
            .DescribesJsonBody<CollectionCardCreateRequest>()
            .Produces<CollectionCardSummary>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesUnsafeBrowserFailures()
            .ProducesProblem(StatusCodes.Status404NotFound, ProblemContentType)
            .ProducesProblem(StatusCodes.Status409Conflict, ProblemContentType)
            .WithProblemTypes(StatusCodes.Status404NotFound, CollectionProblemTypes.CardNotFound)
            .WithProblemTypes(StatusCodes.Status409Conflict, CollectionProblemTypes.Conflict, ProblemTypes.PrincipalChanged);

        group
            .MapGet("/{id}", (HttpContext context, string id, CancellationToken cancellationToken) =>
                GetBrowserAsync(context, id, cancellationToken))
            .WithName("GetCollectionCard")
            .WithSummary("Fetch one collection group and its print")
            .Produces<CollectionBrowserItemResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status404NotFound, ProblemContentType)
            .WithProblemTypes(StatusCodes.Status404NotFound, CollectionProblemTypes.CardNotFound)
            .ProducesBrowserFailures()
            .DescribesIdentifier(transport);

        group
            .MapPatch("/{id}", (HttpContext context, string id, CancellationToken cancellationToken) =>
                UpdateAsync(context, transport, id, cancellationToken))
            .RequireAppApiRequestProtection()
            .WithName("UpdateCollectionCard")
            .WithSummary("Update one collection group")
            .DescribesJsonBody<CollectionCardUpdateRequest>()
            .Produces<CollectionCardSummary>(StatusCodes.Status200OK)
            .ProducesValidationProblem()
            .ProducesUnsafeBrowserFailures()
            .ProducesProblem(StatusCodes.Status404NotFound, ProblemContentType)
            .ProducesProblem(StatusCodes.Status409Conflict, ProblemContentType)
            .WithProblemTypes(StatusCodes.Status404NotFound, CollectionProblemTypes.CardNotFound)
            .WithProblemTypes(StatusCodes.Status409Conflict, CollectionProblemTypes.Conflict, ProblemTypes.PrincipalChanged)
            .DescribesIdentifier(transport);

        group
            .MapDelete("/{id}", (HttpContext context, string id, CancellationToken cancellationToken) =>
                DeleteAsync(context, transport, id, cancellationToken))
            .RequireAppApiRequestProtection()
            .WithName("DeleteCollectionCard")
            .WithSummary("Delete one collection group")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesUnsafeBrowserFailures(validation: false)
            .ProducesProblem(StatusCodes.Status404NotFound, ProblemContentType)
            .ProducesProblem(StatusCodes.Status409Conflict, ProblemContentType)
            .WithProblemTypes(StatusCodes.Status404NotFound, CollectionProblemTypes.CardNotFound)
            .WithProblemTypes(StatusCodes.Status409Conflict, CollectionProblemTypes.Conflict, ProblemTypes.PrincipalChanged)
            .DescribesIdentifier(transport);
    }

    private static async Task<IResult> ListPublicAsync(HttpContext context, CancellationToken cancellationToken)
    {
        // Unknown query parameters, sort included, are ignored on /api/v1.
        if (await GateAsync(context, CollectionTransport.Public, cancellationToken) is { } refusal)
        {
            return refusal;
        }

        var list = await Reads(context).ListAsync(
            OwnerId(context),
            CollectionSort.NameIdentity,
            DisplayLocale(context),
            cancellationToken);
        return TypedResults.Ok(new CollectionCardListResponse(list.Cards));
    }

    private static async Task<IResult> ListBrowserAsync(HttpContext context, CancellationToken cancellationToken)
    {
        if (await GateAsync(context, CollectionTransport.Browser, cancellationToken) is { } refusal)
        {
            return refusal;
        }

        var list = await Reads(context).ListAsync(
            OwnerId(context),
            BindSort(context.Request.Query[SortQueryKey]),
            DisplayLocale(context),
            cancellationToken);
        return TypedResults.Ok(new CollectionBrowserListResponse(list.Cards, list.Meta));
    }

    private static async Task<IResult> GetPublicAsync(HttpContext context, string id, CancellationToken cancellationToken)
    {
        var transport = CollectionTransport.Public;
        if (await GateAsync(context, transport, cancellationToken) is { } refusal)
        {
            return refusal;
        }

        if (BindIdentifier(id) is not { } cardId)
        {
            return transport.MalformedIdentifier();
        }

        return await Reads(context).GetAsync(OwnerId(context), cardId, DisplayLocale(context), cancellationToken) is { } item
            ? TypedResults.Ok(new CollectionCardResponse(item.Card))
            : transport.CardNotFound();
    }

    private static async Task<IResult> GetBrowserAsync(HttpContext context, string id, CancellationToken cancellationToken)
    {
        var transport = CollectionTransport.Browser;
        if (await GateAsync(context, transport, cancellationToken) is { } refusal)
        {
            return refusal;
        }

        if (BindIdentifier(id) is not { } cardId)
        {
            return transport.MalformedIdentifier();
        }

        return await Reads(context).GetAsync(OwnerId(context), cardId, DisplayLocale(context), cancellationToken) is { } item
            ? TypedResults.Ok(new CollectionBrowserItemResponse(item.Card, item.Print))
            : transport.CardNotFound();
    }

    private static async Task<IResult> CreateAsync(
        HttpContext context,
        CollectionTransport transport,
        CancellationToken cancellationToken)
    {
        if (await GateAsync(context, transport, cancellationToken) is { } refusal)
        {
            return refusal;
        }

        var body = await CollectionCardBody.ReadAsync(context.Request, cancellationToken);
        if (EnvelopeRefusal(transport, body) is { } envelopeRefusal)
        {
            return envelopeRefusal;
        }

        // With no identifier to check, a present card that is not an object fails now.
        if (body.Card.ValueKind != JsonValueKind.Object)
        {
            return transport.BadBody();
        }

        var outcome = await Mutations(context).CreateAsync(
            OwnerId(context),
            body.Card,
            transport.Token,
            DisplayLocale(context),
            cancellationToken);
        return Answer(context, transport, outcome, created: true);
    }

    private static async Task<IResult> UpdateAsync(
        HttpContext context,
        CollectionTransport transport,
        string id,
        CancellationToken cancellationToken)
    {
        if (await GateAsync(context, transport, cancellationToken) is { } refusal)
        {
            return refusal;
        }

        var body = await CollectionCardBody.ReadAsync(context.Request, cancellationToken);
        if (EnvelopeRefusal(transport, body) is { } envelopeRefusal)
        {
            return envelopeRefusal;
        }

        if (BindIdentifier(id) is not { } cardId)
        {
            return transport.MalformedIdentifier();
        }

        // Ownership comes before the card member's type, so the service receives it raw.
        var outcome = await Mutations(context).UpdateAsync(
            OwnerId(context),
            cardId,
            body.Card,
            transport.Token,
            DisplayLocale(context),
            cancellationToken);
        return Answer(context, transport, outcome, created: false);
    }

    private static async Task<IResult> DeleteAsync(
        HttpContext context,
        CollectionTransport transport,
        string id,
        CancellationToken cancellationToken)
    {
        if (await GateAsync(context, transport, cancellationToken) is { } refusal)
        {
            return refusal;
        }

        if (BindIdentifier(id) is not { } cardId)
        {
            return transport.MalformedIdentifier();
        }

        var outcome = await Mutations(context).DeleteAsync(OwnerId(context), cardId, transport.Token, cancellationToken);
        return Answer(context, transport, outcome, created: false);
    }

    private static IResult? EnvelopeRefusal(CollectionTransport transport, CollectionCardBody body) => body.Status switch
    {
        CollectionCardBodyStatus.UnsupportedMediaType => transport.UnsupportedMediaType(),
        CollectionCardBodyStatus.Malformed => transport.BadBody(),
        _ => null
    };

    private static IResult Answer(
        HttpContext context,
        CollectionTransport transport,
        CollectionMutationOutcome outcome,
        bool created)
    {
        return outcome switch
        {
            CollectionMutationOutcome.Succeeded { Card: var card } when created => transport == CollectionTransport.Public
                ? TypedResults.Created($"{PublicPrefix}/{card.Id:D}", new CollectionCardResponse(card))
                : TypedResults.Created($"{BrowserPrefix}/{card.Id:D}", card),
            CollectionMutationOutcome.Succeeded { Card: var card } => transport == CollectionTransport.Public
                ? TypedResults.Ok(new CollectionCardResponse(card))
                : TypedResults.Ok(card),
            CollectionMutationOutcome.Deleted => TypedResults.NoContent(),
            CollectionMutationOutcome.NotFound => transport.CardNotFound(),
            CollectionMutationOutcome.MalformedCard => transport.BadBody(),
            CollectionMutationOutcome.Invalid { Errors: var errors } => transport.Invalid(errors),
            CollectionMutationOutcome.Conflict => transport.Conflict(),
            CollectionMutationOutcome.Unavailable { State: var state } => Unavailable(context, transport, state, "collection_unavailable"),
            _ => throw new InvalidOperationException("Unknown collection mutation outcome.")
        };
    }

    /// <summary>
    /// The collection gate (design Decision 2). Scope has already been checked by the
    /// endpoint's policy, so an unauthorized caller never reaches it. The state is recorded
    /// for the request completion event either way.
    /// </summary>
    private static async Task<IResult?> GateAsync(
        HttpContext context,
        CollectionTransport transport,
        CancellationToken cancellationToken)
    {
        var state = await context.RequestServices.GetRequiredService<ICollectionStateProbe>().ObserveAsync(cancellationToken);
        if (state.IsAvailable)
        {
            TargetDiagnosticContext.SetCollectionState(context, CollectionStateTokens.Available);
            return null;
        }

        return Unavailable(context, transport, state.State, state.Reason);
    }

    private static IResult Unavailable(HttpContext context, CollectionTransport transport, CollectionState state, string reason)
    {
        var token = CollectionStateTokens.ToToken(state);
        TargetDiagnosticContext.SetCollectionState(context, token);
        TargetDiagnosticEvents.CollectionUnavailable(Logger(context), transport.Token, token, reason);
        return transport.Unavailable(state);
    }

    /// <summary>
    /// <c>value_desc</c> exactly, or the default order for anything else. A repeated
    /// parameter keeps its last value, as Phoenix's query decoding does.
    /// </summary>
    internal static CollectionSort BindSort(StringValues values) =>
        values.Count > 0 && values[^1] == "value_desc" ? CollectionSort.ValueDesc : CollectionSort.NameIdentity;

    /// <summary>Only the 36-character hyphenated UUID form, in either case.</summary>
    internal static Guid? BindIdentifier(string? value) =>
        value is { Length: UuidLength } && Guid.TryParseExact(value, "D", out var id) ? id : null;

    private static Guid OwnerId(HttpContext context) =>
        context.RequestServices.GetRequiredService<ICurrentUserAccessor>().GetRequired().UserId;

    private static string DisplayLocale(HttpContext context)
    {
        var services = context.RequestServices;
        return services.GetRequiredService<IDisplayLocaleResolver>().Resolve(
            services.GetRequiredService<ICurrentUserAccessor>().GetRequired().Locale,
            context.Request.Headers.AcceptLanguage is { Count: > 0 } acceptLanguage ? acceptLanguage.ToString() : null);
    }

    private static ICollectionReadService Reads(HttpContext context) =>
        context.RequestServices.GetRequiredService<ICollectionReadService>();

    private static ICollectionMutationService Mutations(HttpContext context) =>
        context.RequestServices.GetRequiredService<ICollectionMutationService>();

    private static ILogger Logger(HttpContext context) =>
        context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(CollectionEndpoints).FullName!);

    private static RouteHandlerBuilder WithPublicOperationId(this RouteHandlerBuilder builder, string operationId)
    {
        // Phoenix's operation identifiers. WithName would also set an endpoint name, which
        // must be unique across both transports.
        return builder.AddOpenApiOperationTransformer((operation, _, _) =>
        {
            operation.OperationId = operationId;
            return Task.CompletedTask;
        });
    }

    /// <summary>The documented <c>errors</c> envelope for each status, plus the bearer <c>401</c> and <c>403</c>.</summary>
    private static RouteHandlerBuilder ProducesPublicFailures(this RouteHandlerBuilder builder, params int[] statuses)
    {
        foreach (var status in statuses.Append(StatusCodes.Status401Unauthorized).Append(StatusCodes.Status403Forbidden).Order())
        {
            builder.Produces<PublicApiErrorResponse>(status, JsonContentType);
        }

        return builder;
    }

    /// <summary>The session <c>401</c> and the collection or identity <c>503</c>.</summary>
    private static RouteHandlerBuilder ProducesBrowserFailures(this RouteHandlerBuilder builder)
    {
        return builder
            .ProducesProblem(StatusCodes.Status401Unauthorized, ProblemContentType)
            .Produces<CollectionUnavailableProblem>(StatusCodes.Status503ServiceUnavailable, ProblemContentType)
            .WithProblemTypes(StatusCodes.Status401Unauthorized, ProblemTypes.Unauthenticated)
            .WithProblemTypes(
                StatusCodes.Status503ServiceUnavailable,
                CollectionProblemTypes.Unavailable,
                ProblemTypes.IdentityUnavailable);
    }

    /// <summary>
    /// The browser failures plus the antiforgery <c>400</c> of an unsafe method and, for a
    /// method with a body, the field-validation <c>400</c>. Each caller declares its own
    /// <c>409</c>, which also carries the principal-changed problem.
    /// </summary>
    private static RouteHandlerBuilder ProducesUnsafeBrowserFailures(this RouteHandlerBuilder builder, bool validation = true)
    {
        string[] problemTypes = validation ? [ProblemTypes.Validation, ProblemTypes.Antiforgery] : [ProblemTypes.Antiforgery];
        return builder
            .ProducesProblem(StatusCodes.Status400BadRequest, ProblemContentType)
            .ProducesBrowserFailures()
            .WithProblemTypes(StatusCodes.Status400BadRequest, problemTypes);
    }

    private const string PublicIdentifierDescription =
        "Collection card UUID, in its 36-character hyphenated form. Any other value is a 400.";

    private const string BrowserIdentifierDescription =
        "Collection card UUID, in its 36-character hyphenated form. Any other value is not found.";

    private static RouteHandlerBuilder DescribesIdentifier(this RouteHandlerBuilder builder, CollectionTransport transport)
    {
        var description = transport == CollectionTransport.Public
            ? PublicIdentifierDescription
            : BrowserIdentifierDescription;
        return builder.AddOpenApiOperationTransformer((operation, _, _) =>
        {
            foreach (var parameter in operation.Parameters ?? [])
            {
                if (parameter is OpenApiParameter { Name: IdentifierRouteValue } identifier)
                {
                    identifier.Description = description;
                }
            }

            return Task.CompletedTask;
        });
    }

    /// <summary>
    /// Documents a required JSON body of <typeparamref name="TBody"/> without
    /// <c>Accepts</c> metadata. That metadata would also make routing match only JSON
    /// requests, so a request without a Content-Type or with a form body would fall through
    /// to the fallback instead of reaching the handler, which answers it.
    /// </summary>
    private static RouteHandlerBuilder DescribesJsonBody<TBody>(this RouteHandlerBuilder builder)
    {
        return builder.AddOpenApiOperationTransformer(static async (operation, context, cancellationToken) =>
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
}
