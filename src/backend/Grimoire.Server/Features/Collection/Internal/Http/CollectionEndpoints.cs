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
/// The two collection transports over one read service and one mutation service:
/// <list type="bullet">
/// <item><c>/api/v1/cards/**</c> for bearer clients, through the <c>ApiScope:cards:read</c>
/// and <c>ApiScope:cards:write</c> policies and the public <c>errors</c> envelope, in the
/// public OpenAPI document.</item>
/// <item><c>/app-api/collection/cards/**</c> for the browser, through the
/// <see cref="AccountsPolicies.AuthenticatedUser"/> session policy, request protection on
/// every unsafe method, and Problem Details, in the application document.</item>
/// </list>
/// The browser list also takes the search text <c>q</c>, which <c>/api/v1</c> ignores. Two
/// browser-only routes under <c>/app-api/collection</c>, under the same session policy with no
/// bearer transport, answer the caller's copies per Oracle card and print
/// (<c>owned-counts</c>) and undo one add exactly (<c>undo-add</c>, under request protection).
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
    public const string SearchQueryKey = "q";
    public const string LookupPrefix = "/app-api/collection";
    public const string OracleCardIdsQueryKey = "oracle_card_ids";

    /// <summary>The longest search text, in Unicode code points after trimming.</summary>
    public const int MaxSearchCodePoints = 200;

    /// <summary>The most Oracle card identifiers one owned count request names, duplicates included.</summary>
    public const int MaxOracleCardIds = 50;

    public const string CopyIdsKey = "copy_ids";

    /// <summary>The most copy identifiers one undo names, duplicates included.</summary>
    public const int MaxUndoCopyIds = 5000;

    /// <summary>The undo's request size limit: 5000 quoted identifiers and their commas, with room.</summary>
    public const int MaxUndoBodyBytes = 262_144;

    private const string ListLookupRoute = "list";
    private const string OwnedCountsLookupRoute = "owned_counts";
    private const string UndoAddLookupRoute = "undo_add";
    private const string TooManyCopyIdsMessage = "should have at most 5000 item(s)";
    private const string SearchTooLongMessage = "should be at most 200 character(s)";
    private const string TooManyOracleCardIdsMessage = "should have at most 50 item(s)";
    private const string InvalidMessage = "is invalid";

    private const int UuidLength = 36;
    private const string JsonContentType = "application/json";
    private const string ProblemContentType = "application/problem+json";

    public static void Map(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        MapPublic(endpoints);
        MapBrowser(endpoints);
        MapLookups(endpoints);
    }

    private static void MapPublic(IEndpointRouteBuilder endpoints)
    {
        var group = endpoints
            .MapGroup(PublicPrefix)
            .WithGroupName(OpenApiDocuments.PublicDocumentName)
            .WithTags(OpenApiDocuments.CollectionTag);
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
            .WithTags(OpenApiDocuments.CollectionTag);
        var transport = CollectionTransport.Browser;

        group
            .MapGet("", (HttpContext context, CancellationToken cancellationToken) =>
                ListBrowserAsync(context, cancellationToken))
            .WithName("ListCollectionCards")
            .WithSummary("List the signed-in user's collection groups")
            .Produces<CollectionBrowserListResponse>(StatusCodes.Status200OK)
            .ProducesValidationProblem()
            .ProducesBrowserFailures()
            .WithProblemTypes(StatusCodes.Status400BadRequest, ProblemTypes.Validation)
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
                    },
                    new OpenApiParameter
                    {
                        Name = SearchQueryKey,
                        In = ParameterLocation.Query,
                        Description =
                            "Search text: the last value, trimmed, at most 200 code points. A group matches when its card name, " +
                            "set code, or notes contains it, both sides lower-cased by the invariant culture. Blank lists every " +
                            "group. The meta describes the whole collection either way.",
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
            .Produces<CollectionBrowserCreateResponse>(StatusCodes.Status201Created)
            .DeclaresExportRunningHeader(StatusCodes.Status201Created)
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
            .DeclaresExportRunningHeader(StatusCodes.Status200OK)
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
            .DeclaresExportRunningHeader(StatusCodes.Status204NoContent)
            .ProducesUnsafeBrowserFailures(validation: false)
            .ProducesProblem(StatusCodes.Status404NotFound, ProblemContentType)
            .ProducesProblem(StatusCodes.Status409Conflict, ProblemContentType)
            .WithProblemTypes(StatusCodes.Status404NotFound, CollectionProblemTypes.CardNotFound)
            .WithProblemTypes(StatusCodes.Status409Conflict, CollectionProblemTypes.Conflict, ProblemTypes.PrincipalChanged)
            .DescribesIdentifier(transport);
    }

    /// <summary>
    /// The browser-only lookups under <c>/app-api/collection</c>, beside the import routes: no
    /// bearer transport mirrors them.
    /// </summary>
    private static void MapLookups(IEndpointRouteBuilder endpoints)
    {
        var group = endpoints
            .MapGroup(LookupPrefix)
            .RequireAuthorization(AccountsPolicies.AuthenticatedUser)
            .WithTags(OpenApiDocuments.CollectionTag);

        group
            .MapGet("/owned-counts", (HttpContext context, CancellationToken cancellationToken) =>
                OwnedCountsAsync(context, cancellationToken))
            .WithName("GetCollectionOwnedCounts")
            .WithSummary("Count the signed-in user's copies of each requested Oracle card and its prints")
            .Produces<CollectionOwnedCountsResponse>(StatusCodes.Status200OK)
            .ProducesValidationProblem()
            .ProducesBrowserFailures()
            .WithProblemTypes(StatusCodes.Status400BadRequest, ProblemTypes.Validation)
            .AddOpenApiOperationTransformer(static (operation, _, _) =>
            {
                operation.Parameters =
                [
                    new OpenApiParameter
                    {
                        Name = OracleCardIdsQueryKey,
                        In = ParameterLocation.Query,
                        Required = true,
                        Description =
                            "1 to 50 comma-separated Oracle card UUIDs in their 36-character hyphenated form, in any letter " +
                            "case; the last value is used. Duplicates count toward the 50 and are answered once.",
                        Schema = new OpenApiSchema { Type = JsonSchemaType.String }
                    }
                ];
                return Task.CompletedTask;
            });

        group
            .MapPost("/undo-add", (HttpContext context, CancellationToken cancellationToken) =>
                UndoAddAsync(context, cancellationToken))
            .RequireAppApiRequestProtection()
            .WithName("UndoCollectionAdd")
            .WithSummary("Remove the copies one add created, keeping any edited since")
            .WithBodyLimit(MaxUndoBodyBytes)
            .DescribesJsonBody<CollectionUndoAddRequest>()
            .Produces<CollectionUndoAddResponse>(StatusCodes.Status200OK)
            .DeclaresExportRunningHeader(StatusCodes.Status200OK)
            .ProducesValidationProblem()
            .ProducesUnsafeBrowserFailures()
            .ProducesProblem(StatusCodes.Status409Conflict, ProblemContentType)
            .WithProblemTypes(StatusCodes.Status409Conflict, CollectionProblemTypes.Conflict, ProblemTypes.PrincipalChanged);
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

        if (BindSearch(context.Request.Query[SearchQueryKey]) is not { } search)
        {
            return LookupRefused(context, ListLookupRoute, SearchQueryKey, SearchTooLongMessage);
        }

        var sort = BindSort(context.Request.Query[SortQueryKey]);
        var list = search.Length == 0
            ? await Reads(context).ListAsync(OwnerId(context), sort, DisplayLocale(context), cancellationToken)
            : await context.RequestServices.GetRequiredService<ICollectionSearchReads>().SearchAsync(
                OwnerId(context),
                sort,
                search,
                DisplayLocale(context),
                cancellationToken);
        return TypedResults.Ok(new CollectionBrowserListResponse(list.Cards, list.Meta));
    }

    private static async Task<IResult> OwnedCountsAsync(HttpContext context, CancellationToken cancellationToken)
    {
        var transport = CollectionTransport.Browser;
        if (await GateAsync(context, transport, cancellationToken) is { } refusal)
        {
            return refusal;
        }

        var (ids, error) = BindOracleCardIds(context.Request.Query[OracleCardIdsQueryKey]);
        if (error is not null)
        {
            return LookupRefused(context, OwnedCountsLookupRoute, OracleCardIdsQueryKey, error);
        }

        var outcome = await context.RequestServices.GetRequiredService<ICollectionOwnedCountReads>().GetOwnedCountsAsync(
            OwnerId(context),
            ids,
            cancellationToken);
        return outcome switch
        {
            CollectionOwnedCountsResult.Counted { Entries: var entries } => TypedResults.Ok(new CollectionOwnedCountsResponse(entries)),
            CollectionOwnedCountsResult.Unavailable { State: var state } => Unavailable(context, transport, state, "collection_unavailable"),
            _ => throw new InvalidOperationException("Unknown owned count outcome.")
        };
    }

    /// <summary>
    /// Exact add undo: the gate, then the body limit (<c>413</c>), then the identifiers. The
    /// service decides which listed copies are the caller's and unedited.
    /// </summary>
    private static async Task<IResult> UndoAddAsync(HttpContext context, CancellationToken cancellationToken)
    {
        var transport = CollectionTransport.Browser;
        if (await GateAsync(context, transport, cancellationToken) is { } refusal)
        {
            return refusal;
        }

        if (await CollectionImportBodies.ReadAsync(context.Request, MaxUndoBodyBytes, cancellationToken) is not { } body)
        {
            return CollectionImportEndpoints.PayloadTooLarge();
        }

        var (ids, error) = BindCopyIds(context.Request, body);
        if (error is not null)
        {
            return LookupRefused(context, UndoAddLookupRoute, CopyIdsKey, error);
        }

        var outcome = await context.RequestServices.GetRequiredService<ICollectionAddUndo>().UndoAddAsync(
            OwnerId(context),
            ids,
            cancellationToken);
        if (outcome is CollectionUndoOutcome.Undone { Removed: > 0 })
        {
            CollectionExportEndpoints.MarkChange(context, OwnerId(context));
        }

        return outcome switch
        {
            CollectionUndoOutcome.Undone undone => TypedResults.Ok(
                new CollectionUndoAddResponse(undone.Removed, undone.Changed, undone.Missing)),
            CollectionUndoOutcome.Conflict => transport.Conflict(),
            CollectionUndoOutcome.Unavailable { State: var state } => Unavailable(context, transport, state, "collection_unavailable"),
            _ => throw new InvalidOperationException("Unknown collection undo outcome.")
        };
    }

    /// <summary>A lookup's refused parameter: the browser validation problem under its key, and <c>1741</c> with the key only.</summary>
    private static IResult LookupRefused(HttpContext context, string route, string field, string message)
    {
        DiagnosticEvents.CollectionLookupRefused(Logger(context), route, [field]);
        return CollectionTransport.Browser.Invalid(new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
        {
            [field] = [message]
        });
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
        if (transport == CollectionTransport.Browser &&
            outcome is CollectionMutationOutcome.Succeeded or CollectionMutationOutcome.Deleted)
        {
            CollectionExportEndpoints.MarkChange(context, OwnerId(context));
        }

        return outcome switch
        {
            CollectionMutationOutcome.Succeeded { Card: var card } succeeded when created => transport == CollectionTransport.Public
                ? TypedResults.Created($"{PublicPrefix}/{card.Id:D}", new CollectionCardResponse(card))
                : TypedResults.Created(
                    $"{BrowserPrefix}/{card.Id:D}",
                    new CollectionBrowserCreateResponse(card, succeeded.AddedCopyIds, succeeded.PrintCopyCount)),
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
    /// The collection gate. Scope has already been checked by the
    /// endpoint's policy, so an unauthorized caller never reaches it. The state is recorded
    /// for the request completion event either way.
    /// </summary>
    internal static async Task<IResult?> GateAsync(
        HttpContext context,
        CollectionTransport transport,
        CancellationToken cancellationToken)
    {
        var state = await context.RequestServices.GetRequiredService<ICollectionStateProbe>().ObserveAsync(cancellationToken);
        if (state.IsAvailable)
        {
            DiagnosticContext.SetCollectionState(context, CollectionStateTokens.Available);
            return null;
        }

        return Unavailable(context, transport, state.State, state.Reason);
    }

    internal static IResult Unavailable(HttpContext context, CollectionTransport transport, CollectionState state, string reason)
    {
        var token = CollectionStateTokens.ToToken(state);
        DiagnosticContext.SetCollectionState(context, token);
        DiagnosticEvents.CollectionUnavailable(Logger(context), transport.Token, token, reason);
        return transport.Unavailable(state);
    }

    /// <summary>
    /// <c>value_desc</c> exactly, or the default order for anything else. A repeated
    /// parameter keeps its last value.
    /// </summary>
    internal static CollectionSort BindSort(StringValues values) =>
        values.Count > 0 && values[^1] == "value_desc" ? CollectionSort.ValueDesc : CollectionSort.NameIdentity;

    /// <summary>
    /// The search text: the last value, trimmed, or empty when absent or blank; null when it
    /// is longer than <see cref="MaxSearchCodePoints"/> code points.
    /// </summary>
    internal static string? BindSearch(StringValues values)
    {
        var search = values.Count > 0 ? values[^1]?.Trim() ?? string.Empty : string.Empty;
        return search.EnumerateRunes().Count() > MaxSearchCodePoints ? null : search;
    }

    /// <summary>
    /// The Oracle card identifiers of the last value, comma-separated and each trimmed, in
    /// request order with duplicates; or the one field message that refuses them: blank, more
    /// than <see cref="MaxOracleCardIds"/> before duplicates are removed, or any identifier
    /// that is not a hyphenated UUID.
    /// </summary>
    internal static (Guid[] Ids, string? Error) BindOracleCardIds(StringValues values)
    {
        var text = values.Count > 0 ? values[^1] : null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return ([], CollectionFailureText.Blank);
        }

        var parts = text.Split(',');
        if (parts.Length > MaxOracleCardIds)
        {
            return ([], TooManyOracleCardIdsMessage);
        }

        var ids = new Guid[parts.Length];
        for (var index = 0; index < parts.Length; index++)
        {
            if (BindIdentifier(parts[index].Trim()) is not { } id)
            {
                return ([], InvalidMessage);
            }

            ids[index] = id;
        }

        return (ids, null);
    }

    /// <summary>
    /// The undo body's <c>copy_ids</c>, in request order with duplicates; or the one field
    /// message that refuses it: absent, <c>null</c>, or empty is blank; more than
    /// <see cref="MaxUndoCopyIds"/> members is the bound, checked before the members; and a
    /// content type other than JSON, an empty or malformed body, a root that is not an object,
    /// a <c>copy_ids</c> that is not an array, or a member that is not a hyphenated UUID string
    /// is invalid.
    /// </summary>
    internal static (Guid[] Ids, string? Error) BindCopyIds(HttpRequest request, ReadOnlyMemory<byte> body)
    {
        ArgumentNullException.ThrowIfNull(request);

        if ((!string.IsNullOrEmpty(request.ContentType) && !request.HasJsonContentType()) || body.IsEmpty)
        {
            return ([], InvalidMessage);
        }

        try
        {
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return ([], InvalidMessage);
            }

            if (!root.TryGetProperty(CopyIdsKey, out var list) || list.ValueKind == JsonValueKind.Null)
            {
                return ([], CollectionFailureText.Blank);
            }

            if (list.ValueKind != JsonValueKind.Array)
            {
                return ([], InvalidMessage);
            }

            var length = list.GetArrayLength();
            if (length == 0)
            {
                return ([], CollectionFailureText.Blank);
            }

            if (length > MaxUndoCopyIds)
            {
                return ([], TooManyCopyIdsMessage);
            }

            var ids = new Guid[length];
            var index = 0;
            foreach (var member in list.EnumerateArray())
            {
                if (member.ValueKind != JsonValueKind.String || BindIdentifier(member.GetString()) is not { } id)
                {
                    return ([], InvalidMessage);
                }

                ids[index++] = id;
            }

            return (ids, null);
        }
        catch (JsonException)
        {
            return ([], InvalidMessage);
        }
    }

    /// <summary>Only the 36-character hyphenated UUID form, in either case.</summary>
    internal static Guid? BindIdentifier(string? value) =>
        value is { Length: UuidLength } && Guid.TryParseExact(value, "D", out var id) ? id : null;

    internal static Guid OwnerId(HttpContext context) =>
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

    internal static RouteHandlerBuilder WithPublicOperationId(this RouteHandlerBuilder builder, string operationId)
    {
        // The public operation identifiers. WithName would also set an endpoint name, which
        // must be unique across both transports.
        return builder.AddOpenApiOperationTransformer((operation, _, _) =>
        {
            operation.OperationId = operationId;
            return Task.CompletedTask;
        });
    }

    /// <summary>The documented <c>errors</c> envelope for each status, plus the bearer <c>401</c> and <c>403</c>.</summary>
    internal static RouteHandlerBuilder ProducesPublicFailures(this RouteHandlerBuilder builder, params int[] statuses)
    {
        foreach (var status in statuses.Append(StatusCodes.Status401Unauthorized).Append(StatusCodes.Status403Forbidden).Order())
        {
            builder.Produces<PublicApiErrorResponse>(status, JsonContentType);
        }

        return builder;
    }

    /// <summary>The session <c>401</c> and the collection or identity <c>503</c>.</summary>
    internal static RouteHandlerBuilder ProducesBrowserFailures(this RouteHandlerBuilder builder)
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
    internal static RouteHandlerBuilder ProducesUnsafeBrowserFailures(this RouteHandlerBuilder builder, bool validation = true)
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
    internal static RouteHandlerBuilder DescribesJsonBody<TBody>(this RouteHandlerBuilder builder)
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
